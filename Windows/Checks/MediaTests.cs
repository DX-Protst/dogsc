using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace DogSC.Windows;

internal static class MediaTests
{
    public static async Task RunAsync(string folder)
    {
        var tools = MediaTools.Find();
        var dir = Directory.CreateDirectory(Path.Combine(folder, "录屏 & 剪辑")).FullName;
        string source = Path.Combine(dir, "原始 30 fps.mp4");
        string output = Path.Combine(dir, "运镜 [2x].mp4");

        // A white target is present only during the kept three seconds. Silent AAC tests audio mapping.
        await FFmpeg(tools, "-f", "lavfi", "-i", "color=black:s=320x180:r=30:d=5," +
            "drawbox=x=230:y=52:w=20:h=16:color=white:t=fill:enable='between(t,1,4)'",
            "-f", "lavfi", "-i", "anullsrc=r=48000:cl=mono:d=5", "-c:v", "libx264", "-c:a", "aac", source);
        var input = await tools.ProbeAsync(source);
        Check(input is { Width: 320, Height: 180, Fps: 30, HasAudio: true } &&
              Math.Abs(input.Duration - 5) < 0.04, "source metadata");
        Check(input.ReadClicks().Count == 0, "missing sidecar");
        Check(new EditRange(5 - 1.0 / 30, 5).IsValid(input), "exactly one frame at clip end");
        var tail = new EditRange(5 - 1.0 / 30, 5);
        string tailFile = Path.Combine(dir, "末帧.mp4");
        await tools.ExportAsync(input, tail, tail.Plan([], 1), tailFile, null, CancellationToken.None);
        Check(Math.Abs((await tools.ProbeAsync(tailFile)).Duration - 1.0 / 30) < 0.001, "one frame export");
        ClickPoint[] valid = [new(.5, .1, .9), new(2, .75, 1.0 / 3), new(4, .1, .9)];
        await Clip.SaveClicksAsync(source, [.. valid, new(-1, 0, 0), new(6, 1, 1), new(2, 2, 0)]);
        await Reject<IOException>(() => Clip.SaveClicksAsync(source, []));
        Check(input.ReadClicks().SequenceEqual(valid), "sidecar filtering and overwrite protection");
        var cut = new EditRange(1, 4);
        var plan = cut.Plan(input.ReadClicks(), 2);
        Check(plan.Count == 1, "cut should discard clicks outside [1,4)");
        await tools.ExportAsync(input, cut, plan, output, null, CancellationToken.None);
        var saved = await tools.ProbeAsync(output);
        Check(saved is { Width: 320, Height: 180, Fps: 30, HasAudio: true } &&
              Math.Abs(saved.Duration - 3) < 0.034, "trimmed video with audio");

        // Decode actual output frames before the click, during the hold, and after release.
        var frames = await FFmpeg(tools, "-i", output, "-an", "-vf",
            "select='eq(n,3)+eq(n,52)+eq(n,85)',format=gray", "-fps_mode", "passthrough",
            "-f", "rawvideo", "pipe:1");
        Check(frames.Length == 3 * 320 * 180, "three decoded frames");
        CheckBox(frames, 0, 230, 52, 20, 16);
        CheckBox(frames, 1, 140, 74, 40, 32);
        CheckBox(frames, 2, 230, 52, 20, 16);

        string silent = Path.Combine(dir, "无声 60 fps.mp4");
        string plain = Path.Combine(dir, "普通剪辑.mp4");
        await FFmpeg(tools, "-f", "lavfi", "-i", "color=blue:s=320x180:r=60:d=1", "-c:v", "libx264", silent);
        var video = await tools.ProbeAsync(silent);
        var half = new EditRange(.25, .75);
        var off = half.Plan([], 1);
        Task Export(string path, CancellationToken token = default) =>
            tools.ExportAsync(video, half, off, path, null, token);
        await Export(plain);
        var plainClip = await tools.ProbeAsync(plain);
        Check(plainClip is { HasAudio: false, Fps: 60 } && Math.Abs(plainClip.Duration - .5) < .017,
            "60 fps export without audio or zoom");

        await Reject<FileNotFoundException>(() => tools.ProbeAsync(Path.Combine(dir, "missing.mp4")));
        await Reject<ArgumentOutOfRangeException>(() =>
            tools.ExportAsync(video, new EditRange(.75, .25), off, plain, null, CancellationToken.None));
        await Reject<IOException>(() => Export(silent));
        await Reject<IOException>(() => tools.ExportAsync(video, half, off, source, null, CancellationToken.None, replace: true));
        Check((await tools.ProbeAsync(source)).HasAudio, "existing capture with clicks preserved");
        await Reject<IOException>(() => Export(Path.Combine(dir, "wrong.mov")));
        await Reject<IOException>(() => Export(output));
        Check((await tools.ProbeAsync(output)).HasAudio, "existing destination preserved");
        string cancelled = Path.Combine(dir, "取消.mp4");
        await Reject<OperationCanceledException>(() => Export(cancelled, new CancellationToken(true)));
        Check(!File.Exists(cancelled) && !Directory.EnumerateFiles(dir, ".dogsc-*").Any(), "temporary file cleanup");
    }

    private static void CheckBox(byte[] data, int frame, int x, int y, int width, int height)
    {
        int left = 320, right = -1, top = 180, bottom = -1;
        for (int i = 0; i < 320 * 180; i++)
        {
            if (data[frame * 320 * 180 + i] < 128) continue;
            left = Math.Min(left, i % 320);
            right = Math.Max(right, i % 320);
            top = Math.Min(top, i / 320);
            bottom = Math.Max(bottom, i / 320);
        }
        Check(Math.Abs(left - x) <= 2 && Math.Abs(top - y) <= 3 &&
              Math.Abs(right - left + 1 - width) <= 2 && Math.Abs(bottom - top + 1 - height) <= 2,
              $"target in sample {frame}, actual bounds ({left},{top}) to ({right},{bottom})");
    }

    private static async Task<byte[]> FFmpeg(MediaTools tools, params string[] args)
    {
        var info = new ProcessStartInfo(tools.FFmpeg)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var arg in new[] { "-nostdin", "-v", "error", "-n" }.Concat(args))
            info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new IOException("Cannot start FFmpeg");
        using var bytes = new MemoryStream();
        var error = process.StandardError.ReadToEndAsync();
        var copy = process.StandardOutput.BaseStream.CopyToAsync(bytes);
        try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30)); }
        catch (TimeoutException) { process.Kill(); throw; }
        await copy;
        Check(process.ExitCode == 0, await error);
        return bytes.ToArray();
    }

    private static async Task Reject<T>(Func<Task> action) where T : Exception
    {
        try { await action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}");
    }

    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException($"Media test failed: {message}");
    }
}
