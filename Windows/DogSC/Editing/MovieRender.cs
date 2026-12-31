using System.Globalization;

namespace DogSC.Windows;

internal sealed partial class MediaTools
{
    public async Task<double> AudioDurationAsync(string path, CancellationToken ct)
    {
        var lines = new List<string>();
        await RunAsync(ffprobe, ["-v","error","-protocol_whitelist","file",..WaveInput(path),"-select_streams","a:0","-show_entries",
            "stream=codec_type:format=duration","-of","default=noprint_wrappers=1:nokey=1",path],
            lines.Add, ct).ConfigureAwait(false);
        if (!lines.Contains("audio") || !double.TryParse(lines.LastOrDefault(), NumberStyles.Float,
                CultureInfo.InvariantCulture, out double seconds) || !double.IsFinite(seconds) || seconds<=0)
            throw new InvalidDataException("找不到可播放的音轨。");
        return seconds;
    }

    public async Task<RenderResult> RenderAsync(Movie movie, ExportOptions options, string destination,
        IProgress<RenderProgress>? progress, CancellationToken token, bool replace = false,ExportScope? scope=null,
        ExportCache? prepared=null)
    {
        token.ThrowIfCancellationRequested();
        destination = Path.GetFullPath(destination);
        bool video = options.Format != FormatKind.Audio;
        string ext = video ? ".mp4" : ".m4a";
        if (!Path.GetExtension(destination).Equals(ext,StringComparison.OrdinalIgnoreCase))
            throw new IOException($"请使用 {ext} 扩展名。");
        if (movie.Files.Contains(destination,StringComparer.OrdinalIgnoreCase) ||
            (video && File.Exists(Clip.Sidecar(destination))))
            throw new IOException("请另选文件名。原片、音轨及点击记录不能覆盖。");
        if (!replace && File.Exists(destination)) throw new IOException("导出目标已存在。");
        if (!video && (!movie.HasAudio || movie.Sound.Mute)) throw new InvalidOperationException("没有可导出的音轨。");

        ProjectFile.ValidateComposition(movie);
        var plan = RenderPlan.Create(movie,options,scope);
        var profile = video ? await VideoEncoding.SelectAsync(this,options.Encoder,options.Format,plan.Width,
            plan.Height,plan.Fps,false,token).ConfigureAwait(false) : new VideoEncoding(EncoderKind.Software,FormatKind.Audio);
        bool fallback = video && options.Encoder is not (EncoderKind.Automatic or EncoderKind.Software)
            && profile.Engine == EncoderKind.Software;
        string parent = Path.GetDirectoryName(destination)!;
        while (true)
        {
            var scratch = Directory.CreateTempSubdirectory("dogsc-media-");
            string temp = Path.Combine(parent,$".dogsc-{Guid.NewGuid():N}{ext}");
            try
            {
                token.ThrowIfCancellationRequested();
                RenderResult? cached=null;
                if(prepared!=null&&scope==null&&video)
                    cached=await prepared.CopyAsync(movie,options,temp,token).ConfigureAwait(false);
                if(cached==null)
                    await RenderPartsAsync(movie, plan, options, profile, scratch.FullName, temp, progress, token)
                        .ConfigureAwait(false);
                progress?.Report(new(.99,"检查成片"));
                token.ThrowIfCancellationRequested();
                if (video)
                {
                    var saved = await ProbeAsync(temp).ConfigureAwait(false);
                    if (saved.Width != plan.Width || saved.Height != plan.Height ||
                        saved.HasAudio != (movie.HasAudio && !movie.Sound.Mute) ||
                        saved.Fps != plan.Fps || Math.Abs(saved.Duration - plan.Duration) > 1.6/plan.Fps)
                        throw new InvalidDataException($"导出检查未通过。预期 {plan.Duration:0.000} 秒，得到 {saved.Duration:0.000} 秒。");
                }
                if (movie.HasAudio && !movie.Sound.Mute)
                {
                    double seconds = await AudioDurationAsync(temp,token).ConfigureAwait(false);
                    if (Math.Abs(seconds-plan.Duration) > .10)
                        throw new InvalidDataException($"导出音轨时长异常。预期 {plan.Duration:0.000} 秒，得到 {seconds:0.000} 秒。");
                }
                token.ThrowIfCancellationRequested();
                File.Move(temp,destination,replace);
                return cached??new(plan.Duration,video ? profile.Name : "AAC",fallback);
            }
            catch (Exception e) when (profile.Engine != EncoderKind.Software && (e is InvalidOperationException or InvalidDataException))
            {
                token.ThrowIfCancellationRequested();
                progress?.Report(new(0,"硬件编码失败，正在用 CPU 重新导出"));
                profile = new(EncoderKind.Software,options.Format);
                prepared=null;
                fallback = true;
            }
            finally
            {
                TakeFiles.TryDelete(temp);
                ClearScratch(scratch);
            }
        }
    }

    internal static void ClearScratch(DirectoryInfo folder)
    {
        // Only the generated, flat scratch files are eligible for deletion.
        try
        {
            foreach (var item in folder.EnumerateFiles()) TakeFiles.TryDelete(item.FullName);
            folder.Delete();
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private async Task RenderPartsAsync(Movie movie, RenderPlan plan, ExportOptions options, VideoEncoding codec,
        string folder, string output, IProgress<RenderProgress>? progress, CancellationToken token)
    {
        var sound=await PrepareAudioAsync(movie,plan,folder,progress,token).ConfigureAwait(false);
        double initial=movie.Sound.MatchLoudness?.12:movie.Sound.Adaptive?.06:0;
        bool combine = plan.Parts.Length > 1;
        bool video = options.Format != FormatKind.Audio;
        var join = new List<string> { "ffconcat version 1.0" };
        foreach (var part in plan.Parts)
        {
            token.ThrowIfCancellationRequested();
            string name = $"part{part.Index:D4}.mkv";
            string file = combine ? Path.Combine(folder,name) : output;
            double elapsed=part.Offset-plan.Parts[0].Offset;
            string label = $"{(video ? codec.Name : "音频")}   ·   片段 {part.Index+1-plan.Parts[0].Index} / {plan.Parts.Length}";
            progress?.Report(new(initial+(.94-initial) * elapsed / plan.Duration,label));
            var graph = new RenderGraph(movie,plan,part,folder,token,sound);
            var args = await Task.Run(() => graph.Build(options,codec,combine,file),token).ConfigureAwait(false);
            await RunAsync(FFmpeg,args,line =>
            {
                if (line.StartsWith("out_time_us=") && long.TryParse(line.AsSpan(12),out long time))
                    progress?.Report(new(initial+(.94-initial)*(elapsed+Math.Clamp(time/1e6,0,part.Length))/plan.Duration,label));
            },token,folder,feed:graph.Composed?(pipe,ct)=>ComposeAsync(pipe,movie,plan,part,ct):null).ConfigureAwait(false);
            if (combine)
            {
                // Relative names contain only a fixed prefix and digits. No user path enters the concat manifest.
                join.Add($"file {name}");
                join.Add($"duration {Number(part.Length)}");
            }
        }
        if (!combine) return;
        progress?.Report(new(.95,"拼接视频与音轨"));
        await File.WriteAllLinesAsync(Path.Combine(folder,"parts.txt"),join,token).ConfigureAwait(false);
        var args2 = new List<string> { "-nostdin","-v","error","-n","-f","concat","-safe","1","-protocol_whitelist",
            "file","-i","parts.txt" };
        if (video)
        {
            args2.AddRange(["-map","0:v:0","-c:v","copy"]);
            if (options.Format == FormatKind.Hevc) args2.AddRange(["-tag:v","hvc1"]);
        }
        if (movie.HasAudio && !movie.Sound.Mute)
            args2.AddRange(["-map","0:a:0","-af","asetpts=N/SR/TB","-c:a","aac","-b:a","192k"]);
        args2.AddRange(["-movflags","+faststart","-map_metadata","-1","-t",Number(plan.Duration),output]);
        await RunAsync(FFmpeg,args2.ToArray(),_=>{},token,folder).ConfigureAwait(false);
    }
}
