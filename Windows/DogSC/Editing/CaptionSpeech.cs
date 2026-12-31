using System.Runtime.InteropServices;

namespace DogSC.Windows;

/// <summary>10 ms RMS frames on the edited audio clock. Keep both channels so opposite phases cannot cancel.</summary>
internal sealed class CaptionSpeech
{
    private const int FramesPerSecond=100;
    private const int BytesPerFrame=48000/FramesPerSecond*2*sizeof(short);
    private readonly List<float> levels=[];
    private double sum;
    private int count;
    internal void Measure(ReadOnlySpan<byte> raw)
    {
        foreach(var sample in MemoryMarshal.Cast<byte,short>(raw))
        {
            sum+=(double)sample*sample;
            if(++count==BytesPerFrame/sizeof(short))Flush();
        }
    }
    private void Flush()
    {
        if(count==0)return;
        levels.Add((float)(20*Math.Log10(Math.Max(1e-6,Math.Sqrt(sum/count)/32768))));
        count=0;sum=0;
    }
    internal float[] Finish(){Flush();return levels.ToArray();}
    internal SpanTime[] Silence(CancellationToken ct)=>Groups(Finish(),ct);
    private static float Quantile(float[] sorted,double fraction)=>sorted[(int)((sorted.Length-1)*fraction)];
    private static (float floor,float peak) Noise(float[] values)
    {
        Array.Sort(values);
        return (Quantile(values,.15),Quantile(values,.90));
    }

    // Use the local noise floor for changes of room and level. A project-wide reference also
    // distinguishes an entirely quiet window from a sustained quiet voice.
    internal static SpanTime[] Groups(float[] rms,CancellationToken ct=default)
    {
        if(rms.Length==0)return [];
        int stride=Math.Max(1,rms.Length/6000);
        var sample=new float[(rms.Length-1)/stride+1];
        for(int i=0;i<sample.Length;i++)sample[i]=rms[i*stride];
        var (floor,voice)=Noise(sample);
        bool reference=voice-floor>=12;
        if(!reference)
        {
            var active=sample.Where(x=>x>=floor+12).ToArray();
            if(active.Length>=100){voice=Quantile(active,.75);reference=true;}
        }
        var quiet=new List<(int start,int end,int frames)>();
        void Finish(int a,int b)
        {
            int frames=b-a;
            if(a<0||frames<4)return;
            if(quiet.Count!=0)
            {
                var previous=quiet[^1];
                int gap=a-previous.end;
                if(gap<=(previous.end-previous.start>=8&&frames>=8?4:2)&&
                    (frames+previous.frames)>=.85*(b-previous.start))
                {
                    quiet[^1]=(previous.start,b,previous.frames+frames);
                    return;
                }
            }
            quiet.Add((a,b,frames));
        }
        int start=-1;
        for(int i=0;i<rms.Length;i+=FramesPerSecond)
        {
            ct.ThrowIfCancellationRequested();
            var (low,peak)=Noise(rms[Math.Max(0,i-250)..Math.Min(i+350,rms.Length)]);
            double threshold=-65;
            if(peak-low>=12)threshold=Math.Max(-65,Math.Min(-38,Math.Min(low+10,peak-10)));
            else if(reference&&peak<=Math.Min(floor+10,voice-12))
                threshold=Math.Max(-65,Math.Min(-38,Math.Min(Math.Max(low,floor)+10,voice-10)));
            if(reference&&voice-floor>=22)
            {
                bool local=peak-low>=12&&(peak>voice-14||peak-low>=18&&peak>=-50);
                threshold=Math.Max(threshold,Math.Min(-40,(local?Math.Min(voice,peak):voice)-13));
            }
            for(int j=i;j<Math.Min(i+FramesPerSecond,rms.Length);j++)
            {
                if(rms[j]<=threshold){if(start<0)start=j;}
                else if(start>=0){Finish(start,j);start=-1;}
            }
        }
        Finish(start,rms.Length);
        return quiet.Select(q=>new SpanTime(q.start*.01,q.end*.01)).ToArray();
    }

    internal static Subtitle[] Settle(Subtitle[] cues,SpanTime[] gaps)
    {
        Subtitle Refine(Subtitle cue)
        {
            double a=cue.Start,b=cue.End;
            int lo=0,hi=gaps.Length;
            while(lo<hi)
            {
                int m=(lo+hi)/2;
                if(gaps[m].End<=a)lo=m+1;else hi=m;
            }
            if(lo>=gaps.Length||gaps[lo].Start>=b)return cue;
            SpanTime first=gaps[lo];
            if(first.Start<=a+.011&&first.End>a+.03&&first.End<b-.03)a=first.End;
            hi=gaps.Length;
            while(lo<hi)
            {
                int m=(lo+hi)/2;
                if(gaps[m].Start<b)lo=m+1;else hi=m;
            }
            SpanTime last=gaps[lo-1];
            if(last.End>=b-.011&&last.Start<b-.03&&last.Start>a+.03)b=Math.Min(b,last.Start+.02);
            return cue with{Start=a,End=b};
        }
        return cues.Select(Refine).ToArray();
    }
}

internal sealed partial class MediaTools
{
    internal async Task<Transcript> MeasureCuesAsync(Movie movie,bool mic,CancellationToken ct)
    {
        var speech=SpeechSource(movie,mic);
        var analyzer=new CaptionSpeech();
        if(speech.HasAudio)await SpeechPcmAsync(speech,analyzer,null,null,ct).ConfigureAwait(false);
        return Transcript.FromCues(movie.Subtitles(),analyzer.Finish(),ct);
    }

    public async Task<Subtitle[]> AlignCaptionsAsync(Movie movie,bool microphoneOnly,IProgress<RenderProgress>? progress,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var cues=movie.Subtitles();
        if(cues.Length==0)throw new InvalidOperationException("请先添加字幕。");
        var speech=SpeechSource(movie,microphoneOnly);
        if(!speech.HasAudio)throw new InvalidOperationException("没有可以对齐的语音轨道。");
        var analyzer=new CaptionSpeech();
        await SpeechPcmAsync(speech,analyzer,null,progress,ct).ConfigureAwait(false);
        return CaptionSpeech.Settle(cues,analyzer.Silence(ct));
    }

    private async Task SpeechPcmAsync(Movie speech,CaptionSpeech analyzer,Stream? copy,
        IProgress<RenderProgress>? progress,CancellationToken ct)
    {
        var options=new ExportOptions(FormatKind.Audio);
        var plan=RenderPlan.Create(speech,options);
        foreach(var part in plan.Parts)
        {
            ct.ThrowIfCancellationRequested();
            var graph=new RenderGraph(speech,plan,part,Path.GetTempPath(),ct);
            var args=graph.Build(options,new(EncoderKind.Software,FormatKind.Audio),false,"pipe:1",speechSamples:true);
            long read=0;
            await ReadRawAsync(args,data=>
            {
                analyzer.Measure(data.Span);
                read+=data.Length;
                progress?.Report(new((copy==null ? .97 : .1)*(part.Offset+read/192000d)/plan.Duration,
                    copy==null?"分析语音停顿":"准备语音轨道"));
                return copy?.WriteAsync(data,ct)??ValueTask.CompletedTask;
            },ct).ConfigureAwait(false);
            if(read!=part.Samples*4)throw new InvalidDataException("读取语音帧失败。");
        }
    }
}
