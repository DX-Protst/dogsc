using System.Diagnostics;
using System.Windows;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace DogSC.Windows;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if(args is ["--fake-cli",..])return AssistantTests.FakeCli(args);
        if(args is ["--signal",var hz])return ApplicationAudioTests.Signal(int.Parse(hz));
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources = new ResourceDictionary { Source = new Uri("/DogSC.Windows;component/Styles.xaml", UriKind.Relative) };
        app.Startup += async (_, _) =>
        {
            int exitCode = 1;
            var temp = Directory.CreateTempSubdirectory("dogsc-win-check-");
            Soundtrack.Root=Path.Combine(temp.FullName,"music");
            RenderStorage.Root=Path.Combine(temp.FullName,"cache");
            Conversations.Root=Path.Combine(temp.FullName,"assistant");
            SpeechNative.Root=Path.Combine(AppContext.BaseDirectory,"speech-runtime");
            MotionDocument.DataFolder=Path.Combine(temp.FullName,"motion");
            try
            {
                if(!args.Contains("--ui-only")||args.Contains("--desktop"))DesktopTests.Run();
                if (Array.IndexOf(args,"--soak") is int soak && soak>=0)
                    await SoakTests.RunAsync(temp.FullName,Math.Clamp(int.Parse(args[soak+1]),5,3600));
                else if (!args.Contains("--ui-only"))
                {
                ZoomTests.Run();
                var rect = AreaSelector.Constrain(new Drawing.Rectangle(-1280, 0, 1280, 720),
                    new Point(-540.4, 798.5), new Point(-1400.25, 7.4));
                if (rect != new Drawing.Rectangle(-1280, 8, 738, 712))
                    throw new Exception("Monitor clipping, DPI or negative coordinates");
                Console.WriteLine("PASS zoom planner and capture bounds");
                await MediaTests.RunAsync(temp.FullName);
                Console.WriteLine("PASS FFmpeg export, trim, pixel comparisons and failure cases");
                var sample = await CaptureTests.CheckMux(temp.FullName);
                await MovieTests.RunAsync(temp.FullName,sample,args.Contains("--gpu"));
                int model = Array.IndexOf(args,"--model");
                await SpeechTests.CheckAsync(temp.FullName,sample,model<0?null:args[model+1]);
                if (args.Contains("--window"))
                {
                    await CheckWindow(temp.FullName);
                    await CaptureTests.CheckHardware(temp.FullName);
                }
                }
                if(args.Contains("--ui-only")&&Array.IndexOf(args,"--speech") is int speech&&speech>=0)
                    await SpeechTests.WordsAsync(temp.FullName,args[speech+1],
                        speech+2<args.Length&&!args[speech+2].StartsWith("--")?args[speech+2]:null);
                if(!args.Contains("--ui-only")||args.Contains("--mix"))
                {
                    await MotionAndAudioTests.Mix(temp.FullName);
                    int mix=Array.IndexOf(args,"--mix");
                    var audioUi=mix>=0&&mix+1<args.Length&&!args[mix+1].StartsWith("--")
                        ?Directory.CreateDirectory(args[mix+1]).FullName:null;
                    await AudioLevelTests.Run(temp.FullName,audioUi);
                    await VideoAudioTests.Run(temp.FullName,audioUi);
                }
                if(Array.IndexOf(args,"--html") is int html&&html>=0)
                    await MotionAndAudioTests.Html(temp.FullName,html+1<args.Length?args[html+1]:null);
                if (!args.Contains("--ui-only")||args.Contains("--composition"))
                    await CompositionTests.RunAsync(temp.FullName,Array.IndexOf(args,"--composition") is int cc&&cc>=0&&cc+1<args.Length?args[cc+1]:null);
                if (Array.IndexOf(args,"--shell") is int shell && shell>=0)await UiChecks.ShellAsync(args[shell+1]);
                if (args.Contains("--codecs")) await CaptureTests.CheckHardware(temp.FullName);
                if (args.Contains("--ui-only")&&args.Contains("--export")) await ExportTests.RunAsync(temp.FullName);
                if (args.Contains("--session")) await UiChecks.RecordingAsync(temp.FullName);
                if(Array.IndexOf(args,"--camera-monitor") is int bubble&&bubble>=0)
                    await CameraMonitorTests.Run(temp.FullName,Directory.CreateDirectory(args[bubble+1]).FullName);
                if(Array.IndexOf(args,"--titles") is int titles&&titles>=0)
                    await TitleTests.Run(temp.FullName,Directory.CreateDirectory(args[titles+1]).FullName);
                if(Array.IndexOf(args,"--captions") is int captions&&captions>=0)
                    await CaptionTests.Run(temp.FullName,Directory.CreateDirectory(args[captions+1]).FullName);
                if (Array.IndexOf(args,"--bin") is int bin&&bin>=0)
                    await LibraryTests.RunAsync(temp.FullName,Directory.CreateDirectory(args[bin+1]).FullName);
                if (Array.IndexOf(args,"--style") is int style&&style>=0)
                    await PresetTests.RunAsync(temp.FullName,Directory.CreateDirectory(args[style+1]).FullName);
                if (Array.IndexOf(args,"--opening") is int intro&&intro>=0)
                    await OpeningTests.RunAsync(temp.FullName,Directory.CreateDirectory(args[intro+1]).FullName);
                if (Array.IndexOf(args,"--motion") is int lens&&lens>=0)
                    await CameraTests.RunAsync(temp.FullName,Directory.CreateDirectory(args[lens+1]).FullName);
                if (Array.IndexOf(args,"--optics") is int optics&&optics>=0)
                    await OpticsTests.RunAsync(temp.FullName,Directory.CreateDirectory(args[optics+1]).FullName);
                if (Array.IndexOf(args,"--prerender") is int prerender&&prerender>=0)
                    await PreviewRangeTests.RunAsync(temp.FullName,Directory.CreateDirectory(args[prerender+1]).FullName);
                if (Array.IndexOf(args,"--assistant") is int assistant&&assistant>=0)
                    await AssistantTests.RunAsync(temp.FullName,Directory.CreateDirectory(args[assistant+1]).FullName);
                if (Array.IndexOf(args,"--app-audio") is int appAudio&&appAudio>=0)
                    await ApplicationAudioTests.RunAsync(temp.FullName,Directory.CreateDirectory(args[appAudio+1]).FullName);
                if (Array.IndexOf(args, "--editing") is int editing && editing >= 0&&!args.Contains("--preview"))
                {
                    var editor=await UiChecks.OpenEditor();
                    await BatchTests.RunAsync(editor,temp.FullName,Directory.CreateDirectory(args[editing+1]).FullName);
                    editor.Close();
                }
                if (Array.IndexOf(args, "--preview") is int index && index >= 0)
                    await UiChecks.EditorAsync(args[index + 1], temp.FullName);
                if(Array.IndexOf(args,"--engine") is int engine&&engine>=0)
                {
                    await EngineTests.Dialog(Directory.CreateDirectory(args[engine+2]).FullName);
                    await EngineTests.Install(temp.FullName,args[engine+1]);
                }
                if (Array.IndexOf(args, "--example") is int example && example >= 0)
                    await UiChecks.ExampleAsync(args[example+1],args[example+2]);
                exitCode = 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally
            {
                MotionDocument.Close();
                try { temp.Delete(recursive: true); } catch (IOException) { }
                app.Shutdown(exitCode);
            }
        };
        return app.Run();
    }

    private static async Task CheckWindow(string folder)
    {
        // Only this purpose-built window is acquired. No desktop or input sampling.
        var tools = MediaTools.Find();
        var path = Path.Combine(folder, "窗口录制.mp4");
        using var target = new Forms.Form
        {
            Text = "DogSC capture test",
            ClientSize = new Drawing.Size(480, 270),
            BackColor = Drawing.Color.FromArgb(12, 80, 210),
            ShowInTaskbar = false,
            FormBorderStyle = Forms.FormBorderStyle.FixedToolWindow
        };
        target.Show();
        target.Refresh();
        await Task.Delay(200);
        await using var capture = await ScreenRecording.StartWindowAsync(tools.FFmpeg, path, target.Handle, 30);
        await Task.Delay(600);
        target.BackColor = Drawing.Color.FromArgb(228, 74, 32);
        target.Refresh();
        await Task.Delay(600);
        var points = await capture.StopAsync();
        await capture.StopAsync();
        target.Close();
        var video = await tools.ProbeAsync(path);
        if (points.Count > 0 || video.HasAudio || video.Duration < 0.8 || video.Fps != 30)
            throw new Exception("Unexpected capture properties");
        var start = new ProcessStartInfo(tools.FFmpeg) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (string arg in new[] { "-v", "error", "-nostdin", "-i", path, "-vf", "scale=1:1", "-pix_fmt", "rgb24", "-f", "rawvideo", "pipe:1" })
            start.ArgumentList.Add(arg);
        using var sample = Process.Start(start)!;
        using var raw = new MemoryStream();
        await sample.StandardOutput.BaseStream.CopyToAsync(raw);
        await sample.WaitForExitAsync();
        byte[] pixels = raw.ToArray();
        if (sample.ExitCode != 0 || pixels.Length < 6 || pixels[2] - pixels[0] < 80 || pixels[^3] - pixels[^1] < 80)
            throw new Exception($"Unexpected capture pixels: {string.Join(',', pixels.Take(3))} / {string.Join(',', pixels.TakeLast(3))}");
        Console.WriteLine($"PASS dedicated-window capture and color changes, {video.Width}x{video.Height}, {video.Duration:F2} s");
    }
}
