using System.Buffers.Binary;
using System.Diagnostics;

namespace DogSC.Windows;

internal sealed partial class MediaTools
{
    public Task ProxyAsync(string input,string output,CancellationToken token)
        => RunAsync(FFmpeg,["-nostdin","-v","error","-n","-protocol_whitelist","file","-i",input,
            "-map","0:v:0","-map","0:a:0?","-vf","scale=w='min(1280,iw)':h=-2,format=yuv420p",
            "-c:v","libx264","-preset","ultrafast","-crf","21","-c:a","aac","-map_metadata","-1",
            "-movflags","+faststart",output],_=>{},token);

    public async Task<float[]> WaveformAsync(Clip clip,CancellationToken token)
    {
        if(!clip.HasAudio)return [];
        var info=new ProcessStartInfo(FFmpeg)
        {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true
        };
        foreach (var arg in (string[])["-nostdin","-v","error","-protocol_whitelist","file",..WaveInput(clip.Path),"-i",clip.Path,
            "-vn","-map","0:a:0","-ac","1","-ar","6000","-f","s16le","pipe:1"]) info.ArgumentList.Add(arg);
        token.ThrowIfCancellationRequested();
        using var process=Process.Start(info)!;
        using var registration=token.Register(()=>
        {
            try{process.Kill(true);}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
        });
        var error = process.StandardError.ReadToEndAsync();
        var bins=new float[Math.Clamp((int)Math.Ceiling(clip.Duration*36),1,180000)];
        double samplesPerBin=clip.Duration*6000/bins.Length;
        var buffer=new byte[65536];
        int pending=0;
        long sampleIndex=0;
        while(true)
        {
            int count=await process.StandardOutput.BaseStream.ReadAsync(buffer.AsMemory(pending)).ConfigureAwait(false);
            if(count==0)break;
            count+=pending;
            for(int i=0;i+1<count;i+=2)
            {
                int j=(int)(sampleIndex++/samplesPerBin);
                if(j>=bins.Length)break;
                float value=Math.Abs(BinaryPrimitives.ReadInt16LittleEndian(buffer.AsSpan(i))/32768f);
                bins[j]=Math.Max(value,bins[j]);
            }
            pending=count&1;
            if(pending!=0)buffer[0]=buffer[count-1];
        }
        await process.WaitForExitAsync().ConfigureAwait(false);
        await error.ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (process.ExitCode!=0) return [];
        for(int k=0;k<bins.Length;k++) bins[k]=MathF.Sqrt(bins[k]);
        return bins;
    }
}
