using System.Collections.Concurrent;

namespace DogSC.Windows;

/// <summary>DogSC's 24 kHz stereo gesture palette. The interaction mixer and the motion
/// timeline use the same PCM including the original delay to each visual accent.</summary>
internal static class MotionFoley
{
    internal const double Gain=.65;
    internal const int Rate=Feedback.Rate;
    private static readonly ConcurrentDictionary<string,Feedback.Take> Cache=new();
    internal static readonly string[] Gestures=["glyph","press","slide","push","dock","erase","reveal","bridge"];
    internal static readonly string[] Finishes=["soft","clear","deep"];
    internal static bool Known(string key)=>key.Split('.') is [var name,var finish]&&Gestures.Contains(name)&&Finishes.Contains(finish);
    internal static Feedback.Take Get(string key)=>Cache.GetOrAdd(key,Render);

    internal static (float left,float right) Frame(short[] data,double x)
    {
        int first=Math.Min((int)x*2,data.Length-2),next=Math.Min(first+2,data.Length-2);
        float f=(float)(x-Math.Floor(x));
        float Sample(int channel)=>data[first+channel]+(data[next+channel]-data[first+channel])*f;
        return (Sample(0),Sample(1));
    }
    private static Feedback.Take Render(string key)
    {
        var parts=key.Split('.');
        if(parts.Length!=2)throw new ArgumentException("请指定动效音色。");
        var (p,e,b)=parts[1] switch
        {
            "soft"=>(.91,.52,.8),"clear"=>(1.12,1d,.62),"deep"=>(.72,.64,1.18),
            _=>throw new ArgumentException("未知动效音色。")
        };
        var (hit,duration,max)=parts[0] switch
        {
            "glyph"=>(0.004,0.120,0.25),
            "press"=>(0.006,0.156,0.28),
            "slide"=>(0.120,0.390,0.21),
            "push"=>(0.245,0.606,0.225),
            "dock"=>(0.060,0.247,0.28),
            "erase"=>(0.045,0.221,0.25),
            "reveal"=>(0.095,0.515,0.19),
            "bridge"=>(0.320,0.93,0.185),
            _=>throw new ArgumentException("未知动效声音。")
        };
        var mix=new double[(int)(duration*Rate)*2];
        uint seed=0x1d0c5c;
        void Layer(double start,double attack,double decay,double from,double to,double level,double noise=0,double pan=0,double travel=0)
        {
            int first=(int)(start*Rate),end=Math.Min(mix.Length/2,(int)((start+attack+decay*7)*Rate));
            double phase=0,low=0,band=0;
            for(int i=first;i<end;i++)
            {
                double t=(i-first)/(double)Rate,a=Math.Min(1,t/attack);
                double u=noise>0?Math.Min(1,t/(attack+decay)):1-Math.Exp(-t/(attack+.013));
                double hz=from+(to-from)*u,signal;
                if(noise>0)
                {
                    seed=unchecked(seed*1664525u+1013904223u);
                    double white=seed/(double)uint.MaxValue*2-1,g=Math.Tan(Math.PI*hz/Rate);
                    double v=(band+g*(white-low))/(1+g*(g+noise));
                    band=2*v-band;low+=2*g*v;signal=v*Math.Sqrt(noise/g);
                }
                else{phase+=Math.Tau*hz/Rate;signal=Math.Sin(phase);}
                double gain=level*a*a*(3-2*a)*Math.Exp(-Math.Max(0,t-attack)/decay),position=pan+travel*u;
                mix[i*2]+=signal*gain*(1-position);mix[i*2+1]+=signal*gain*(1+position);
            }
        }
        switch(parts[0])
        {
            case "glyph":
                Layer(0, hit, 0.011, 2640*p, 910*p, e, noise: 0.87, pan: -0.09);
                Layer(0.001, 0.003, 0.016, 710*p, 440*p, b);
                Layer(0.002, 0.002, 0.009, 1350*p, 1230*p, 0.26*e);
                Layer(0.023, 0.002, 0.007, 1770*p, 870*p, 0.28*e, noise: 0.65, pan: 0.14);
                break;
            case "press":
                Layer(0, hit, 0.016, 510*p, 288*p, b);
                Layer(0.003, 0.002, 0.009, 3170*p, 2200*p, 0.74*e, noise: 0.63, pan: -0.08);
                Layer(0.005, 0.001, 0.012, 1240*p, 1080*p, 0.33*e);
                Layer(0.037, 0.003, 0.012, 885*p, 573*p, 0.26, pan: 0.08);
                Layer(0.037, 0.002, 0.006, 2160*p, 3050*p, 0.28*e, noise: 1.0);
                break;
            case "slide":
                Layer(0, hit, 0.048, 380*p, 1630*p, b, noise: 0.89, pan: -0.24, travel: 0.46);
                Layer(0.028, 0.067, 0.038, 4200*p, 1860*p, 0.32*e, noise: 0.81, pan: -0.14, travel: 0.33);
                Layer(0.064, 0.055, 0.051, 485*p, 247*p, 0.45, noise: 0.55, pan: 0.11);
                break;
            case "push":
                Layer(0, hit, 0.075, 185*p, 590*p, 0.84, noise: 0.72, pan: -0.11);
                Layer(0.021, 0.228, 0.061, 235*p, 970*p, 0.63*e, noise: 0.85, pan: 0.14);
                Layer(0.105, 0.14, 0.064, 184*p, 85*p, 0.54*b);
                Layer(0.174, 0.088, 0.057, 2400*p, 730*p, 0.19*e, noise: 1.0);
                break;
            case "dock":
                Layer(0, 0.053, 0.008, 550*p, 1830*p, 0.48*e, noise: 0.95, pan: -0.13);
                Layer(hit-0.004, 0.004, 0.028, 344*p, 183*p, b);
                Layer(hit-0.002, 0.002, 0.014, 980*p, 692*p, 0.38*e);
                Layer(hit, 0.002, 0.009, 2580*p, 1095*p, 0.56*e, noise: 0.7, pan: 0.12);
                Layer(hit+0.024, 0.002, 0.016, 423*p, 304*p, 0.15);
                break;
            case "erase":
                Layer(0, hit, 0.017, 850*p, 3550*p, 0.82*e, noise: 0.75, pan: -0.12, travel: 0.21);
                Layer(hit-0.004, 0.005, 0.025, 1320*p, 211*p, b, noise: 0.51, pan: 0.13, travel: -0.23);
                Layer(hit, 0.002, 0.013, 774*p, 255*p, 0.46*b);
                Layer(hit+0.014, 0.002, 0.009, 2420*p, 1020*p, 0.40*e, noise: 1.1);
                break;
            case "reveal":
                Layer(0, hit, 0.061, 880*p, 2040*p, 0.52*e, noise: 0.83, pan: 0.16);
                Layer(hit-0.019, 0.021, 0.052, 385*p, 344*p, 0.80*b);
                Layer(hit-0.002, 0.006, 0.070, 710*p, 698*p, 0.46*e, pan: -0.12);
                Layer(hit, 0.005, 0.037, 1709*p, 1716*p, 0.13*e, pan: 0.16);
                Layer(hit+0.016, 0.031, 0.078, 578*p, 340*p, 0.19, noise: 0.30, pan: -0.15);
                break;
            case "bridge":
                Layer(0, hit, 0.105, 298*p, 1870*p, 0.60*e, noise: 0.66, pan: -0.2, travel: 0.31);
                Layer(0.036, 0.300, 0.111, 215*p, 817*p, 0.82*b, noise: 0.93, pan: 0.14);
                Layer(0.232, 0.13, 0.121, 1230*p, 230*p, 0.53, noise: 0.57, pan: 0.27, travel: -0.34);
                Layer(0.197, 0.12, 0.105, 138*p, 96*p, 0.39*b);
                break;
        }
        double[] floor=[0,0];double peak=.0001;
        for(int i=0;i<mix.Length;i++)
        {
            floor[i%2]+=.011*(mix[i]-floor[i%2]);
            mix[i]=(mix[i]-floor[i%2])*Math.Min(1,(mix.Length/2-1-i/2)/(.018*Rate));
            peak=Math.Max(peak,Math.Abs(mix[i]));
        }
        double factor=max*short.MaxValue/peak;
        return new(mix.Select(v=>(short)Math.Round(v*factor,MidpointRounding.AwayFromZero)).ToArray(),(int)Math.Round(hit*Rate));
    }
}
