using NAudio.Wave;
using System.Runtime.InteropServices;

namespace DogSC.Windows;

/// <summary>100 Hz peaks from the mono frames actually written, including gaps in the capture clock.</summary>
internal sealed class NarrationMeter(double maximumDuration)
{
    private const int Frequency=100;
    private readonly List<float> peaks=[];
    private double received,last;
    internal double LastSignal {get{lock(peaks)return last;}}
    internal bool SilentPreroll {get{lock(peaks)return last==0&&received>=.25-1e-8;}}

    internal void Append(ReadOnlySpan<short> data,long at,int frames,int rate)
    {
        if(at<0||frames<=0||at+frames>maximumDuration*rate)return;
        lock(peaks)
        {
            received+=frames/(double)rate;
            int count=(int)Math.Ceiling((at+frames)*(double)Frequency/rate);
            while(peaks.Count<count)peaks.Add(0);
            for(int i=0;i<data.Length;)
            {
                int bin=(int)((at+i)*Frequency/rate);
                int end=(int)Math.Min(data.Length,((long)(bin+1)*rate+Frequency-1)/Frequency-at);
                int peak=0;
                while(i<end)peak=Math.Max(peak,Math.Abs((int)data[i++]));
                if(peak==0)continue;
                peaks[bin]=Math.Max(peaks[bin],peak/32768f);
                last=Math.Max(last,(at+i)/(double)rate);
            }
        }
    }

    internal float[] Read(double start,double end)
    {
        int first=Math.Max(0,(int)Math.Floor(start*Frequency));
        int last=(int)Math.Ceiling(Math.Min(end,maximumDuration)*Frequency);
        if(last<=first)return [];
        var result=new float[last-first];
        lock(peaks)
        {
            int count=Math.Min(peaks.Count,last)-first;
            if(count>0)peaks.CopyTo(first,result,0,count);
        }
        return result;
    }

    // No packets is not evidence of silence. Only restart a source that has delivered
    // a quarter second of all-zero samples before the picture starts.
    internal async Task<bool> NeedsRetry(CancellationToken ct)
    {
        for(int i=0;i<15&&LastSignal==0&&!SilentPreroll;i++)await Task.Delay(20,ct).ConfigureAwait(false);
        return SilentPreroll;
    }

    internal static bool HasSignal(string path,double start,double length,CancellationToken ct)
    {
        using var reader=new WaveFileReader(path);
        if(reader.WaveFormat.BitsPerSample!=16||reader.WaveFormat.Channels!=1)
            throw new InvalidDataException("无法读取旁白音频。");
        int rate=reader.WaveFormat.SampleRate;
        long first=(long)Math.Ceiling(start*rate-1e-7),limit=Math.Min(reader.Length/2,(long)Math.Floor((start+length)*rate+1e-7));
        if(limit<=first)return false;
        reader.Position=first*2;
        var block=new byte[8192];
        for(long remaining=(limit-first)*2;remaining>0;)
        {
            ct.ThrowIfCancellationRequested();
            int bytes=(int)Math.Min(remaining,block.Length);
            reader.ReadExactly(block.AsSpan(0,bytes));
            if(MemoryMarshal.Cast<byte,short>(block.AsSpan(0,bytes)).ContainsAnyExcept((short)0))return true;
            remaining-=bytes;
        }
        return false;
    }
}
