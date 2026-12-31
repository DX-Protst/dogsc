using System.Diagnostics;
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
    internal SpanTime[] Silence(CancellationToken ct)
    {
        Flush();
        return Groups(levels.ToArray(),ct);
    }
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
    public async Task<Subtitle[]> AlignCaptionsAsync(Movie movie,bool microphoneOnly,IProgress<RenderProgress>? progress,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var cues=movie.Subtitles();
        if(cues.Length==0)throw new InvalidOperationException("请先添加字幕。");
        var speech=SpeechSource(movie,microphoneOnly);
        if(!speech.HasAudio)throw new InvalidOperationException("没有可以对齐的语音轨道。");
        var options=new ExportOptions(FormatKind.Audio);
        var plan=RenderPlan.Create(speech,options);
        var analyzer=new CaptionSpeech();
        var buffer=new byte[192000];
        foreach(var part in plan.Parts)
        {
            ct.ThrowIfCancellationRequested();
            var graph=new RenderGraph(speech,plan,part,Path.GetTempPath(),ct);
            string[] args=graph.Build(options,new(EncoderKind.Software,FormatKind.Audio),false,"pipe:1",speechSamples:true);
            var info=new ProcessStartInfo(FFmpeg){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(var arg in args)info.ArgumentList.Add(arg);
            using var process=Process.Start(info)!;
            using var registration=ct.Register(()=>
            {
                try{if(!process.HasExited)process.Kill(true);}
                catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
            });
            var error=process.StandardError.ReadToEndAsync();
            long read=0;
            while(true)
            {
                int n=await process.StandardOutput.BaseStream.ReadAtLeastAsync(buffer,buffer.Length,false,ct).ConfigureAwait(false);
                if(n==0)break;
                analyzer.Measure(buffer.AsSpan(0,n));
                read+=n;
                progress?.Report(new(.97*(part.Offset+read/192000d)/plan.Duration,"分析语音停顿"));
            }
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            string detail=await error.ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if(process.ExitCode!=0||read!=part.Samples*4)throw new InvalidDataException("读取语音帧失败。"+detail.Trim());
        }
        return CaptionSpeech.Settle(cues,analyzer.Silence(ct));
    }
}
