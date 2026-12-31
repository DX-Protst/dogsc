using System.Text.Json;

namespace DogSC.Windows;

internal sealed partial class AssistantSession
{
    private async Task<AgentReply> SpeechPage(Movie film,SpeechAnalysis saved,bool reused,JsonElement args,
        bool edits,bool review,SpanTime area,CancellationToken ct)
    {
        var data=saved.Data;
        var words=data.Words;
        var captions=data.Captions;
        var page=new Dictionary<string,object>
        {
            ["revision"]=revision,["analysisId"]=saved.Id,["reused"]=reused,["source"]=saved.Recognized?"whisper":"subtitles",
            ["speechInput"]=saved.Mic?"narration":"recording",["granularity"]=data.Text.WordTiming?"word":"segment",
            ["wordCount"]=words.Length,["outputDuration"]=data.Duration,["videoFrameRate"]=data.Fps
        };
        object Alignment(int[] selected)=>new
        {
            breakBeforeWords=selected.Where(captions.Breaks.Contains).ToArray(),
            mostlyLowEnergyWords=selected.Where(captions.LowEnergy.Contains).ToArray(),
            unresolvedWords=selected.Where(i=>data.Owners[i]==null).ToArray(),
            adjustments=selected.Where(i=>captions.Aligned[i]!=words[i]).Select(i=>new
                {i,captions.Aligned[i].Start,captions.Aligned[i].End,basis="measured_quiet"}).ToArray(),
            editedJoins=selected.Where(i=>i>0&&data.Owners[i]!=data.Owners[i-1]&&data.Owners[i]!=null)
                .Select(i=>new{beforeWord=i,skipped=data.Regions[data.Owners[i]!.Value].SkippedBefore}).Where(j=>j.skipped>=.5).ToArray()
        };
        object Word(int i)
        {
            var w=words[i];var aligned=captions.Aligned[i];string caption=captions.Wording[i].Trim();
            var before=data.Edges[i];var after=data.Edges[i+1];
            return new{i,s=w.Start,e=w.End,t=w.Text,
                captionStart=w.Start==aligned.Start?(double?)null:aligned.Start,
                captionEnd=w.End==aligned.End?(double?)null:aligned.End,captionText=w.Text==caption?null:caption,
                before=edits&&(before.Quiet!=null||before.Evidence=="existing_edit")?before:null,
                after=edits&&(after.Quiet!=null||after.Evidence=="existing_edit")?after:null,
                cutBefore=edits&&before.Quiet==null?before.TokenCut:null};
        }
        if(!edits)
        {
            bool paged=args.Has("fromWord");
            int first=paged?args.Index("fromWord",Math.Max(1,words.Length)):0;
            int last=paged?Math.Min(words.Length,first+180):words.Length;
            var selected=Enumerable.Range(first,last-first).ToArray();
            page["words"]=selected.Select(Word).ToArray();
            page["phrases"]=data.Text.Sentences.Where(s=>s.From<last&&s.To>=first).Select(s=>new
                {s.From,s.To,start=words[s.From].Start,end=words[s.To].End,text=Transcript.Join(words[s.From..(s.To+1)])}).ToArray();
            page["subtitleAlignment"]=Alignment(selected);
            if(last<words.Length)page["nextWord"]=last;
            if(selected.Length>0)Activity?.Invoke(new("读取逐词时间",[new(words[first].Start,words[last-1].End)],Lane.Audio,Read:true));
            page["next"]="Pass nextWord as fromWord with the same analysisId. Split at breakBeforeWords and submit all inclusive global cue ranges together.";
            return new(page);
        }

        bool Visible(double start,double end)=>end>area.Start&&start<area.End;
        bool fine=area.Length<=30.00001;
        bool includeWords=args.Flag("includeWords",!saved.Recognized);
        page["window"]=area;
        page["videoFrameDuration"]=1d/data.Fps;
        page["defaultKeepSeconds"]=data.DefaultKeep;
        if(area.End<data.Duration)page["nextStart"]=area.End;
        var units=data.Units;
        int lo=Array.FindIndex(units,u=>Visible(u.Start,u.End));
        int hi=Array.FindLastIndex(units,u=>Visible(u.Start,u.End));
        var context=lo<0?[]:units[Math.Max(0,lo-1)..Math.Min(units.Length,hi+2)];
        var visible=context.Length==0?[]:Enumerable.Range(context[0].From,context[^1].To-context[0].From+1).ToArray();
        page["units"]=context.Select(u=>new{u.From,u.To,u.Text,u.Start,u.End,u.Recording,u.SentencePunctuation,
            contextOnly=!Visible(u.Start,u.End),head=review?null:data.Edges[u.From],tail=review?null:data.Edges[u.To+1]}).ToArray();
        page["subtitleAlignment"]=Alignment(visible);
        if(includeWords)
        {
            if(review)
            {
                page["wordColumns"]=new[]{"id","start","end","raw"};
                page["edgeColumns"]=new[]{"beforeWord","evidence","suggestedAfterLeft","suggestedBeforeRight"};
                page["wordRows"]=visible.Select(i=>new object[]{i,words[i].Start,words[i].End,words[i].Text}).ToArray();
                page["edgeRows"]=visible.SelectMany(i=>new[]{i,i+1}).Distinct().Select(i=>data.Edges[i])
                    .Where(e=>e.Quiet!=null||e.Evidence=="existing_edit")
                    .Select(e=>new object?[]{e.BeforeWord,e.Evidence,e.CutAfterLeft,e.CutBeforeRight}).ToArray();
            }
            else page["words"]=visible.Select(Word).ToArray();
        }
        if(args.Flag("includeWaveform"))
        {
            int a=Math.Clamp((int)Math.Floor(area.Start*100),0,data.Text.Levels.Length);
            int b=Math.Clamp((int)Math.Ceiling(area.End*100),a,data.Text.Levels.Length);
            page["waveform"]=new{start=a*.01,measurementStep=.01,dbFS=data.Text.Levels[a..b].Select(x=>Math.Round(x,1)).ToArray()};
        }
        page["recordings"]=data.Regions.Where(r=>Visible(r.Start,r.End)).ToArray();
        var joins=data.Regions.Skip(1).Where(r=>r.Start>=area.Start&&r.Start<area.End).ToArray();
        page["joins"]=joins.Select(r=>r.Start).ToArray();
        if(includeWords||!review)page["joinReview"]=data.JoinReview(joins.Select(r=>new SpanTime(r.Start,r.Start)).ToArray());
        if(!review)page["pauses"]=data.Pauses.Where(p=>Visible(p.Start,p.End)&&p.Range.Length>=(fine ? .039999 : .179999))
            .Select(p=>new{p.Id,p.Start,p.End,duration=p.Range.Length,p.Recording,p.ThresholdDb}).ToArray();
        var waits=data.Groups.Where(p=>Visible(p.Start,p.End)&&p.Range.Length>=(review ? .249999 : fine ? .079999 : .179999)).ToArray();
        page["pauseGroups"]=waits.Select(g=>new
        {
            g.Id,g.Start,g.End,duration=g.Range.Length,g.QuietSeconds,g.BriefActivitySeconds,g.Recordings,
            durationFrames=g.Range.Length*data.Fps,acousticInterior=new{start=g.Start+.02,end=g.End-.02},
            context=new{overlappingWords=visible.Where(i=>data.SpokenOverlap(i,g.Range)).ToArray()}
        }).ToArray();
        if(!review||area.Start==0)
        {
            object Counts(IEnumerable<SpeechEvidence.Pause> groups)
            {
                var values=groups.Select(g=>g.Range.Length).ToArray();
                return new{over350ms=values.Count(x=>x>=.349999),over500ms=values.Count(x=>x>=.499999),
                    over1s=values.Count(x=>x>=.999999),longest=values.DefaultIfEmpty().Max()};
            }
            page["programPauseSummary"]=new{total=Counts(data.Groups),bySource=data.Regions.GroupBy(r=>r.SourceId).Select(source=>
            {
                var indexes=source.Select(r=>r.Index).ToHashSet();
                return new{sourceId=source.Key,start=source.First().Start,end=source.Last().End,
                    duration=source.Sum(s=>s.End-s.Start),counts=Counts(data.Groups.Where(g=>g.Recordings.Overlaps(indexes)))};
            }).ToArray()};
        }
        var repeats=data.Repetitions.Where(p=>Visible(words[p.FirstFrom].Start,words[p.FirstTo].End)||
            Visible(words[p.SecondFrom].Start,words[p.SecondTo].End)).ToArray();
        object Occurrence(int from,int to)=>new{from,to,start=words[from].Start,end=words[to].End,
            head=data.Edges[from],tail=data.Edges[to+1]};
        if(!review)page["repeatedPhrases"]=repeats.Select(r=>new{r.Text,occurrences=new[]{Occurrence(r.FirstFrom,r.FirstTo),
            Occurrence(r.SecondFrom,r.SecondTo)}}).ToArray();
        page["takeAnchors"]=repeats.GroupBy(r=>r.Text).Select(g=>
        {
            var anchors=g.SelectMany(r=>new[]{r.FirstFrom,r.SecondFrom}).Distinct().Order().ToArray();
            return new{text=g.Key,wordIDs=anchors,seconds=anchors.Select(i=>words[i].Start).ToArray()};
        }).ToArray();
        page["fillerCandidates"]=visible.Where(i=>Visible(words[i].Start,words[i].End)&&words[i].Text.Any(char.IsLetterOrDigit)
            &&!captions.Wording[i].Any(char.IsLetterOrDigit)).Select(i=>new{i,s=words[i].Start,t=words[i].Text}).ToArray();
        page["takeComparisons"]=data.CompareTakes(area);
        page["isolatedSounds"]=data.IsolatedSounds(area);
        if(args.Flag("includeVisualActivity",review))
        {
            if(ShareFrames)
            {
                Activity?.Invoke(new("检查长停顿中的画面活动",[area],Lane.Picture,Read:true));
                page["screenReview"]=await MediaTools.Find().ScreenReviewAsync(film,data,area,ct);
                Verify(film,ct);
            }
            else page["screenReviewUnavailable"]="Frame access is disabled.";
        }
        page["next"]="Review each possible retake in context, including activity and nearby words. Inspect uncertain joins with includeWaveform in a window up to 30 s. Preview proposed cuts first.";
        return new(page);
    }
}
