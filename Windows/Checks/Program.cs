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
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources = new ResourceDictionary { Source = new Uri("/DogSC.Windows;component/Styles.xaml", UriKind.Relative) };
        app.Startup += async (_, _) =>
        {
            int exitCode = 1;
            var temp = Directory.CreateTempSubdirectory("dogsc-win-check-");
            try
            {
                ZoomTests.Run();
                MacClickTests.Run();
                var rect = AreaSelector.Constrain(new Drawing.Rectangle(-1280, 0, 1280, 720),
                    new Point(-540.4, 798.5), new Point(-1400.25, 7.4));
                if (rect != new Drawing.Rectangle(-1280, 8, 738, 712))
                    throw new Exception("Monitor clipping, DPI or negative coordinates");
                Console.WriteLine("PASS zoom planner, capture bounds and Mac click import");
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
                if (Array.IndexOf(args, "--preview") is int index && index >= 0)
                    await CheckEditor(args[index + 1], temp.FullName);
                exitCode = 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally
            {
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

    private static async Task CheckEditor(string output, string folder)
    {
        Directory.CreateDirectory(output);
        var editor = new MainWindow { ShowInTaskbar = false, ShowActivated = false, Left = -20000, Top = -20000,
            WindowStartupLocation = WindowStartupLocation.Manual };
        editor.Show();
        await Task.Delay(300);
        if (editor.RegisterShortcut())
        {
            editor.ReleaseShortcut();
            if (!editor.RegisterShortcut()) throw new Exception("Stop shortcut was not released");
            editor.ReleaseShortcut();
            Console.WriteLine("PASS Ctrl+Shift+F9 registration and release");
        }
        else Console.WriteLine("SKIP Ctrl+Shift+F9 already in use");
        SaveLayout(editor, Path.Combine(output, "home.png"));
        var file = Directory.GetFiles(folder, "原始 30 fps.mp4", SearchOption.AllDirectories).Single();
        await editor.LoadVideoAsync(file);
        await Task.Delay(800);
        if (!editor.ExportButton.IsEnabled || !editor.Transport.IsEnabled || editor.Shots.Text != "3 段运镜")
            throw new InvalidOperationException($"Preview did not load: {editor.Status.Text}, {editor.Shots.Text}");
        editor.PlayButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        await Task.Delay(500);
        if (editor.Player.Position.TotalSeconds <= 0) throw new Exception("Preview did not advance");
        SaveLayout(editor, Path.Combine(output, "edit.png"));
        editor.Close();
        Console.WriteLine("PASS WPF editor startup, sidecar, playback and layout");
    }

    private static void SaveLayout(MainWindow window, string output)
    {
        window.UpdateLayout();
        var root = (FrameworkElement)window.Content;
        var target = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        target.Render(root);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(target));
        using var file = File.Create(output);
        png.Save(file);
    }
}
