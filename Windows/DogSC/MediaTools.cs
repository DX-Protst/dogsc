using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace DogSC.Windows;

internal sealed partial class MediaTools
{
    public string FFmpeg { get; }
    private readonly string ffprobe;

    private MediaTools(string directory)
    {
        FFmpeg = Path.Combine(directory, "ffmpeg.exe");
        ffprobe = Path.Combine(directory, "ffprobe.exe");
    }

    public static MediaTools Find()
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        var winget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Links");
        return Locate(path.Split(';').Prepend(MediaEnginePackage.Target(MediaEnginePackage.Root))
            .Prepend(AppContext.BaseDirectory).Append(winget))??
            throw new FileNotFoundException("找不到 FFmpeg 和 ffprobe。请在「体验设置 → 通用」里准备录制与剪辑组件，或将两个程序放到 DogSC 同目录。");
    }

    internal static bool Available
    {
        get{try{_=Find();return true;}catch(FileNotFoundException){return false;}}
    }
    internal static MediaTools? Locate(IEnumerable<string> directories)
    {
        foreach (string entry in directories)
        {
            var directory = entry.Trim().Trim('"');
            if (!Path.IsPathFullyQualified(directory)) continue;
            var tools = new MediaTools(directory);
            if (File.Exists(tools.FFmpeg) && File.Exists(tools.ffprobe)) return tools;
        }
        return null;
    }

    public async Task<Clip> ProbeAsync(string path)
    {
        path = Path.GetFullPath(path);
        if (!File.Exists(path)) throw new FileNotFoundException("找不到视频文件。", path);
        if(Clip.Picture(path))
        {
            using var codec=SkiaSharp.SKCodec.Create(path)??throw new InvalidDataException("无法解码图片。");
            var size=codec.Info;
            bool swap=codec.EncodedOrigin is SkiaSharp.SKEncodedOrigin.LeftBottom or SkiaSharp.SKEncodedOrigin.LeftTop or
                SkiaSharp.SKEncodedOrigin.RightTop or SkiaSharp.SKEncodedOrigin.RightBottom;
            if(size.Width<2||size.Height<2||(long)size.Width*size.Height>64_000_000)
                throw new InvalidDataException("图片尺寸无效，支持 6400 万像素以内的图片。");
            double k=Math.Min(1,4096d/Math.Max(size.Width,size.Height));
            return new(path,RenderPlan.Even((swap?size.Height:size.Width)*k),RenderPlan.Even((swap?size.Width:size.Height)*k),5,30,false);
        }
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var json = new StringBuilder();
        await RunAsync(ffprobe, ["-v", "error", "-protocol_whitelist", "file", "-show_entries",
            "stream=codec_type,width,height,avg_frame_rate,duration:stream_side_data=rotation:format=duration",
            "-of", "json", path], line => json.AppendLine(line), timeout.Token);
        using var doc = JsonDocument.Parse(json.ToString());
        var streams = doc.RootElement.GetProperty("streams").EnumerateArray().ToArray();
        var video = streams.FirstOrDefault(s => s.GetProperty("codec_type").GetString() == "video");
        if (video.ValueKind == JsonValueKind.Undefined) throw new InvalidDataException("文件中没有视频轨道。");
        int w = video.GetProperty("width").GetInt32(), h = video.GetProperty("height").GetInt32();
        if (video.TryGetProperty("side_data_list", out var meta) &&
            meta.EnumerateArray().Any(v => v.TryGetProperty("rotation", out var angle) && angle.GetInt32() % 180 != 0))
            (w, h) = (h, w);
        if (!video.TryGetProperty("duration", out var length))
            doc.RootElement.GetProperty("format").TryGetProperty("duration", out length);
        if (length.ValueKind != JsonValueKind.String ||
            !double.TryParse(length.GetString(), CultureInfo.InvariantCulture, out double duration) ||
            !double.IsFinite(duration) || duration <= 0 || duration > 86400 || w < 2 || h < 2)
            throw new InvalidDataException("视频尺寸或时长无效。预览版支持 24 小时内的单个视频。");
        var rate = video.GetProperty("avg_frame_rate").GetString()!.Split('/');
        int fps = rate.Length == 2 && double.TryParse(rate[0], out var n) &&
            double.TryParse(rate[1], out var d) && d > 0 && n / d >= 45 ? 60 : 30;
        return new(path, w & ~1, h & ~1, duration, fps, streams.Any(s => s.GetProperty("codec_type").GetString() == "audio"));
    }

    internal static async Task RunAsync(string program, string[] args, Action<string> read, CancellationToken token,
        string? work = null, Action<string>? onError = null,Func<Stream,CancellationToken,Task>? feed=null)
    {
        var start = new ProcessStartInfo(program) {
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = feed!=null,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = work ?? Path.GetTempPath(), UseShellExecute = false, CreateNoWindow = true
        };
        foreach (string arg in args) start.ArgumentList.Add(arg);
        token.ThrowIfCancellationRequested();
        using var process = Process.Start(start) ?? throw new InvalidOperationException("无法启动 FFmpeg。");
        using var cancellation = token.Register(() => {
            try { process.Kill(true); } catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        });
        async Task<string> CollectErrorAsync()
        {
            var tail = new StringBuilder();
            while (await process.StandardError.ReadLineAsync() is { } line)
            {
                tail.AppendLine(line);
                if (tail.Length > 6000) tail.Remove(0, tail.Length - 4000);
                onError?.Invoke(line);
            }
            return tail.ToString();
        }
        async Task FeedAsync()
        {
            if(feed==null)return;
            try {await feed(process.StandardInput.BaseStream,token).ConfigureAwait(false);}
            finally
            {
                try {process.StandardInput.Close();}catch(IOException){}
            }
        }
        var error = CollectErrorAsync();
        var input=FeedAsync();
        while (await process.StandardOutput.ReadLineAsync() is { } line) read(line);
        await process.WaitForExitAsync();
        var detail = (await error).Trim();
        try {await input.ConfigureAwait(false);}
        catch(IOException) when(process.ExitCode!=0 && detail.Length!=0) {}
        catch(Exception) when(token.IsCancellationRequested){token.ThrowIfCancellationRequested();throw;}
        token.ThrowIfCancellationRequested();
        if (process.ExitCode != 0)
            throw new InvalidOperationException(detail.Length == 0 ? $"媒体处理失败 ({process.ExitCode})" :
                detail[..Math.Min(800, detail.Length)]);
    }

    public async Task ExportAsync(Clip clip, EditRange range, ZoomPlan plan, string destination,
        IProgress<double>? progress, CancellationToken token, bool replace = false)
    {
        if (!range.IsValid(clip)) throw new ArgumentOutOfRangeException(nameof(range));
        destination = Path.GetFullPath(destination);
        if (string.Equals(clip.Path, destination, StringComparison.OrdinalIgnoreCase))
            throw new IOException("请另选文件名，以保留原始视频。");
        if (File.Exists(Clip.Sidecar(destination)))
            throw new IOException("该名称已有对应的点击记录，请另选文件名。");
        if (Path.GetExtension(destination).ToLowerInvariant() != ".mp4")
            throw new IOException("请使用 .mp4 扩展名。");
        string id = Guid.NewGuid().ToString("N");
        string partial = Path.Combine(Path.GetDirectoryName(destination)!, $".dogsc-{id}.mp4");
        string commands = Path.Combine(Path.GetTempPath(), $"dogsc-{id}.txt");
        try
        {
            // A relative, generated command filename avoids quoting user paths in the filter language.
            bool animate = plan.Count > 0 &&
                await Task.Run(() => WriteCommands(commands, clip, range, plan, token), token);
            string filter = $"fps={clip.Fps},setpts=PTS-STARTPTS,crop={clip.Width}:{clip.Height}:0:0";
            if (animate)
                filter += $",sendcmd=f={Path.GetFileName(commands)},crop@view={clip.Width}:{clip.Height}:0:0" +
                          $",scale={clip.Width}:{clip.Height}:flags=bicubic";
            filter += ",setsar=1,format=yuv420p";
            static string Seconds(double time) => time.ToString("F9", CultureInfo.InvariantCulture);
            await RunAsync(FFmpeg, ["-nostdin", "-hide_banner", "-loglevel", "error", "-n",
                "-protocol_whitelist", "file", "-ss", Seconds(range.Start), "-t", Seconds(range.Duration),
                "-i", clip.Path, "-map", "0:v:0", "-map", "0:a:0?", "-map_chapters", "-1", "-map_metadata", "-1",
                "-vf", filter, "-c:v", "libx264", "-preset", "veryfast", "-crf", "18",
                "-c:a", "aac", "-b:a", "192k", "-movflags", "+faststart",
                "-progress", "pipe:1", partial], line => {
                    if (line.StartsWith("out_time_us=") && long.TryParse(line.AsSpan(12), out long us))
                        progress?.Report(Math.Clamp(us / 1e6 / range.Duration, 0, 1));
                }, token);
            token.ThrowIfCancellationRequested();
            var saved = await ProbeAsync(partial);
            token.ThrowIfCancellationRequested();
            if (saved.Width != clip.Width || saved.Height != clip.Height ||
                Math.Abs(saved.Duration - range.Duration) > 2.0 / clip.Fps || (clip.HasAudio && !saved.HasAudio))
                throw new InvalidDataException("导出文件未通过尺寸、时长或音轨检查。");
            File.Move(partial, destination, replace);
        }
        finally
        {
            foreach (string temp in new[] { commands, partial })
                try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // End-exclusive frame schedule, matching Sources/RecorderCore/OutputFrameSchedule.swift.
    // Change only the viewport when it moves. Repeated crop commands during holds are expensive.
    internal static bool WriteCommands(string path, Clip clip, EditRange range, ZoomPlan plan, CancellationToken token)
    {
        int w = clip.Width, h = clip.Height;
        var previous = (w, h, 0, 0);
        int changes = 0;
        using var file = new StreamWriter(path, false, new UTF8Encoding(false));
        for (int frame = 0; frame / (double)clip.Fps < range.Duration; frame++)
        {
            token.ThrowIfCancellationRequested();
            double time = frame / (double)clip.Fps;
            var view = plan.At(time);
            static int Even(double value) => 2 * (int)Math.Round(value / 2);
            int width = Math.Max(2, Even(w / view.Scale)), height = Math.Max(2, Even(h / view.Scale));
            int x = Math.Clamp(Even(w * view.X - width * 0.5), 0, w - width);
            int y = Math.Clamp(Even(h * view.Y - height * 0.5), 0, h - height);
            var current = (width, height, x, y);
            if (current == previous) continue;
            previous = current;
            // sendcmd compares timestamps in microseconds. Target the interval just before this frame.
            double trigger = Math.Max(0, time - 0.25 / clip.Fps);
            file.WriteLine(FormattableString.Invariant($"{trigger:F6} crop@view w {width},crop@view h {height},crop@view x {x},crop@view y {y};"));
            changes++;
        }
        return changes != 0;
    }
}
