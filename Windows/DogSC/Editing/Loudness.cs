using System.Runtime.InteropServices;

namespace DogSC.Windows;

/// <summary>48 kHz stereo BS.1770 meter, matching the 400 ms overlapping blocks used by AudioLoudnessAnalyzer.swift.</summary>
internal sealed class Loudness
{
    private struct Section
    {
        private double d1,d2;
        public double Process(double x,double b0,double b1,double b2,double a1,double a2)
        {
            double output=b0*x+d1;
            d1=b1*x-a1*output+d2;
            d2=b2*x-a2*output;
            return output;
        }
    }
    private struct KWeight
    {
        private Section shelf,highPass;
        public double Filter(float sample)
        {
            double x=shelf.Process(sample,1.53512485958697,-2.69169618940638,1.19839281085285,
                -1.69065929318241,.73248077421585);
            return highPass.Process(x,1,-2,1,-1.99004745483398,.99007225036621);
        }
    }
    private KWeight left,right;
    private double energy;
    private int frames;
    private readonly List<double> hops=[];
    internal double Peak {get;private set;}
    internal const double Ceiling=.84140;
    internal const double Knee=.66834;
    internal void Read(ReadOnlySpan<byte> pcm)
    {
        if(pcm.Length%8!=0)throw new InvalidDataException("声音帧长度不完整。");
        Read(MemoryMarshal.Cast<byte,float>(pcm));
    }
    internal void Read(ReadOnlySpan<float> pcm)
    {
        if(pcm.Length%2!=0)throw new InvalidDataException("声音帧长度不完整。");
        for(int i=0;i<pcm.Length;i+=2)
        {
            float l=float.IsFinite(pcm[i])?pcm[i]:0;
            float r=float.IsFinite(pcm[i+1])?pcm[i+1]:0;
            Peak=Math.Max(Peak,Math.Max(Math.Abs(l),Math.Abs(r)));
            double a=left.Filter(l),b=right.Filter(r);
            energy+=a*a+b*b;
            if(++frames==4800)
            {
                hops.Add(energy/4800);
                energy=0;frames=0;
            }
        }
    }
    internal static double? Integrated(IReadOnlyList<double> windows)
    {
        double floor=Math.Pow(10,(-70+.691)/10),audible=Math.Pow(10,(-42+.691)/10);
        double sum=0;
        int passed=0,meaningful=0;
        double Block(int i)=>(windows[i]+windows[i-1]+windows[i-2]+windows[i-3])*.25;
        for(int i=3;i<windows.Count;i++)
        {
            double block=Block(i);
            if(block>audible)meaningful++;
            if(block>floor){sum+=block;passed++;}
        }
        if(meaningful<8||passed==0)return null;
        double relativeGate=sum/passed*.1;
        sum=0;passed=0;
        for(int i=3;i<windows.Count;i++)
        {
            double block=Block(i);
            if(block>floor&&block>relativeGate){sum+=block;passed++;}
        }
        if(passed==0)return null;
        double measured=-.691+10*Math.Log10(sum/passed);
        return double.IsFinite(measured)&&measured>=-42?measured:null;
    }
    internal double? Lufs=>Integrated(hops);
    internal double SourceGain=>Lufs is {} value?Math.Pow(10,Math.Clamp(-16-value,0,14)/20):1;
    internal double ProgrammeGain=>Peak<=0?1:Math.Min(Ceiling/Peak,Lufs is {} value?
        Math.Pow(10,Math.Min(-16-value,14)/20):1);
}

/// <summary>Stereo-linked peak protection on the original source, before any timeline cut.</summary>
internal sealed class SourceLevel(double gain)
{
    private double envelope=1;
    private static readonly double Attack=Math.Exp(-1/(.0008*48000)),Release=Math.Exp(-1/(.065*48000));
    internal void Apply(Span<byte> pcm)
    {
        if(pcm.Length%8!=0)throw new InvalidDataException("声音帧长度不完整。");
        var data=MemoryMarshal.Cast<byte,float>(pcm);
        const double knee=Loudness.Knee,span=Loudness.Ceiling-knee;
        static float Limit(double sample)=>Math.Abs(sample)>knee?
            (float)Math.CopySign(knee+span*Math.Tanh((Math.Abs(sample)-knee)/span),sample):(float)sample;
        for(int i=0;i<data.Length;i+=2)
        {
            double l=float.IsFinite(data[i])?data[i]*gain:0;
            double r=float.IsFinite(data[i+1])?data[i+1]*gain:0;
            double peak=Math.Max(Math.Abs(l),Math.Abs(r));
            double target=peak>knee?Math.Min(1,(knee+span*.5)/peak):1;
            double coefficient=target<envelope?Attack:Release;
            envelope=coefficient*envelope+(1-coefficient)*target;
            data[i]=Limit(l*envelope);data[i+1]=Limit(r*envelope);
        }
    }
}
