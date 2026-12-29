using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;
using static DogSC.Windows.Fixtures;

namespace DogSC.Windows;

internal static class UiChecks
{
    private static async Task<MainWindow> OpenEditor()
    {
        var editor=new MainWindow
        {
            ShowInTaskbar=false,ShowActivated=false,Left=-20000,Top=-20000,
            WindowStartupLocation=WindowStartupLocation.Manual
        };
        editor.Show();
        await WaitFor(()=>editor.RefreshDevices.IsEnabled, "device enumeration");
        return editor;
    }

    private static void Click(ButtonBase target)
    {
        if (!target.IsEnabled) throw new Exception("Disabled control: "+target.Name);
        target.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    private static async Task WaitFor(Func<bool> test,string message)
    {
        for(int i=0;i<400;i++)
        {
            if(test())return;
            await Task.Delay(50);
        }
        throw new TimeoutException("UI timeout: "+message);
    }

    public static async Task RecordingAsync(string folder)
    {
        var editor=await OpenEditor();
        if(!editor.RegisterShortcut())
        {
            editor.ReleaseShortcut();
            editor.Close();
            Console.WriteLine("SKIP interactive recording: hotkey in use");
            return;
        }
        using var target=new Forms.Form
        {
            Text="DogSC · synthetic recording",ClientSize=new Drawing.Size(640,360),
            BackColor=Drawing.Color.RoyalBlue,ShowInTaskbar=false,FormBorderStyle=Forms.FormBorderStyle.FixedToolWindow
        };
        target.Show();
        target.Refresh();
        editor.SetRecordingFolder(folder);
        editor.UseWindow(new CaptureTarget(new Drawing.Rectangle(Drawing.Point.Empty,target.ClientSize),target.Handle),
            "Synthetic");
        editor.SystemCheck.IsChecked=editor.MicCheck.IsChecked=editor.CamCheck.IsChecked=false;
        editor.TrackClicks.IsChecked=editor.FloatCheck.IsChecked=editor.CursorOn.IsChecked=false;
        editor.CountdownOn.IsChecked=false;
        var request=editor.ReadInputs();
        Check(request.Target.Window==target.Handle && request.Target.IsWindow && !request.Target.Cursor &&
            !request.TrackClicks && request is {SystemId:null,MicrophoneId:null,CameraName:null},
            "UNSAFE test target: no capture started");
        Click(editor.RecordButton);
        await WaitFor(()=>editor.IsCapturing || editor.IsIdle,"start");
        Check(editor.IsCapturing,editor.Status.Text);
        await Task.Delay(500);
        Click(editor.MarkMain);
        await Task.Delay(360);
        Click(editor.PauseMain);
        await WaitFor(()=>editor.IsPaused||editor.IsIdle,"pause");
        Check(editor.IsPaused,editor.Status.Text);
        target.BackColor=Drawing.Color.Red;
        target.Refresh();
        await Task.Delay(700);
        target.BackColor=Drawing.Color.ForestGreen;
        target.Refresh();
        Click(editor.PauseMain);
        await WaitFor(()=>editor.IsCapturing||editor.IsIdle,"resume");
        Check(editor.IsCapturing,editor.Status.Text);
        await Task.Delay(850);
        Click(editor.StopMain);
        await WaitFor(()=>editor.IsIdle,"stop");
        target.Close();
        Check(editor.Document?.Scenes.Length==2 && editor.Document.Markers().Count()==1 &&
            File.Exists(editor.ActiveProjectPath),editor.Status.Text);
        var movie=await ProjectFile.OpenAsync(editor.ActiveProjectPath!,MediaTools.Find());
        Check(movie.Scenes.Length==2 && movie.Markers().Count()==1,"automatic session project");
        for(int i=0;i<2;i++)
        {
            var frames=await FF("-i",movie.Scenes[i].Source.Video.Path,"-vf","scale=1:1","-pix_fmt","rgb24","-f","rawvideo","pipe:1");
            Check(frames.Length>30 && Enumerable.Range(0,frames.Length/3).All(n=>frames[3*n+(i==0 ? 2 : 1)]>frames[3*n]+40),
                "wrong window captured or paused frames leaked into the take");
        }
        editor.Close();
        Console.WriteLine("PASS live recorder controls on dedicated HWND only: start, mark, pause, resume, stop, reopen. No pause frames.");
    }

    public static async Task EditorAsync(string output,string folder)
    {
        Directory.CreateDirectory(output);
        var editor=await OpenEditor();
        if(editor.RegisterShortcut())
        {
            editor.ReleaseShortcut();
            Check(editor.RegisterShortcut(),"stop shortcut was not released");
            editor.ReleaseShortcut();
            Console.WriteLine("PASS Ctrl+Shift+F9 registration and release");
        }
        else editor.ReleaseShortcut();
        // Use generic display names in documentation screenshots. Do not publish personal device information.
        editor.SystemDevice.ItemsSource=new[]{new DeviceChoice("","默认播放设备")};
        editor.MicDevice.ItemsSource=new[]{new DeviceChoice("","默认录音设备")};
        editor.CamDevice.ItemsSource=new[]{"选择摄像头"};
        editor.MicDevice.SelectedIndex=editor.SystemDevice.SelectedIndex=editor.CamDevice.SelectedIndex=0;
        editor.FolderName.Text="视频  /  DogSC";
        editor.Displays.ItemsSource=new[]{"主屏幕    ·    2560 × 1440"};
        editor.Displays.SelectedIndex=0;
        editor.BoundsText.Text="整个屏幕    ·    2560 × 1440";
        editor.WelcomeBadge.Text="2560 × 1440    ·    30 fps";
        SaveLayout(editor,Path.Combine(output,"home.png"));
        var file=Path.Combine(folder,"试录.mp4");
        await FF("-f","lavfi","-i","testsrc2=d=5:r=30:s=640x360","-c:v","libx264",file);
        await Clip.SaveClicksAsync(file,[new(.5,.15,.14),new(2,.6,.5),new(4,.83,.78)]);
        await editor.LoadVideoAsync(file);
        await WaitFor(()=>editor.Transport.IsEnabled,"video ready");
        Check(editor.ExportButton.IsEnabled && editor.Shots.Text=="3 段运镜",editor.Status.Text);
        Click(editor.PlayButton);
        await Task.Delay(600);
        Check(editor.Player.Position.TotalSeconds>.05,"video did not advance");
        Click(editor.PlayButton);
        editor.Seek(1.5);
        editor.SplitClip(editor,new());
        Check(editor.Document!.Scenes.Length==2,"S split");
        editor.DeleteClip(editor,new());
        Check(editor.Document.Scenes.Length==1 && editor.Document.Length==1.5,"D delete");
        Click(editor.UndoButton);
        Click(editor.UndoButton);
        Check(editor.Document.Scenes.Length==1 && editor.Document.Length==5,"undo split/delete");
        Click(editor.RedoButton);
        Check(editor.Document.Scenes.Length==2,"redo");
        Click(editor.UndoButton);
        editor.Seek(2.1);
        await Task.Delay(250);
        SaveLayout(editor,Path.Combine(output,"edit.png"));
        string project=Path.Combine(folder,"示例.dogscwin");
        var projectSource=await CaptureTests.CheckMux(Directory.CreateDirectory(Path.Combine(folder,"editor-fixture")).FullName);
        var demo=Movie.From(projectSource.Media).WithSubtitles([new(.12,1.4,"录制并剪辑教程"),new(1.5,2.95,"校对字幕，再导出")]);
        var film=demo.Append(Scene.Full(new Footage(await MediaTools.Find().ProbeAsync(file),[])));
        await ProjectFile.SaveAsync(film,project);
        await editor.LoadVideoAsync(project);
        await WaitFor(()=>editor.Transport.IsEnabled,"project ready");
        editor.Seek(.75);
        await Task.Delay(300);
        foreach (var tab in new[]{editor.ViewTab,editor.SoundTab,editor.TextTab,editor.AssistTab,editor.EditTab})
        {
            tab.IsChecked=true;
            await Task.Delay(65);
            SaveLayout(editor,Path.Combine(output,tab.Name+".png"));
        }
        var export=new OutputDialog(film,new ExportOptions()) { Left=-20000, Top=-20000,
            WindowStartupLocation=WindowStartupLocation.Manual,ShowActivated=false };
        export.Show();
        SaveLayout(export,Path.Combine(output,"export.png"));
        export.Close();
        editor.Width=920;
        editor.Height=630;
        await Task.Delay(120);
        SaveLayout(editor,Path.Combine(output,"compact.png"));
        editor.Seek(2.65);
        Click(editor.PlayButton);
        await Task.Delay(1250);
        Check(editor.Player.Source.LocalPath==file && editor.Player.Position.TotalSeconds>.1,
            "preview did not cross a source boundary");
        editor.Close();
        Console.WriteLine("PASS WPF editing: startup, multi-source playback, split/delete, undo/redo, project reopen, inspectors and export settings");
    }

    public static void SaveLayout(Window window,string path)
    {
        window.UpdateLayout();
        var root=(FrameworkElement)window.Content;
        var target=new RenderTargetBitmap((int)root.ActualWidth,(int)root.ActualHeight,96,96,PixelFormats.Pbgra32);
        target.Render(root);
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(target));
        using var file=File.Create(path);
        png.Save(file);
    }
}
