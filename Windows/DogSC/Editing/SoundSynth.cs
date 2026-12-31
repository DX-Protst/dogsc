using System.Runtime.InteropServices;
using System.Text.Json;

namespace DogSC.Windows;

/// <summary>Offline, deterministic 48 kHz effects. Positions are local seconds within a new asset.</summary>
internal static class SoundSynth
{
    internal const int Rate=48000;
    internal static readonly Dictionary<string,double> Duration=new(StringComparer.Ordinal)
    {
        ["whoosh"]=.6,["swoosh_down"]=.6,["riser"]=1.5,["hit"]=.5,["boom"]=1.6,["click"]=.05,["tick"]=.05,
        ["pop"]=.12,["ding"]=1.2,["chime"]=1.8,["shimmer"]=1.4,["glitch"]=.3,["tone"]=.5
    };
    internal sealed record Effect(string Type,double At,double Duration,double Gain,double Pan,double? Pitch,double Speed,short[]? Pcm)
    {
        internal static Effect Parse(JsonElement item)
        {
            string type=item.Text("type",max:80);
            bool foley=MotionFoley.Known(type);
            if(!foley&&!SoundSynth.Duration.ContainsKey(type))throw new InvalidDataException("不支持的声音类型 "+type);
            if(foley&&item.Has("pitch")||!foley&&item.Has("rate"))
                throw new InvalidDataException("动效声音使用 rate 调速，合成音效使用 pitch 调音高。");
            double at=item.Number("at",0,0,60),speed=item.Number("rate",1,.75,1.25);
            double? pitch=item.Has("pitch")?item.Number("pitch",min:20,max:20000):null;
            double gain=item.Number("volume",.8,0,1.5),pan=item.Number("pan",0,-1,1);
            var pcm=foley?MotionFoley.Get(type).Samples:null;
            double natural=pcm==null?SoundSynth.Duration[type]:pcm.Length/(2d*MotionFoley.Rate*speed);
            double duration=item.Number("duration",natural,1d/Rate,60);
            return new(type,at,pcm==null?duration:Math.Min(duration,natural),gain,pan,pitch,speed,pcm);
        }
    }

    internal static float[] Mix(Effect[] events,CancellationToken ct)
    {
        if(events.Length is 0 or >256)throw new InvalidDataException("每个声音需要 1 至 256 个事件。");
        double length=Math.Max(.05,events.Max(x=>x.At+x.Duration)+.05);
        if(length>60)throw new InvalidDataException("总时长包含 50 毫秒尾音，不能超过 60 秒。");
        int frames=(int)(length*Rate);
        float[] stereo=new float[frames*2];
        for(int j=0;j<events.Length;j++)
        {
            ct.ThrowIfCancellationRequested();
            var e=events[j];
            double duration=Math.Max(.01,e.Duration);
            int start=(int)(e.At*Rate),count=Math.Min((int)(duration*Rate),frames-start);
            float left=(float)(e.Gain*Math.Cos((e.Pan+1)*Math.PI/4)),right=(float)(e.Gain*Math.Sin((e.Pan+1)*Math.PI/4));
            if(e.Pcm!=null)
            {
                double step=MotionFoley.Rate*e.Speed/Rate;
                float scale=(float)(MotionFoley.Gain*Math.Sqrt(2)/.9/32768);
                for(int i=0;i<count;i++)
                {
                    var (l,r)=MotionFoley.Frame(e.Pcm,i*step);
                    float tail=Math.Min(1,(count-1-i)/144f);
                    stereo[(start+i)*2]+=l*scale*left*tail;
                    stereo[(start+i)*2+1]+=r*scale*right*tail;
                }
            }
            else
            {
                var seed=(ulong)(j+1)^(ulong)(e.At*1000)^0xd065c001UL;
                Voice(e,duration,count,seed,stereo.AsSpan(start*2,count*2),left,right,ct);
            }
        }
        for(int i=0;i<stereo.Length;i++)stereo[i]=MathF.Tanh(stereo[i]*.9f);
        return stereo;
    }

    private static void Voice(Effect e,double duration,int count,ulong seed,Span<float> dst,float left,float right,CancellationToken ct)
    {
        double Noise()
        {
            unchecked
            {
                seed+=0x9e3779b97f4a7c15;
                ulong z=seed;
                z=(z^(z>>30))*0xbf58476d1ce4e5b9;
                z=(z^(z>>27))*0x94d049bb133111eb;
                return ((z^(z>>31))>>40)/8388607.5-1;
            }
        }
        double phase=0,low=0,band=0,hold=0;
        int fade=Math.Min(144,count/2);
        double[] ratios=e.Type switch{"chime"=>[1,1.25,1.5],"shimmer"=>[1,1.5,2,2.5,3],_=>[1]};
        double passive=e.Type switch{"chime"=>.12,"shimmer"=>.07,_=>0};
        double Bell(double time)
        {
            double sum=0;
            for(int n=0;n<ratios.Length;n++)
            {
                double t=time-n*passive;
                if(t<0)break;
                double hz=e.Pitch??(e.Type=="shimmer"?1320:e.Type=="chime"?660:880);
                double theta=Math.Tau*hz*ratios[n]*t;
                double decay=t/Math.Max(duration,.2)*1.5;
                double v=Math.Sin(theta)*Math.Exp(-3*decay);
                if(e.Type!="tone")
                    v+=.45*Math.Sin(theta*2.76)*Math.Exp(-5*decay)+.25*Math.Sin(theta*5.4)*Math.Exp(-8*decay)
                        +.12*Math.Sin(theta*8.93)*Math.Exp(-12*decay);
                sum+=v*Math.Min(t/.004,1)*.35/Math.Sqrt(ratios.Length);
            }
            return sum;
        }
        for(int i=0;i<count;i++)
        {
            if((i&8191)==0)ct.ThrowIfCancellationRequested();
            double x=i/(double)Math.Max(1,count-1),t=i/(double)Rate,sample;
            switch(e.Type)
            {
                case "whoosh":case "swoosh_down":
                    bool up=e.Type=="whoosh";
                    double centre=up?300+4200*x*x:4500-4100*x;
                    double f=2*Math.Sin(Math.PI*centre/Rate);
                    low+=f*band;
                    band+=f*(Noise()-low-.5*band);
                    sample=band*Math.Sin(Math.PI*Math.Pow(x,up ? .7 : .4))*.9;
                    break;
                case "riser":
                    phase+=Math.Tau*(e.Pitch??180)*Math.Pow(2,2.5*x)/Rate;
                    sample=(Math.Sin(phase)*.5+Math.Sin(phase*1.5)*.2)*x*x*.6+Noise()*x*x*x*.25;
                    break;
                case "hit":case "boom":
                    bool boom=e.Type=="boom";
                    phase+=Math.Tau*(e.Pitch??(boom?55:90))*(1+2.5*Math.Exp(-t*30))/Rate;
                    sample=Math.Sin(phase)*Math.Exp(-t*(boom?2.2:7))+Noise()*Math.Exp(-t*60)*.5;
                    break;
                case "click":case "tick":
                    double hz=e.Pitch??(e.Type=="click"?2200:3500);
                    sample=Math.Sin(Math.Tau*hz*t)*Math.Exp(-t*180)*.8+Noise()*Math.Exp(-t*400)*.3;
                    break;
                case "pop":
                    phase+=Math.Tau*(e.Pitch??500)*(1+1.8*Math.Exp(-t*60))/Rate;
                    sample=Math.Sin(phase)*Math.Exp(-t*35);
                    break;
                case "glitch":
                    if(i%(Rate/900)==0)hold=Noise();
                    sample=hold*((i/1440)%2==0?1:.15)*(1-x)*.6;
                    break;
                default:sample=Bell(t);break;
            }
            float mono=(float)(sample*Math.Min(1,Math.Min(i,count-1-i)/(double)Math.Max(1,fade)));
            dst[i*2]+=mono*left;dst[i*2+1]+=mono*right;
        }
    }
}

internal sealed partial class MediaTools
{
    internal async Task<double> CreateEffectAsync(JsonElement[] events,string output,CancellationToken ct)
    {
        var data=await Task.Run(()=>SoundSynth.Mix(events.Select(SoundSynth.Effect.Parse).ToArray(),ct),ct).ConfigureAwait(false);
        var bytes=MemoryMarshal.AsBytes(data.AsSpan()).ToArray();
        await RunAsync(FFmpeg,["-nostdin","-n","-v","error","-f","f32le","-ar","48000","-ac","2","-i","pipe:0",
            "-c:a","aac","-b:a","192k","-movflags","+faststart",output],_=>{},ct,
            feed:(pipe,token)=>pipe.WriteAsync(bytes,token).AsTask()).ConfigureAwait(false);
        return data.Length/(2d*SoundSynth.Rate);
    }
}
