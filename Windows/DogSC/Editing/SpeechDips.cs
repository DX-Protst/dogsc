using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace DogSC.Windows;

/// <summary>Speech intervals on the program clock, independent of picture cuts and subtitle visibility.</summary>
internal sealed class SpeechDips
{
    private static readonly ConditionalWeakTable<Movie,SpeechDips> Cache=new();
    private const double Ramp=.25;
    private readonly Dictionary<Element,SpanTime[]> clips=[];
    internal static SpeechDips For(Movie movie)=>Cache.GetValue(movie,m=>new(m));
    private SpeechDips(Movie movie)
    {
        var audio=movie.SoundItems.ToArray();
        if(!audio.Any(Ducks))return;
        var speech=movie.Subtitles().Select(c=>new SpanTime(c.Start,c.End))
            .Concat(audio.Where(e=>e.Kind==ElementKind.Narration&&e.Audio.Gain>0).Select(e=>new SpanTime(e.Start,e.End)))
            .OrderBy(s=>s.Start).ToArray();
        foreach(var item in audio.Where(Ducks))
        {
            double first=item.Start+Math.Min(item.Audio.FadeIn,item.Length/2);
            double last=item.End-Math.Min(item.Audio.FadeOut,item.Length/2);
            List<SpanTime> spans=[];
            foreach(var line in speech)
            {
                if(line.Start>last)break;
                double a=Math.Max(first,line.Start-Ramp),b=Math.Min(last,line.End+Ramp);
                if(b-a<=Ramp*2)continue;
                if(spans.Count>0&&spans[^1].End>=a)
                    spans[^1]=new(spans[^1].Start,Math.Max(spans[^1].End,b));
                else spans.Add(new(a,b));
            }
            if(spans.Count!=0)clips[item]=spans.ToArray();
        }
    }
    internal static bool Ducks(Element item)=>item.Kind!=ElementKind.Narration&&item.Audio.Duck>0;
    internal double At(Element item,double time)
    {
        if(!clips.TryGetValue(item,out var ranges))return 1;
        int lo=0,hi=ranges.Length;
        while(lo<hi)
        {
            int mid=(lo+hi)/2;
            if(ranges[mid].End<=time)lo=mid+1;else hi=mid;
        }
        if(lo==ranges.Length||ranges[lo].Start>=time)return 1;
        return 1-item.Audio.Duck*Math.Clamp(Math.Min(time-ranges[lo].Start,ranges[lo].End-time)/Ramp,0,1);
    }
    // A compact mono envelope avoids command-line limits on interviews with thousands of cues.
    // 1 kHz control points are interpolated at the audio sample rate by the render graph.
    internal bool Write(Element item,double start,double end,string file,CancellationToken ct)
    {
        if(!clips.TryGetValue(item,out var ranges)||!ranges.Any(r=>r.Start<end&&r.End>start))return false;
        using var output=File.Create(file);
        var data=new float[8192];
        long length=(long)Math.Ceiling((end-start)*1000)+64;
        for(long i=0;i<length;i+=data.Length)
        {
            ct.ThrowIfCancellationRequested();
            int count=(int)Math.Min(length-i,data.Length);
            for(int n=0;n<count;n++)data[n]=(float)At(item,start+(i+n)/1000d);
            output.Write(MemoryMarshal.AsBytes(data.AsSpan(0,count)));
        }
        return true;
    }
}

internal sealed partial record AudioStyle
{
    public static AudioStyle Defaults(ElementKind kind,double duration)=>kind switch
    {
        ElementKind.Narration=>new(.9,.015,.04,Voice:true),
        ElementKind.Music=>new(.4,Math.Min(.8,duration/4),Math.Min(1.5,duration/3),Duck:.7),
        ElementKind.Audio=>new(.9),
        _=>new()
    };
}
