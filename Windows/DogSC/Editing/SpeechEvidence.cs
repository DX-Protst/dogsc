namespace DogSC.Windows;

/// <summary>Measure on the edited voice bus. Keep the recognizer, subtitle and cut clocks distinct.</summary>
internal sealed partial class SpeechEvidence
{
    internal sealed record Region(int Index,string SourceId,double Start,double End,bool Audible,double? SkippedBefore);
    internal sealed record Quiet(int Id,double Start,double End,int Recording,double ThresholdDb)
    {
        internal SpanTime Range=>new(Start,End);
    }
    internal sealed record Pause(int Id,double Start,double End,double QuietSeconds,HashSet<int> Recordings)
    {
        internal SpanTime Range=>new(Start,End);
        public double BriefActivitySeconds=>Math.Max(0,End-Start-QuietSeconds);
    }
    internal sealed record Edge(int BeforeWord,double Start,double End,string Evidence,SpanTime? Quiet=null,
        double? CutAfterLeft=null,double? CutBeforeRight=null,double? TokenCut=null)
    {
        public double Gap=>Math.Max(0,End-Start);
    }
    internal sealed record Unit(int From,int To,double Start,double End,string Text,bool SentencePunctuation,int? Recording);
    internal readonly Transcript Text;
    internal readonly SpeechCaptions Captions;
    internal readonly Region[] Regions;
    internal readonly Quiet[] Pauses;
    internal readonly Pause[] Groups;
    internal readonly Edge[] Edges;
    internal readonly Unit[] Units;
    internal readonly int?[] Owners;
    internal readonly double Duration;
    internal readonly int Fps;
    internal double DefaultKeep=>Math.Min(.08,2d/Fps);
    internal Subtitle[] Words=>Text.Words;

    internal SpeechEvidence(Movie film,Transcript text,bool mic,CancellationToken ct)
    {
        Text=text;
        Duration=film.Length;
        Fps=film.Output is {FrameRate:>0} output?output.FrameRate:film.Scenes[0].Source.Video.Fps;
        Captions=new(text,film);
        Regions=Clips(MediaTools.SpeechSource(film,mic));
        Pauses=Intervals(text.Levels,Regions,ct);
        Groups=Cluster(Pauses);
        Owners=new int?[Words.Length];
        for(int i=0,region=0;i<Words.Length;i++)
        {
            var word=Words[i];
            if(word.Start<0||word.End<=word.Start||word.End>Duration+.12||i>0&&word.Start<Words[i-1].Start)
                throw new InvalidDataException("识别时间超出成片或顺序有误，请重新转写。");
            while(region<Regions.Length-1&&Regions[region].End<=word.Start+.00001)region++;
            var clip=Regions[region];
            if(clip.Audible&&word.Start>=clip.Start-.00001&&word.End<=clip.End+.00001)Owners[i]=region;
        }
        Edges=Boundaries(ct);
        Units=Phrases();
        Repetitions=Repeats(Words,ct);
    }

    private static Region[] Clips(Movie film)
    {
        var result=new List<Region>();
        var sources=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        double at=0;
        for(int i=0;i<film.Scenes.Length;i++)
        {
            var scene=film.Scenes[i];var src=scene.Source;var cut=scene.Edit;
            var added=film.SoundItems.Where(e=>e.Audio.Gain>0&&e.Start<at+scene.Length&&e.End>at).ToArray();
            bool original=cut.Volume>0&&cut.FreezeAt==null&&cut.VideoSound==null&&src.HasSound&&
                (src.Microphone!=null&&cut.Channels.Level(film.Sound,true)>0||
                (src.SystemAudio!=null||!src.HasSeparateAudio)&&cut.Channels.Level(film.Sound,false)>0);
            string key=string.Join('\0',added.Select(e=>e.File).Prepend(original?src.Microphone??src.SystemAudio??src.Video.Path:null));
            if(!sources.TryGetValue(key,out string? id))sources[key]=id="recording"+(sources.Count+1);
            double? skipped=i>0&&film.Scenes[i-1].Source.Video.Path==src.Video.Path?
                Math.Max(0,cut.In-film.Scenes[i-1].Edit.Out):null;
            result.Add(new(i,id,at,at+scene.Length,original||added.Length>0,skipped));
            at+=scene.Length;
        }
        return result.ToArray();
    }

    // Reference the same recording on both sides of an edit, even across long, quiet waits.
    private static Quiet[] Intervals(float[] rms,Region[] clips,CancellationToken ct)
    {
        int Low(Region r)=>Math.Clamp((int)Math.Ceiling(r.Start*100-1e-6),0,rms.Length);
        int High(Region r)=>Math.Clamp((int)Math.Floor(r.End*100+1e-6),0,rms.Length);
        static float Percentile(float[] a,double p)=>a[(int)((a.Length-1)*p)];
        var references=new Dictionary<string,(float floor,float voice)>();
        foreach(var source in clips.Where(c=>c.Audible).GroupBy(r=>r.SourceId))
        {
            ct.ThrowIfCancellationRequested();
            int total=source.Sum(r=>Math.Max(0,High(r)-Low(r)));
            int step=Math.Max(1,total/6000);
            var samples=new List<float>();
            foreach(var r in source)
                for(int i=Low(r);i<High(r);i+=step)samples.Add(rms[i]);
            var sorted=samples.Order().ToArray();
            if(sorted.Length==0)continue;
            float floor=Percentile(sorted,.15),peak=Percentile(sorted,.9);
            if(peak-floor>=10)references[source.Key]=(floor,peak);
            else if(total>=100)
            {
                var active=new List<float>();
                foreach(var r in source)
                    for(int i=Low(r);i<High(r);i++)if(rms[i]>=floor+10)active.Add(rms[i]);
                if(active.Count>=100)references[source.Key]=(floor,Percentile(active.Order().ToArray(),.75));
            }
        }
        var result=new List<Quiet>();
        foreach(var clip in clips.Where(c=>c.Audible))
        {
            int lo=Low(clip),hi=High(clip),first=-1;
            bool known=references.TryGetValue(clip.SourceId,out var reference);
            double threshold=-65,initial=-65;
            void Close(int end)
            {
                if(first>=0&&end-first>=4)
                    result.Add(new(result.Count,first*.01,Math.Min(clip.End,end*.01),clip.Index,initial));
                first=-1;
            }
            for(int i=lo;i<hi;i++)
            {
                if((i-lo)%200==0)
                {
                    ct.ThrowIfCancellationRequested();
                    var window=rms[Math.Max(lo,i-200)..Math.Min(hi,i+400)];
                    Array.Sort(window);
                    var floor=Percentile(window,.15);var peak=Percentile(window,.90);
                    threshold=-65;
                    if(peak-floor>=10)threshold=Math.Max(-65,Math.Min(floor+6,peak-14));
                    else if(known&&peak<=Math.Min(reference.floor+8,reference.voice-14))
                        threshold=Math.Max(-65,Math.Min(Math.Max(floor,reference.floor)+6,reference.voice-14));
                    if(known&&reference.voice-reference.floor>=22)
                    {
                        bool local=peak-floor>=10&&(peak>reference.voice-14||peak-floor>=18&&peak>=-50);
                        var voice=local?Math.Min(reference.voice,peak):reference.voice;
                        threshold=Math.Max(threshold,Math.Min(-42,voice-15));
                    }
                }
                if(rms[i]<=threshold){if(first<0){first=i;initial=threshold;}}
                else if(first>=0)Close(i);
            }
            Close(hi);
        }
        return result.ToArray();
    }

    internal static Pause[] Cluster(Quiet[] intervals)
    {
        var groups=new List<Pause>();
        foreach(var q in intervals)
        {
            if(groups.LastOrDefault() is {} last&&q.Start-last.End<=.020001&&
                last.QuietSeconds+q.Range.Length>=.85*(q.End-last.Start))
            {
                last.Recordings.Add(q.Recording);
                groups[^1]=last with{End=q.End,QuietSeconds=last.QuietSeconds+q.Range.Length};
            }
            else groups.Add(new(groups.Count,q.Start,q.End,q.Range.Length,[q.Recording]));
        }
        return groups.ToArray();
    }

    private Edge[] Boundaries(CancellationToken ct)
    {
        var edges=new Edge[Words.Length+1];
        double previous=0;
        for(int i=0;i<edges.Length;i++)
        {
            if(i%256==0)ct.ThrowIfCancellationRequested();
            var left=i>0&&Owners[i-1] is int l?Regions[l]:null;
            var right=i<Words.Length&&Owners[i] is int r?Regions[r]:null;
            if(i>0)previous=Math.Max(previous,Words[i-1].End);
            double a=previous,b=i<Words.Length?Words[i].Start:Duration;
            if(left!=right&&(i==0||left!=null)&&(i==Words.Length||right!=null))
            {
                edges[i]=new(i,a,b,"existing_edit",null,left?.End??right?.Start,right?.Start??left?.End);
                continue;
            }
            double start=Math.Max(left?.Start??0,a-.25),end=Math.Min(right?.End??Duration,b+.25);
            if(end<start)(start,end)=(end,start);
            bool same=left!=null&&left==right;
            double anchor=(a+b)/2,dist=double.MaxValue;
            Quiet? best=null;
            int low=0,high=Pauses.Length;
            while(low<high)
            {
                int m=(low+high)/2;
                if(Pauses[m].End<start)low=m+1;else high=m;
            }
            for(int j=low;j<Pauses.Length&&Pauses[j].Start<=end;j++)
            {
                var q=Pauses[j];
                if(same&&q.Recording!=left!.Index)continue;
                double d=Math.Max(0,Math.Max(q.Start-anchor,anchor-q.End));
                if(d<dist-.00001||Math.Abs(dist-d)<=.00001&&q.Range.Length>(best?.Range.Length??0)){best=q;dist=d;}
            }
            SpanTime? quiet=best==null?null:new(Math.Max(start,best.Start),Math.Min(end,best.End));
            if(quiet?.Length<.039999)quiet=null;
            string evidence=quiet!=null?"low_energy":b<a?"overlapping_tokens":same?"no_quiet_detected":"unresolved_recording_boundary";
            double margin=Math.Min(.02,(quiet?.Length??0)/4);
            int lo=Math.Max(0,(int)Math.Ceiling(start*100)),hi=Math.Min(Text.Levels.Length,(int)Math.Floor(end*100));
            double? token=null;
            if(hi>lo)
            {
                int at=lo;
                for(int n=lo+1;n<hi;n++)if(Text.Levels[n]<Text.Levels[at])at=n;
                token=(at+.5)*.01;
            }
            edges[i]=new(i,a,b,evidence,quiet,quiet?.Start+margin,quiet?.End-margin,token);
        }
        return edges;
    }

    private Unit[] Phrases()
    {
        var result=new List<Unit>();
        for(int from=0,i=0;i<Words.Length;i++)
        {
            var edge=Edges[i+1];
            bool ends=Words[i].Text.TrimEnd() is {Length:>0} word&&"。！？!?；;.".Contains(word[^1]);
            bool pause=edge.Quiet is {Length:>=.219999} q&&
                q.Start<=Math.Max(edge.Start,edge.End)&&q.End>=Math.Min(edge.Start,edge.End);
            if(ends||pause||edge.Evidence=="existing_edit"||Words[i].End-Words[from].Start>=12||i==Words.Length-1)
            {
                result.Add(new(from,i,Words[from].Start,Words[i].End,Transcript.Join(Words[from..(i+1)]),ends,Owners[from]));
                from=i+1;
            }
        }
        return result.ToArray();
    }
}
