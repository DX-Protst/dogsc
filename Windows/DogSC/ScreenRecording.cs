using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace DogSC.Windows;

/// One FFmpeg recording. Only sample mouse buttons while the recorder is running.
public sealed class ScreenRecording : IAsyncDisposable
{
    private readonly Process encoder;
    private readonly SafeFileHandle job;
    private readonly Stopwatch clock = new();
    private readonly CancellationTokenSource stop = new();
    private readonly StringBuilder errors = new();
    private readonly TaskCompletionSource<TimeSpan> firstFrame =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<ClickPoint> clicks = new();
    private readonly List<PointerFrame> trace = [];
    private EditingHints? hints;
    private Task hintMonitor=Task.CompletedTask;
    internal HintState HintState=>hints?.State??HintState.Off;
    internal InputTrack? Track{get;private set;}
    private readonly object gate = new();
    private Task exited = Task.CompletedTask;
    private Task polling = Task.CompletedTask;
    private Task? windowPump;
    private Task? previewPump;
    private Task<IReadOnlyList<ClickPoint>>? stopping;
    private TimeSpan initialDuration;
    private double packetClock;
    private double inputSeen;

    public TimeSpan Elapsed => initialDuration + clock.Elapsed;
    internal double Origin { get; private set; }
    public bool HasExited => exited.IsCompleted;

    public static Task<ScreenRecording> StartAsync(
        string ffmpeg, string output, int x, int y, int width, int height, int fps, bool trackClicks = true)
    {
        if (width < 2 || height < 2 || width % 2 != 0 || height % 2 != 0)
            throw new ArgumentException("录制区域的宽、高必须是正偶数。");
        return OpenAsync(ffmpeg, output, fps, new(new(x, y, width, height)), trackClicks,
            new(EncoderKind.Software, FormatKind.H264), CancellationToken.None);
    }

    // A synthetic window can exercise the same encoder without reading the desktop or mouse.
    public static Task<ScreenRecording> StartWindowAsync(string ffmpeg, string output, nint hwnd, int fps)
    {
        if (hwnd == 0) throw new ArgumentException("窗口句柄无效。", nameof(hwnd));
        return OpenAsync(ffmpeg, output, fps, new(default, hwnd, Cursor: false), false,
            new(EncoderKind.Software, FormatKind.H264), CancellationToken.None);
    }

    private ScreenRecording(ProcessStartInfo startInfo,bool preview)
    {
        job = CreateRecorderJob();
        encoder = new Process { StartInfo = startInfo };
        encoder.ErrorDataReceived += (_, e) =>
        {
            if(preview&&ReadProgress(e.Data))return;
            if (e.Data is not { Length: > 0 } line) return;
            if (line.Contains("Input #0,", StringComparison.Ordinal)) inputSeen = MediaClock.Now;
            int start = line.IndexOf("start: ", StringComparison.Ordinal);
            if (start >= 0 && line.IndexOf(',', start + 7) is int end && end > start + 7 &&
                double.TryParse(line.AsSpan(start + 7, end - start - 7), NumberStyles.Float, CultureInfo.InvariantCulture, out var unix))
            {
                double age = (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds - unix;
                if (age is >= -.05 and < 12) Volatile.Write(ref packetClock, MediaClock.Now - age);
            }
            if (line.Contains("[info]", StringComparison.Ordinal)) return;
            errors.AppendLine(line);
            if (errors.Length > 3000) errors.Remove(0, errors.Length - 3000);
        };
        if(!preview)encoder.OutputDataReceived += (_, e) =>ReadProgress(e.Data);
        bool ReadProgress(string? line)
        {
            if (line == null) firstFrame.TrySetResult(TimeSpan.Zero);
            else if (line.StartsWith("out_time_us=", StringComparison.Ordinal) &&
                     long.TryParse(line.AsSpan(12), out long us) && us > 0)
                firstFrame.TrySetResult(TimeSpan.FromMicroseconds(us));
            return line!=null&&!line.StartsWith('[')&&line.IndexOf('=')>0;
        }
    }

    internal static async Task<ScreenRecording> OpenAsync(string ffmpeg, string output, int fps,
        CaptureTarget target, bool trackClicks, VideoEncoding profile, CancellationToken ct, CameraTap? preview=null,double previewBeauty=0)
    {
        ct.ThrowIfCancellationRequested();
        if (fps is not (30 or 60)) throw new ArgumentOutOfRangeException(nameof(fps));
        var bounds = target.CurrentBounds();
        if (!target.IsCamera && (bounds.Width < 2 || bounds.Height < 2))
            throw new InvalidOperationException("录制目标不可见，请还原目标窗口后重试。");
        output = Path.GetFullPath(output);
        if (File.Exists(output)) throw new IOException($"录制文件已存在：{output}");
        var info = new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true,
            RedirectStandardError = true, StandardInputEncoding = new UTF8Encoding(false)
        };
        void Add(params string[] args) { foreach (var arg in args) info.ArgumentList.Add(arg); }
        WindowFrames? frames = null;
        string rate = fps.ToString(CultureInfo.InvariantCulture);
        Add("-hide_banner", "-nostats", "-loglevel", "level+info", "-n", "-stats_period", "0.05",
            "-progress", preview==null?"pipe:1":"pipe:2", "-use_wallclock_as_timestamps", "1");
        var filters=new List<string>();
        if (target.IsCamera)
        {
            Add("-f", "dshow", "-rtbufsize", "128M", "-probesize", "32768", "-analyzeduration", "100000");
            if(target.CameraHeight>0)Add("-video_size",$"{target.CameraHeight*16/9}x{target.CameraHeight}");
            Add("-i",$"video={target.Camera}");
            filters.Add("crop=trunc(iw/2)*2:trunc(ih/2)*2,setsar=1");
            if(target.MirrorCamera)filters.Add("hflip");
            if(target.Beauty>0)filters.Add(CaptureTarget.BeautyFilter(target.Beauty));
            if(target.MaxHeight>0)filters.Add($"scale=w='min(iw,{target.MaxHeight*16/9})':h='min(ih,{target.MaxHeight})':force_original_aspect_ratio=decrease:force_divisible_by=2");
        }
        else if (target.IsWindow||target.MaskDesktop)
        {
            frames = await Task.Run(()=>new WindowFrames(target),ct).ConfigureAwait(false);
            Add("-f","rawvideo","-pixel_format","bgra","-video_size",frames.Size,"-framerate",rate,
                "-probesize","32","-analyzeduration","0","-i","pipe:0");
            filters.Add(frames.Filter);
        }
        else
        {
            Add("-f", "gdigrab", "-framerate", rate, "-probesize", "32", "-draw_mouse", target.Cursor ? "1" : "0");
            Add("-offset_x", bounds.X.ToString(CultureInfo.InvariantCulture), "-offset_y",
                    bounds.Y.ToString(CultureInfo.InvariantCulture), "-video_size", $"{bounds.Width}x{bounds.Height}",
                    "-i", "desktop");
        }
        if (!target.IsCamera && target.MaxHeight>0)
        {
            var size=target.OutputSize();
            if (size!=bounds.Size)filters.Add($"scale={size.Width}:{size.Height}:flags=bicubic,setsar=1");
        }
        if (filters.Count!=0)Add("-vf",string.Join(",",filters));
        Add("-an");
        Add(profile.Arguments(true,target.Quality));
        if(profile.Format==FormatKind.Hevc)Add("-tag:v","hvc1");
        // Each completed GOP is independently recoverable before a graceful stop remuxes the file.
        Add("-g", (fps * 2).ToString(CultureInfo.InvariantCulture), "-fps_mode", "cfr", "-r", rate,
            "-movflags", "+frag_keyframe+empty_moov+default_base_moof", "-frag_duration", "2000000",
            "-flush_packets", "1", "-f", profile.Format==FormatKind.ProRes?"mov":"mp4", output);

        if(preview!=null)Add(CameraTap.Output(previewBeauty,crop:frames?.Filter));
        var recording = new ScreenRecording(info,preview!=null);
        var process = recording.encoder;
        bool started = false;
        try
        {
            started = process.Start();
            if (!started) throw new IOException("无法启动 FFmpeg。");
            if (!AssignProcessToJobObject(recording.job, process.SafeHandle))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            process.BeginErrorReadLine();
            if(preview==null)process.BeginOutputReadLine();
            else recording.previewPump=recording.DrainPreviewAsync(preview,process.StandardOutput.BaseStream);
            recording.exited = process.WaitForExitAsync();
            if (frames != null)
            {
                var pipe = process.StandardInput.BaseStream;
                recording.windowPump = Task.Run(()=>frames.SendAsync(pipe,fps,recording.stop.Token));
            }
            // Like ScreenRecorder.firstFrameStartedAtHostTime, exclude process startup from click times.
            recording.initialDuration = await recording.firstFrame.Task.WaitAsync(TimeSpan.FromSeconds(12), ct)
                .ConfigureAwait(false);
            if (recording.initialDuration == TimeSpan.Zero || recording.HasExited)
            {
                await recording.exited.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
                if(recording.windowPump!=null)await recording.windowPump.ConfigureAwait(false);
                throw new IOException($"录制未启动。{recording.errors}");
            }
            // The first encoded frame can lag the first acquired packet by hundreds of ms (GPU setup).
            // Map the input timestamp to the same QPC domain used by both WASAPI devices.
            double first = Volatile.Read(ref recording.packetClock);
            if (first == 0) first = Volatile.Read(ref recording.inputSeen);
            recording.Origin = first > 0 ? first : MediaClock.Now - recording.initialDuration.TotalSeconds;
            recording.initialDuration = TimeSpan.FromSeconds(Math.Max(0, MediaClock.Now - recording.Origin));
            recording.clock.Start();
            if (trackClicks && !target.IsCamera) recording.polling = recording.PollAsync(target);
            if(target.Keyboard&&!target.IsCamera)
            {
                recording.hints=new EditingHints(target,()=>recording.Elapsed.TotalSeconds);
                recording.hintMonitor=recording.hints.ObserveAsync(recording.stop.Token);
            }
            return recording;
        }
        catch
        {
            recording.stop.Cancel();
            try { if (started && !process.HasExited) process.Kill(); }
            catch (InvalidOperationException) { }
            finally
            {
                if (recording.windowPump==null)frames?.Dispose();
                else try { await recording.windowPump.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); } catch { }
                recording.Release();
            }
            throw;
        }
    }

    private async Task DrainPreviewAsync(CameraTap tap,Stream stream)
    {
        try{await tap.DrainAsync(stream).ConfigureAwait(false);}
        catch(Exception error) when(error is IOException or InvalidDataException)
        {
            // A broken preview must not block the camera recording on a full stdout pipe.
            try{await stream.CopyToAsync(Stream.Null).ConfigureAwait(false);}
            catch(Exception ex) when(ex is IOException or ObjectDisposedException){}
        }
        catch(ObjectDisposedException){}
    }

    private static int Buttons() =>
        (GetAsyncKeyState(1) < 0 ? 1 : 0) | (GetAsyncKeyState(2) < 0 ? 2 : 0) |
        (GetAsyncKeyState(4) < 0 ? 4 : 0);

    private async Task PollAsync(CaptureTarget target)
    {
        int previous = Buttons();
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(8));
        try
        {
            // Keep even long, automated recordings within the sidecar reader's 16 MiB budget.
            while (await timer.WaitForNextTickAsync(stop.Token).ConfigureAwait(false) && !HasExited)
            {
                int current = Buttons();
                bool pressed = (current & ~previous) != 0;
                previous = current;
                double time=Elapsed.TotalSeconds;
                if (!GetCursorPos(out var point))continue;
                var bounds=target.CurrentBounds();
                bool inside=bounds.Contains(point.X,point.Y);
                bool belongs=inside && target.ContainsClick(point.X,point.Y);
                if (!inside || !belongs && target.IsWindow)
                {
                    if(trace.Count>0&&trace[^1].Role!=PointerRole.Hidden&&trace.Count<InputTrack.MaxPointer)
                        trace.Add(trace[^1] with {Time=time,Role=PointerRole.Hidden,Down=false,Click=false});
                    continue;
                }
                double u=(point.X-bounds.X)/(double)bounds.Width,v=(point.Y-bounds.Y)/(double)bounds.Height;
                bool clicked=pressed&&belongs;
                if(clicked&&clicks.Count<100_000)clicks.Add(new ClickPoint(time,u,v));
                if(trace.Count>=InputTrack.MaxPointer)continue;
                var sample=new PointerFrame(time,u,v,CursorRole(),current!=0,clicked);
                var last=trace.Count>0?trace[^1]:default;
                if(!clicked && trace.Count>0 && last.X==u&&last.Y==v&&last.Role==sample.Role&&last.Down==sample.Down)continue;
                // End a stationary hold immediately before movement so sparse samples never drift.
                if(trace.Count>0&&time-last.Time>.075 && !last.Down && trace.Count<InputTrack.MaxPointer-1)
                    trace.Add(last with{Time=time-.012,Click=false});
                trace.Add(sample);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
    }

    public Task<IReadOnlyList<ClickPoint>> StopAsync()
    {
        lock (gate) return stopping ??= StopCoreAsync();
    }

    private async Task<IReadOnlyList<ClickPoint>> StopCoreAsync()
    {
        try
        {
            stop.Cancel();
            clock.Stop();
            await polling.ConfigureAwait(false);
            var beats=hints?.Finish()??[];
            if(trace.Count>0||beats.Length>0)Track=new(trace.ToArray(),beats);
            if(!hintMonitor.IsCompleted)await Task.WhenAny(hintMonitor,Task.Delay(100)).ConfigureAwait(false);
            bool unexpected = encoder.HasExited;
            if (windowPump!=null)
            {
                await windowPump.WaitAsync(TimeSpan.FromSeconds(12)).ConfigureAwait(false);
                unexpected=false;
            }
            else if (!unexpected)
            {
                try
                {
                    encoder.StandardInput.Write('q');
                    encoder.StandardInput.Flush();
                }
                catch (IOException) { unexpected = true; }
            }
            await exited.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
            if(previewPump!=null)await previewPump.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            if (unexpected || encoder.ExitCode != 0)
                throw new IOException($"录制意外结束（FFmpeg {encoder.ExitCode}）。{errors}");
            return clicks.AsReadOnly();
        }
        catch (TimeoutException)
        {
            throw new TimeoutException("停止录制超时，原始视频可能不完整。");
        }
        finally { Release(); }
    }

    private void Release()
    {
        job.Dispose();
        encoder.Dispose();
        stop.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        // StopAsync owns cleanup, including when the caller has already observed a failure.
        if (stopping?.IsCompleted != true) await StopAsync().ConfigureAwait(false);
    }

    // If the application crashes, Windows must stop the child from capturing the screen.
    internal static SafeFileHandle CreateRecorderJob()
    {
        var handle = CreateJobObjectW(0, null);
        if (handle.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
        var limits = new JobLimits { LimitFlags = 0x2000 }; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
        if (SetInformationJobObject(handle, 9, ref limits, Marshal.SizeOf<JobLimits>())) return handle;
        int error = Marshal.GetLastWin32Error();
        handle.Dispose();
        throw new Win32Exception(error);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobLimits // JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public long ProcessTime, JobTime;
        public uint LimitFlags;
        public nuint MinWorkingSet, MaxWorkingSet;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
        public ulong Reads, Writes, Other, ReadBytes, WriteBytes, OtherBytes;
        public nuint ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X, Y; }

    private static readonly (nint Handle,PointerRole Role)[] Cursors=
    [
        (LoadCursorW(0,32649),PointerRole.Hand),(LoadCursorW(0,32513),PointerRole.IBeam),
        (LoadCursorW(0,32515),PointerRole.Cross),(LoadCursorW(0,32648),PointerRole.No),(LoadCursorW(0,32646),PointerRole.Move)
    ];
    private static PointerRole CursorRole()
    {
        var info=new CursorInfo{Size=Marshal.SizeOf<CursorInfo>()};
        if(!GetCursorInfo(ref info))return PointerRole.Arrow;
        if((info.Flags&1)==0)return PointerRole.Hidden;
        foreach(var (handle,role) in Cursors)if(info.Cursor==handle)return role;
        return PointerRole.Arrow;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfo { public int Size,Flags;public nint Cursor;public Point Position; }
    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll")] private static extern nint LoadCursorW(nint module,int id);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int button);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    private static extern SafeFileHandle CreateJobObjectW(nint attributes, string? name);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int type, ref JobLimits limits, int size);
    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);
}
