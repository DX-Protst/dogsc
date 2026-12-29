using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using NAudio.Wave;

namespace DogSC.Windows;

internal static class Soundtrack
{
    public static readonly (string Key,string Label,double Seconds)[] Library=
        [("wind","午后微风",48),("after","灯下漫步",48),("chime","玻璃轻响",2),("sweep","轻扫",2)];
    private const string Prefix="dogsc-sound:";
    internal static string Root {get;set;}=Path.Combine(Preferences.Root,"Soundtrack","1");
    private static string FileFor(string key)=>Path.Combine(Root,key+".m4a");
    public static string? Reference(string file)
    {
        foreach(var t in Library)if(FileFor(t.Key).Equals(file,StringComparison.OrdinalIgnoreCase))return Prefix+t.Key;
        return null;
    }
    public static string? Resolve(string reference)
    {
        foreach(var t in Library)if(Prefix+t.Key==reference)return Get(t.Key);
        return null;
    }
    public static string Get(string key)
    {
        if(!Library.Any(t=>t.Key==key))throw new ArgumentException("配乐名称无效。");
        using var data=typeof(Soundtrack).Assembly.GetManifestResourceStream($"DogSC.Music.{key}.m4a")!;
        Directory.CreateDirectory(Root);
        var path=FileFor(key);
        if(File.Exists(path)&&new FileInfo(path).Length==data.Length)return path;
        string temp=path+"."+Guid.NewGuid().ToString("N");
        try
        {
            using(var output=File.Open(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))data.CopyTo(output);
            File.Move(temp,path,true);
        }
        finally{TakeFiles.TryDelete(temp);}
        return path;
    }
}

internal sealed record SoundFx(bool Motion=false,bool Click=false,bool Typing=false,
    int MoveStyle=1,int ClickStyle=0,int KeyStyle=1,double MoveLevel=.55,double ClickLevel=.4,double KeyLevel=.45)
{
    [JsonIgnore] public bool Enabled=>Motion||Click||Typing;
    [JsonIgnore] public bool Valid=>MoveStyle is >=0 and <=1&&ClickStyle is >=0 and <=2&&KeyStyle is >=0 and <=3&&
        MoveLevel is >=0 and <=1&&ClickLevel is >=0 and <=1&&KeyLevel is >=0 and <=1;
}

/// <summary>InteractionSoundPlan and InteractionSoundSamples. Each gesture is positioned by its
/// recorded accent. Its leading edge and tail survive cuts, including cuts through very short clicks.</summary>
internal static class Feedback
{
    public const int Rate=24000;
    internal readonly record struct Take(short[] Samples,int Lead);
    internal readonly record struct Cue(long Frame,Take Sound,double Level);
    private static readonly ConcurrentDictionary<string,Take[]> samples=new();
    private static readonly ConditionalWeakTable<Movie,Cue[]> scores=new();
    public static Cue[] Score(Movie movie)=>scores.GetValue(movie,Build);
    private static readonly string[][] names=[["Push","BassPush"],["QuietSwitch","CrispSwitch","Trackpad"],
        ["FeltKeys","Walnut","Laptop","Typewriter"],["Slide","BassReturn"]];
    private static Take[] Read(string key)
    {
        if(key=="Push"||key=="Slide")return [Air(key=="Push")];
        var (frames,count,centre)=key switch
        {
            "QuietSwitch"=>(3192,2,-1),"CrispSwitch"=>(2736,2,-1),"Trackpad"=>(3600,2,-1),
            "FeltKeys"=>(4392,8,-1),"Walnut"=>(4800,4,-1),"Laptop"=>(3816,3,-1),
            "Typewriter"=>(4728,3,-1),"BassPush"=>(21502,1,12363),"BassReturn"=>(15684,1,6688),
            _=>throw new ArgumentOutOfRangeException(nameof(key))
        };
        using var data=typeof(Feedback).Assembly.GetManifestResourceStream($"DogSC.Feedback.{key}.pcm")!;
        using var reader=new BinaryReader(data);
        Take[] takes=new Take[count];
        for(int n=0;n<count;n++)
        {
            short[] pcm=new short[frames*2];int peak=0;
            for(int i=0;i<pcm.Length;i++)
            {
                pcm[i]=key=="FeltKeys"&&i%2==1?pcm[i-1]:reader.ReadInt16();
                if(Math.Abs((int)pcm[i])>Math.Abs((int)pcm[peak]))peak=i;
            }
            takes[n]=new(pcm,centre>=0?centre:peak/2);
        }
        if(data.Position!=data.Length)throw new InvalidDataException("音效素材长度不符。");
        return takes;
    }
    // The two synthesised air movements in MotionSoundPalette.swift, finish .soft.
    private static Take Air(bool push)
    {
        double hit=push?.245:.12;
        var mix=new double[(int)((push?.606:.39)*Rate)*2];
        uint seed=0x1d0c5c;
        void Layer(double start,double attack,double decay,double from,double to,double level,double noise=0,double pan=0,double travel=0)
        {
            int first=(int)(start*Rate),end=Math.Min(mix.Length/2,(int)((start+attack+decay*7)*Rate));
            double phase=0,low=0,band=0;
            for(int i=first;i<end;i++)
            {
                double t=(i-first)/(double)Rate,a=Math.Min(1,t/attack);
                double u=noise>0?Math.Min(1,t/(attack+decay)):1-Math.Exp(-t/(attack+.013));
                double hz=(from+(to-from)*u)*.91,signal;
                if(noise>0)
                {
                    seed=unchecked(seed*1664525u+1013904223u);
                    double white=seed/(double)uint.MaxValue*2-1,g=Math.Tan(Math.PI*hz/Rate);
                    double v=(band+g*(white-low))/(1+g*(g+noise));
                    band=2*v-band;low+=2*g*v;signal=v*Math.Sqrt(noise/g);
                }
                else{phase+=Math.Tau*hz/Rate;signal=Math.Sin(phase);}
                double gain=level*a*a*(3-2*a)*Math.Exp(-Math.Max(0,t-attack)/decay),p=pan+travel*u;
                mix[i*2]+=signal*gain*(1-p);mix[i*2+1]+=signal*gain*(1+p);
            }
        }
        if(push)
        {
            Layer(0,hit,.075,185,590,.84,.72,-.11);Layer(.021,.228,.061,235,970,.63*.52,.85,.14);
            Layer(.105,.14,.064,184,85,.54*.8);Layer(.174,.088,.057,2400,730,.19*.52,1);
        }
        else
        {
            Layer(0,hit,.048,380,1630,.8,.89,-.24,.46);Layer(.028,.067,.038,4200,1860,.32*.52,.81,-.14,.33);
            Layer(.064,.055,.051,485,247,.45,.55,.11);
        }
        double[] floor=[0,0];double peak=.0001;
        for(int i=0;i<mix.Length;i++)
        {
            floor[i%2]+=.011*(mix[i]-floor[i%2]);
            mix[i]=(mix[i]-floor[i%2])*Math.Min(1,(mix.Length/2-1-i/2)/(.018*Rate));
            peak=Math.Max(peak,Math.Abs(mix[i]));
        }
        double factor=(push?.225:.21)*short.MaxValue/peak;
        return new(mix.Select(v=>(short)Math.Round(v*factor)).ToArray(),(int)Math.Round(hit*Rate));
    }
    private static Cue Make(int channel,int index,double time,double gain)
    {
        var bank=samples.GetOrAdd(names[channel][index],Read);
        double phase=Math.Round(time*1000)*.61803398875;
        var take=bank[(int)((phase%1)*bank.Length)];
        return new((long)Math.Round(time*Rate)-take.Lead,take,gain);
    }
    private static Cue[] Build(Movie movie)
    {
        var fx=movie.Sound.Fx;
        if(!fx.Enabled)return [];
        List<Cue> result=[];
        List<(double Time,double Change,double Level)> moves=[];
        double offset=0,last=-10,duration=movie.Length;
        void Move(double start,double length,double change)
        {
            length=Math.Min(duration-start,length);
            if(start<0||length<.1||Math.Abs(change)<.11||Math.Abs(change)/length<.085)return;
            moves.Add((start+length*.5,change,Math.Min(1,.38+Math.Abs(change))*Math.Min(1,1.25/length)));
        }
        for(int index=0;index<movie.Scenes.Length;index++)
        {
            var scene=movie.Scenes[index];var edit=scene.Edit;
            if(fx.Click)foreach(var click in scene.Clicks())
            {
                double t=offset+click.Time;
                if(t-last<.115)continue;
                result.Add(Make(1,fx.ClickStyle,t,fx.ClickLevel*(t-last<.36?.30/.52:1)));last=t;
            }
            if(fx.Typing&&scene.Source.Input is {} input&&edit.HintBlocks.Length>0)
            {
                var keys=edit.HintBlocks.Where(h=>h.Kind==HintKind.Typing&&!h.Muted).OrderBy(h=>h.Start).ToArray();
                int next=0;
                foreach(var beat in input.Beats)
                {
                    if(!edit.Contains(beat.Time)||beat.Kind!=HintKind.Typing)continue;
                    while(next<keys.Length&&keys[next].End<=beat.Time)next++;
                    if(next==keys.Length)break;
                    if(!keys[next].Covers(beat.Time))continue;
                    double t=offset+edit.ToLocal(beat.Time);
                    double level=fx.KeyStyle==0?.69:.87+.26*((Math.Round(t*1000)*.41421356237)%1);
                    result.Add(Make(2,fx.KeyStyle,t,level*fx.KeyLevel));
                }
            }
            if(fx.Motion)
            {
                double scale=movie.DisplayAt(index).Zoom;
                foreach(var zoom in scene.Plan(scale).Ranges())
                {
                    Move(offset+zoom.Start,Math.Min(zoom.End-zoom.Start,.7),Math.Log(scale));
                    Move(offset+zoom.End-zoom.Release,zoom.Release,-Math.Log(scale));
                }
            }
            offset+=scene.Length;
        }
        if(fx.Motion)
        {
            foreach(var e in movie.ActiveElements(0,duration).Where(e=>e.IsLens))
            {
                var l=e.Lens;
                double change=Math.Max(Math.Abs(Math.Log(l.Amount)),Math.Max(Math.Sqrt(l.Pitch*l.Pitch+l.Yaw*l.Yaw),Math.Abs(l.Roll))/42);
                double a=l.Mode==LensMode.Push?e.Length:Math.Min(e.Length,l.EaseIn);
                double b=l.Mode==LensMode.Pull?e.Length:Math.Min(e.Length,l.EaseOut);
                if(l.Mode is not (LensMode.Hold or LensMode.Pull))Move(e.Start,a,change);
                if(l.Mode is not (LensMode.Hold or LensMode.Push))Move(e.End-b,b,-change);
            }
            var grouped=new List<(double Time,double Change,double Level)>();
            foreach(var m in moves.OrderBy(m=>m.Time))
            {
                if(grouped.Count>0&&m.Time-grouped[^1].Time<.48)
                {if(m.Level>grouped[^1].Level)grouped[^1]=m;}
                else grouped.Add(m);
            }
            foreach(var m in grouped)result.Add(Make(m.Change>0?0:3,fx.MoveStyle,m.Time,m.Level*fx.MoveLevel));
        }
        return result.OrderBy(c=>c.Frame).ToArray();
    }

    internal static void Demo(int channel,int style,double volume,string path)
    {
        double[] times=channel switch{0=>[.56,1.43],1=>[.07,.54],_=>[.06,.18,.26,.355,.54,.65]};
        var cues=times.Select((t,i)=>Make(channel==0&&i>0?3:channel,style,t,volume)).OrderBy(c=>c.Frame).ToArray();
        Write(cues,0,(channel==0?2:1)*Rate,path,default);
    }

    public static bool Write(Cue[] score,long first,long count,string path,CancellationToken ct)
    {
        int next=0;
        while(next<score.Length&&score[next].Frame+score[next].Sound.Samples.Length/2<=first)next++;
        if(next>=score.Length||score[next].Frame>=first+count)return false;
        const int block=8192;
        double[] work=new double[block*2];
        short[] output=new short[block*2];
        using var file=new WaveFileWriter(path,new WaveFormat(Rate,16,2));
        long end=Math.Min(first+count,score[^1].Frame+Rate);
        for(long at=first;at<end;at+=block)
        {
            ct.ThrowIfCancellationRequested();
            int frames=(int)Math.Min(block,end-at);
            Array.Clear(work);
            while(next<score.Length&&score[next].Frame+score[next].Sound.Samples.Length/2<=at)next++;
            for(int i=next;i<score.Length&&score[i].Frame<at+frames;i++)
            {
                var c=score[i];var data=c.Sound.Samples;
                int dst=(int)Math.Max(0,(c.Frame-at)*2),src=(int)Math.Max(0,(at-c.Frame)*2);
                int length=Math.Min(data.Length-src,frames*2-dst);
                for(int j=0;j<length;j++)work[dst+j]+=c.Level*data[src+j];
            }
            for(int i=0;i<frames*2;i++)output[i]=(short)Math.Clamp(Math.Round(work[i]),short.MinValue,short.MaxValue);
            file.WriteSamples(output,0,frames*2);
        }
        return true;
    }
}
