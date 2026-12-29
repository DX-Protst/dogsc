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
    private readonly object gate = new();
    private Task exited = Task.CompletedTask;
    private Task polling = Task.CompletedTask;
    private Task<IReadOnlyList<ClickPoint>>? stopping;
    private TimeSpan initialDuration;

    public TimeSpan Elapsed => initialDuration + clock.Elapsed;
    public bool HasExited => exited.IsCompleted;

    public static Task<ScreenRecording> StartAsync(
        string ffmpeg, string output, int x, int y, int width, int height, int fps, bool trackClicks = true)
    {
        if (width < 2 || height < 2 || width % 2 != 0 || height % 2 != 0)
            throw new ArgumentException("录制区域的宽、高必须是正偶数。");
        return StartCoreAsync(ffmpeg, output, fps, 0, x, y, width, height, trackClicks);
    }

    // A synthetic window can exercise the same encoder without reading the desktop or mouse.
    public static Task<ScreenRecording> StartWindowAsync(string ffmpeg, string output, nint hwnd, int fps)
    {
        if (hwnd == 0) throw new ArgumentException("窗口句柄无效。", nameof(hwnd));
        return StartCoreAsync(ffmpeg, output, fps, hwnd, 0, 0, 0, 0, false);
    }

    private ScreenRecording(ProcessStartInfo startInfo)
    {
        job = CreateRecorderJob();
        encoder = new Process { StartInfo = startInfo };
        encoder.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not { Length: > 0 } line) return;
            errors.AppendLine(line);
            if (errors.Length > 3000) errors.Remove(0, errors.Length - 3000);
        };
        encoder.OutputDataReceived += (_, e) =>
        {
            if (e.Data == null) firstFrame.TrySetResult(TimeSpan.Zero);
            else if (e.Data.StartsWith("out_time_us=", StringComparison.Ordinal) &&
                     long.TryParse(e.Data.AsSpan(12), out long us) && us > 0)
                firstFrame.TrySetResult(TimeSpan.FromMicroseconds(us));
        };
    }

    private static async Task<ScreenRecording> StartCoreAsync(
        string ffmpeg, string output, int fps, nint hwnd, int x, int y, int width, int height, bool trackClicks)
    {
        if (fps is not (30 or 60)) throw new ArgumentOutOfRangeException(nameof(fps));
        output = Path.GetFullPath(output);
        if (File.Exists(output)) throw new IOException($"录制文件已存在：{output}");
        var info = new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true,
            RedirectStandardError = true, StandardInputEncoding = new UTF8Encoding(false)
        };
        void Add(params string[] args) { foreach (var arg in args) info.ArgumentList.Add(arg); }
        string rate = fps.ToString(CultureInfo.InvariantCulture);
        Add("-hide_banner", "-nostats", "-loglevel", "error", "-n", "-stats_period", "0.1",
            "-progress", "pipe:1", "-f", "gdigrab", "-framerate", rate, "-probesize", "32");
        if (hwnd == 0)
            Add("-offset_x", x.ToString(CultureInfo.InvariantCulture), "-offset_y",
                y.ToString(CultureInfo.InvariantCulture), "-video_size", $"{width}x{height}",
                "-draw_mouse", "1", "-i", "desktop");
        else
            Add("-draw_mouse", "0", "-i", $"hwnd={hwnd}", "-vf", "crop=trunc(iw/2)*2:trunc(ih/2)*2");
        Add("-an", "-c:v", "libx264", "-preset", "ultrafast", "-tune", "zerolatency",
            "-crf", "18", "-pix_fmt", "yuv420p", "-fps_mode", "cfr", "-r", rate, "-f", "mp4", output);

        var recording = new ScreenRecording(info);
        var process = recording.encoder;
        bool started = false;
        try
        {
            started = process.Start();
            if (!started) throw new IOException("无法启动 FFmpeg。");
            if (!AssignProcessToJobObject(recording.job, process.SafeHandle))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            process.BeginErrorReadLine();
            process.BeginOutputReadLine();
            recording.exited = process.WaitForExitAsync();
            // Like ScreenRecorder.firstFrameStartedAtHostTime, exclude process startup from click times.
            recording.initialDuration = await recording.firstFrame.Task.WaitAsync(TimeSpan.FromSeconds(12))
                .ConfigureAwait(false);
            if (recording.initialDuration == TimeSpan.Zero || recording.HasExited)
            {
                await recording.exited.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
                throw new IOException($"录制未启动。{recording.errors}");
            }
            recording.clock.Start();
            if (trackClicks) recording.polling = recording.PollAsync(x, y, width, height);
            return recording;
        }
        catch
        {
            try { if (started && !process.HasExited) process.Kill(); }
            catch (InvalidOperationException) { }
            finally { recording.Release(); }
            throw;
        }
    }

    private static int Buttons() =>
        (GetAsyncKeyState(1) < 0 ? 1 : 0) | (GetAsyncKeyState(2) < 0 ? 2 : 0) |
        (GetAsyncKeyState(4) < 0 ? 4 : 0);

    private async Task PollAsync(int x, int y, int width, int height)
    {
        int previous = Buttons();
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(8));
        try
        {
            // Keep even long, automated recordings within the sidecar reader's 16 MiB budget.
            while (clicks.Count < 100_000 && await timer.WaitForNextTickAsync(stop.Token).ConfigureAwait(false) && !HasExited)
            {
                int current = Buttons();
                bool pressed = (current & ~previous) != 0;
                previous = current;
                if (!pressed || !GetCursorPos(out var point)) continue;
                // Windows physical coordinates already use PointerCoordinateMapper's top-left origin.
                double u = (point.X - x) / (double)width, v = (point.Y - y) / (double)height;
                if (u is >= 0 and < 1 && v is >= 0 and < 1)
                    clicks.Add(new ClickPoint(Elapsed.TotalSeconds, u, v));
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
            bool unexpected = encoder.HasExited;
            if (!unexpected)
            {
                try
                {
                    encoder.StandardInput.Write('q');
                    encoder.StandardInput.Flush();
                }
                catch (IOException) { unexpected = true; }
            }
            await exited.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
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
    private static SafeFileHandle CreateRecorderJob()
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

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int button);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    private static extern SafeFileHandle CreateJobObjectW(nint attributes, string? name);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int type, ref JobLimits limits, int size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);
}
