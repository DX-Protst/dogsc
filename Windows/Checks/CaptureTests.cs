using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Drawing;
using Forms = System.Windows.Forms;

namespace DogSC.Windows;

internal static class Fixtures
{
    public static void Check(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }

    public static async Task<byte[]> FF(params string[] args)
    {
        var start = new ProcessStartInfo(MediaTools.Find().FFmpeg)
        {
            RedirectStandardError = true, RedirectStandardOutput = true,
            CreateNoWindow = true, UseShellExecute = false
        };
        foreach (string arg in new[] { "-hide_banner", "-v", "error", "-nostdin", "-n" }.Concat(args))
            start.ArgumentList.Add(arg);
        using var proc = Process.Start(start)!;
        var stderr = proc.StandardError.ReadToEndAsync();
        using var results = new MemoryStream();
        var pump = proc.StandardOutput.BaseStream.CopyToAsync(results);
        try { await proc.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(45)); }
        catch { proc.Kill(true); throw; }
        await pump;
        Check(proc.ExitCode == 0, await stderr);
        return results.ToArray();
    }

    public static async Task<float[]> DecodeAudio(string path)
    {
        byte[] bytes = await FF("-i", path, "-vn", "-ac", "1", "-ar", "48000", "-f", "f32le", "pipe:1");
        return MemoryMarshal.Cast<byte,float>(bytes).ToArray();
    }

    public static float Level(float[] data, double time, double interval = .05)
    {
        int start = (int)(time * 48000);
        return data.AsSpan(start, (int)(interval * 48000)).ToArray().Select(Math.Abs).Average();
    }
}

internal static class CaptureTests
{
    // Diagnostic tone packets only. Never start an audio/camera endpoint in automated tests.
    private static void Impulses(string path, bool mono, params double[] starts)
    {
        const int rate = 48000, frames = 9600;
        float[] samples = new float[2 * frames];
        for (int i = 0; i < frames; i++)
            samples[2*i] = samples[2*i+1] = (float)(Math.Sin(i * 2 * Math.PI * 1000 / rate) * .36);
        using var timeline = new PcmTimeline(path, rate, 2, 32, true, mono);
        foreach (double start in starts)
        {
            float level = timeline.Push(MemoryMarshal.AsBytes(samples.AsSpan()), start, false);
            Fixtures.Check(level > .34 && level < .38, "Meter mismatch");
        }
        timeline.Advance(3);
        Fixtures.Check(timeline.Frames == rate * 3, "Silence padding length");
    }

    public static async Task<RecordedTake> CheckMux(string folder)
    {
        var media = MediaTools.Find();
        var files = new TakeFiles(folder, 1);
        await Fixtures.FF("-f","lavfi","-i","color=blue:size=640x360:rate=30:d=3","-c:v","libx264","-bf","0",
            "-movflags","+frag_keyframe+empty_moov+default_base_moof","-frag_duration","1000000",files.RawVideo);
        await Fixtures.FF("-f","lavfi","-i","color=red:size=320x180:rate=30:d=3.5","-c:v","libx264",files.RawCamera);
        Impulses(files.RawSystem, false, .5, 1.4);
        Impulses(files.RawMic, true, .6, 2.2);
        var clocks = new TakeClocks(-.2, .2, -.15, true);
        await files.JournalAsync(clocks);
        var take = await files.FinalizeAsync(media, clocks, [new(.5, .2, .6)], [new(.6, "标注")], default);
        Fixtures.Check(take.Warning == null, take.Warning ?? "unexpected recording warning");
        Fixtures.Check(take.Media.Video.HasAudio && take.Media.Camera != null && File.Exists(take.Media.Camera) &&
            take.Media.Video.ReadClicks().Count == 1 && !File.Exists(files.ResumeFile), "take files");
        float[] output = await Fixtures.DecodeAudio(take.Media.Video.Path);
        Fixtures.Check(Math.Abs(output.Length / 48000d - 3) < .04, "mixed track duration");
        foreach (double time in new[] { .34, .84, 1.24, 2.44 })
            Fixtures.Check(Fixtures.Level(output, time) > .10, "missing aligned burst " + time);
        foreach (double time in new[] { 0, .56, 1.08, 1.68, 2.85 })
            Fixtures.Check(Fixtures.Level(output, time) < .002, "gap collapsed at " + time);
        float[] sys = await Fixtures.DecodeAudio(take.Media.SystemAudio!);
        Fixtures.Check(Fixtures.Level(sys,.84) < .002 && Fixtures.Level(sys,.34) > .1, "microphone leaked into system");
        var recovery = new TakeFiles(folder, 2);
        File.Copy(files.Original, recovery.RawVideo);
        await recovery.JournalAsync(new(null, null, null, false));
        var restored = await TakeFiles.RecoverAsync(recovery.ResumeFile, media, default);
        Fixtures.Check(File.Exists(recovery.RawVideo) && restored.Media.Video.Duration >= 2.9, "recovery failed");
        Console.WriteLine("PASS clock alignment, loopback gaps, levels, independent AAC, camera and recovery");
        return take;
    }

    public static async Task CheckHardware(string folder)
    {
        var tools = MediaTools.Find();
        int outputs = AudioDevices.List(true).Count - 1, inputs = AudioDevices.List(false).Count - 1;
        var cameraCount = (await CaptureTarget.CamerasAsync(tools, default)).Count;
        Console.WriteLine($"Device enumeration only: output {outputs}, input {inputs}, video {cameraCount}");
        using var window = new Forms.Form { Text = "DogSC Studio · test pattern", ClientSize = new Size(960,540),
            ShowInTaskbar = false, FormBorderStyle = Forms.FormBorderStyle.FixedToolWindow, BackColor = Color.Navy };
        window.Show();
        var config = new CaptureRequest(new(new Rectangle(Point.Empty,window.ClientSize),window.Handle,Cursor:false),
            60, false, EncoderKind.Automatic);
        foreach(var format in new[]{FormatKind.H264,FormatKind.Hevc,FormatKind.ProRes})
        {
        window.BackColor=Color.Navy;
        window.Refresh();
        await Task.Delay(100);
        config=config with {Codec=format,Fps=format==FormatKind.ProRes?30:60};
        var encoder = await CaptureRun.ProbeAsync(config,tools,default);
        var files = new TakeFiles(folder,3+(int)format);
        await using var capture = await CaptureRun.StartAsync(config,files,tools,encoder,default);
        for (int i=0; i<12; i++)
        {
            window.BackColor = i < 4 ? Color.Navy : Color.OrangeRed;
            window.Refresh();
            if (i == 4) capture.Mark();
            await Task.Delay(110);
        }
        var saved = await capture.StopAsync();
        Fixtures.Check(saved.Warning == null && saved.Media.Video.Fps == config.Fps && saved.Markers.Length == 1 &&
            saved.Media.Video.Duration >= 1.1 && !saved.Media.Video.HasAudio && !File.Exists(Clip.Sidecar(files.Original)),
            saved.Warning ?? "invalid hardware capture");
        var pixels = await Fixtures.FF("-i",saved.Media.Video.Path,"-vf","scale=1:1","-pix_fmt","rgb24","-f","rawvideo","pipe:1");
        int change = Enumerable.Range(0,pixels.Length/3).First(i => pixels[i*3]>150);
        double offset = change/(double)config.Fps-saved.Markers[0].Time;
        Console.WriteLine($"Measured marker offset {offset*1000:F0} ms");
        Fixtures.Check(Math.Abs(offset) < .13, "click clock not aligned to first captured packet");
        Console.WriteLine($"PASS {format} {encoder.Name} {config.Fps} fps, {saved.Media.Video.Duration:F2}s, marker and stop");
        }
        window.Close();
    }
}
