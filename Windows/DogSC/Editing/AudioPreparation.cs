using System.Collections.Concurrent;
using System.Diagnostics;

namespace DogSC.Windows;

internal sealed class AudioPreparation
{
    internal Dictionary<string,string> Voices {get;}=new(StringComparer.OrdinalIgnoreCase);
    internal double OutputGain {get;set;}=1;
    internal string For(string path)=>Voices.GetValueOrDefault(path,path);
}

internal sealed partial class MediaTools
{
    // Cache measurements, not the user's decoded audio. A changed file invalidates its profile.
    private static readonly ConcurrentDictionary<RenderStorage.Stamp,(double gain,double peak)> measurements=[];
    private static readonly SemaphoreSlim soundReaders=new(2);
    // Some periodic PCM signals also score 100 in the MPEG-TS probe. Only select the
    // wave demuxer when the actual envelope is present, not on extension alone.
    internal static string[] WaveInput(string path)
    {
        if(!Path.GetExtension(path).Equals(".wav",StringComparison.OrdinalIgnoreCase))return [];
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        Span<byte> header=stackalloc byte[12];
        if(stream.ReadAtLeast(header,12,false)==12&&header[8..].SequenceEqual("WAVE"u8)&&
            (header[..4].SequenceEqual("RIFF"u8)||header[..4].SequenceEqual("RF64"u8)))return ["-f","wav"];
        return [];
    }

    private static string[] SourcePcm(string file)=>["-v","error","-nostdin","-protocol_whitelist","file",
        ..WaveInput(file),"-i",file,"-vn","-dn","-sn","-map","0:a:0","-ac","2","-ar","48000","-c:a","pcm_f32le","-f","f32le","pipe:1"];

    private async Task<long> ReadRawAsync(string[] args,Func<Memory<byte>,ValueTask> consume,CancellationToken ct,string? folder=null)
    {
        ct.ThrowIfCancellationRequested();
        var info=new ProcessStartInfo(FFmpeg){WorkingDirectory=folder??Path.GetTempPath(),
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(string arg in args)info.ArgumentList.Add(arg);
        using var process=Process.Start(info)!;
        void Stop()
        {
            try{if(!process.HasExited)process.Kill(true);}
            catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
        }
        using var registration=ct.Register(Stop);
        var error=process.StandardError.ReadToEndAsync();
        var buffer=new byte[192000];
        long read=0;
        try
        {
            while(true)
            {
                int n=await process.StandardOutput.BaseStream.ReadAtLeastAsync(buffer,buffer.Length,false,ct).ConfigureAwait(false);
                if(n==0)break;
                await consume(buffer.AsMemory(0,n)).ConfigureAwait(false);
                read+=n;
            }
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            string detail=await error.ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if(process.ExitCode!=0)throw new InvalidDataException("读取音频失败。"+detail.Trim());
            return read;
        }
        finally{Stop();}
    }

    internal async Task<Loudness> MeasureSourceAsync(string file,CancellationToken ct)
    {
        var meter=new Loudness();
        await ReadRawAsync(SourcePcm(file),data=>{meter.Read(data.Span);return ValueTask.CompletedTask;},ct).ConfigureAwait(false);
        return meter;
    }

    private async Task<string> PrepareVoiceAsync(string file,string output,CancellationToken ct)
    {
        var src=new FileInfo(file);
        var stamp=new RenderStorage.Stamp(src.FullName,src.Length,src.LastWriteTimeUtc.Ticks);
        if(!measurements.TryGetValue(stamp,out var profile))
        {
            var meter=await MeasureSourceAsync(file,ct).ConfigureAwait(false);
            profile=(meter.SourceGain,meter.Peak);
            if(measurements.Count>2048)measurements.Clear();
            measurements.TryAdd(stamp,profile);
        }
        if(profile.gain==1&&profile.peak<=Loudness.Knee)return file;
        // Keep the original audio as the reference for every occurrence. Reuse one seekable copy
        // across all edits in this render, including speed changes and non-contiguous ranges.
        var smooth=new SourceLevel(profile.gain);
        await RunAsync(FFmpeg,["-v","error","-nostdin","-n","-f","f32le","-ar","48000","-ac","2","-i","pipe:0",
            "-map","0:a","-c:a","flac","-compression_level","2","-sample_fmt","s32",output],_=>{},ct,
            feed:(pipe,token)=>ReadRawAsync(SourcePcm(file),data=>
            {
                smooth.Apply(data.Span);
                return pipe.WriteAsync(data,token);
            },token)).ConfigureAwait(false);
        return output;
    }

    private static IEnumerable<string> VoiceFiles(Movie movie,RenderPlan plan)
    {
        foreach(var part in plan.Parts)
        {
            var scene=part.Scene;
            if(scene.Edit.VideoSound!=null||scene.Edit.FreezeAt!=null||scene.Edit.Volume==0)continue;
            var src=scene.Source;
            if(src.Microphone!=null)
            {
                if(scene.Edit.Channels.Level(movie.Sound,true)>0)yield return src.Microphone;
            }
            else if(scene.Edit.Channels.Level(movie.Sound,false)>0)
            {
                if(src.SystemAudio!=null)yield return src.SystemAudio;
                else if(src.Video.HasAudio)yield return src.Video.Path;
            }
        }
        double first=plan.Parts[0].Offset,last=first+plan.Duration;
        foreach(var item in movie.SoundItems.Where(e=>e.Start<last&&e.End>first&&e.Audio.Gain>0&&
            (e.Kind==ElementKind.Narration||e.Audio.Voice)))yield return item.File!;
    }

    internal async Task<AudioPreparation> PrepareAudioAsync(Movie movie,RenderPlan plan,string folder,
        IProgress<RenderProgress>? progress,CancellationToken ct)
    {
        var result=new AudioPreparation();
        if(movie.Sound.Mute||!movie.HasAudio)return result;
        if(movie.Sound.Adaptive)
        {
            string[] voices=VoiceFiles(movie,plan).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            int completed=0;
            await Parallel.ForEachAsync(voices.Select((path,n)=>(path,n)),new ParallelOptions
                {MaxDegreeOfParallelism=2,CancellationToken=ct},async (item,token)=>
            {
                await soundReaders.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    string prepared=await PrepareVoiceAsync(item.path,Path.Combine(folder,$"voice-{item.n}.flac"),token).ConfigureAwait(false);
                    lock(result)
                    {
                        result.Voices[item.path]=prepared;
                        progress?.Report(new(.055*++completed/voices.Length,"校准原声与旁白"));
                    }
                }
                finally{soundReaders.Release();}
            }).ConfigureAwait(false);
        }
        if(!movie.Sound.MatchLoudness)return result;
        var meter=new Loudness();
        var options=new ExportOptions(FormatKind.Audio);
        foreach(var part in plan.Parts)
        {
            ct.ThrowIfCancellationRequested();
            var graph=new RenderGraph(movie,plan,part,folder,ct,result);
            var args=graph.Build(options,new(EncoderKind.Software,FormatKind.Audio),false,"pipe:1",measureMix:true);
            long read=await ReadRawAsync(args,data=>{meter.Read(data.Span);return ValueTask.CompletedTask;},ct,folder).ConfigureAwait(false);
            if(read!=part.Samples*8)throw new InvalidDataException("响度测量未读到完整混音。");
            double fraction=(part.Offset+part.Length-plan.Parts[0].Offset)/plan.Duration;
            progress?.Report(new(.06+.06*fraction,"测量导出范围的混音响度"));
        }
        result.OutputGain=meter.ProgrammeGain;
        return result;
    }
}
