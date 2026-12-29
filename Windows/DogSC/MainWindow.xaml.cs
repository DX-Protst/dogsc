using Microsoft.Win32;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace DogSC.Windows;

public partial class MainWindow : Window
{
    private enum Phase { Idle, Working, Preparing, Recording, Paused, Saving }
    private Phase phase;
    private bool updating = true, closeRequested, closingApproved;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(25) };
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? operation;
    private Movie? movie, saved;
    private string? projectPath, resultPath;
    private ExportOptions export = new();
    private readonly List<(Movie Film,double At)> undo = [], redo = [];
    private double position;
    private PlayPosition cursor;
    private MediaTools Tools => MediaTools.Find();
    private bool Dirty => movie != null && movie != saved;
    private bool Idle => phase == Phase.Idle && !updating;
    internal Movie? Document => movie;
    private const string Videos = "视频文件|*.mp4;*.mov;*.m4v;*.mkv;*.webm;*.avi";
    private const string OpenFiles = "视频、工程或录制恢复文件|*.mp4;*.mov;*.m4v;*.mkv;*.webm;*.avi;*.dogscwin;*.recover.json|" +
        ProjectFile.Picker + "|" + Videos + "|录制恢复记录|*.recover.json";

    public MainWindow()
    {
        InitializeComponent();
        var screen = SystemParameters.WorkArea;
        Width = Math.Min(Width,screen.Width);
        Height = Math.Min(Height,screen.Height);
        if (screen.Height < 705) Rail.Height=151;
        SetupPanels();
        SetupRecorder();
        SetupTimeline();
        PlayButton.Content = "\uE768";
        RecordTab.IsChecked = true;
        updating=false;
        RefreshState();
        timer.Tick += Tick;
        timer.Start();
        Loaded += LoadedWindow;
        Closed += (_, _) =>
        {
            lifetime.Cancel();
            timer.Stop();
            ReleaseShortcut();
            CloseBar();
            ShutdownPlayback();
            lifetime.Dispose();
        };
    }

    private async void LoadedWindow(object sender, RoutedEventArgs e)
    {
        try
        {
            _ = Tools;
            await RefreshDevicesAsync();
            if (Application.Current is App && Environment.GetCommandLineArgs() is [_,string path] && File.Exists(path))
                await LoadVideoAsync(path);
        }
        catch (Exception ex) { Notify(ex.Message); }
    }

    private static Visibility Visible(bool condition) => condition ? Visibility.Visible : Visibility.Collapsed;

    private void RefreshState()
    {
        bool loaded = movie != null;
        ExportButton.IsEnabled = SaveButton.IsEnabled = SaveAsButton.IsEnabled = loaded;
        EditTab.IsEnabled=ViewTab.IsEnabled=SoundTab.IsEnabled=TextTab.IsEnabled=AssistTab.IsEnabled=loaded;
        UndoButton.IsEnabled=undo.Count>0;
        RedoButton.IsEnabled=redo.Count>0;
        Welcome.Visibility=Visible(!loaded);
        TimelinePanel.Visibility=MovieCanvas.Visibility=Playback.Visibility=TimeLabel.Visibility=Visible(loaded);
        Transport.IsEnabled=loaded && ready;
        string name=projectPath != null ? Path.GetFileNameWithoutExtension(projectPath) :
            loaded ? Path.GetFileName(movie!.Scenes[0].Source.Video.Path) : "";
        Filename.Text=name+(Dirty?"  •":"");
        Filename.ToolTip=projectPath ?? movie?.Scenes[0].Source.Video.Path;
        Title=loaded?$"{Filename.Text}   ·   DogSC":"DogSC · Windows";
        if (!loaded) VideoInfo.Text="";
        RecordLabel.Text=loaded?"录制并追加":"开始录制";
        StatusDetail.Text=loaded?$"{movie!.Scenes.Length} 个片段    ·    {movie.Subtitles().Length} 条字幕":"本地处理";
    }

    private void Navigate(object sender,RoutedEventArgs e)
    {
        if (Inspector==null) return;
        var pages = new[] {RecordPanel,EditPanel,ViewPanel,SoundPanel,TextPanel,AssistPanel};
        var tabs = new[] {RecordTab,EditTab,ViewTab,SoundTab,TextTab,AssistTab};
        string[] names = ["录制设置","剪辑与片段","画面与运镜","混音","字幕","智能剪辑"];
        int page=Array.IndexOf(tabs,sender);
        if (page<0) return;
        for (int i=0;i<pages.Length;i++) pages[i].Visibility=Visible(i==page);
        InspectorTitle.Text=names[page];
        RecordFooter.Visibility=RefreshDevices.Visibility=Visible(page==0);
        Shots.Visibility=Visible(page==2);
        Inspector.ScrollToTop();
    }

    private void Notify(string message,string? file=null)
    {
        Status.Text=message.ReplaceLineEndings("  ");
        Status.ToolTip=message;
        resultPath=file;
        Reveal.Visibility=Visible(file!=null);
    }

    private void Problem(Exception ex)
    {
        Notify(ex.Message);
        if (!closeRequested && Application.Current is App)
            MessageBox.Show(this,ex.Message,"DogSC",MessageBoxButton.OK,MessageBoxImage.Warning);
        else if (Application.Current is not App) Console.Error.WriteLine(ex);
    }

    private void SetBusy(Phase state,string heading="",string text="",bool cancel=false)
    {
        phase=state;
        bool idle=state==Phase.Idle, live=state is Phase.Recording or Phase.Paused;
        Header.IsEnabled=Workspace.IsEnabled=idle;
        Curtain.Visibility=Visible(!idle);
        Activity.Text=heading;
        Detail.Text=text;
        Detail.Visibility=Visible(text.Length>0);
        Progress.Visibility=Visible(!live && state != Phase.Preparing);
        Progress.IsIndeterminate=true;
        Progress.Value=0;
        CancelButton.Visibility=Visible(cancel);
        LiveCommands.Visibility=Visible(live);
        PauseMain.Content=phase==Phase.Paused?"继续":"暂停";
        MarkMain.IsEnabled=state==Phase.Recording;
        if (idle)
        {
            if (displayChanged) RefreshDisplays();
            RefreshState();
            if (closeRequested) Dispatcher.InvokeAsync(Close);
        }
    }

    private IProgress<RenderProgress> ProgressReporter()
    {
        var owner=operation;
        return new Progress<RenderProgress>(step=>
        {
            if (owner==null || operation!=owner || phase!=Phase.Working) return;
            Progress.IsIndeterminate=false;
            Progress.Value=step.Fraction;
            Detail.Visibility=Visibility.Visible;
            Detail.Text=$"{step.Message}    {step.Fraction:P0}";
        });
    }

    private async Task WorkAsync(string heading,Func<CancellationToken,Task> job,bool cancellable=true)
    {
        if (phase!=Phase.Idle) return;
        Pause();
        using var current=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        operation=current;
        SetBusy(Phase.Working,heading,cancel:cancellable);
        try { await job(current.Token); }
        catch (OperationCanceledException) when (current.IsCancellationRequested) {Notify("操作已取消，原片未更改。");}
        catch (TimeoutException) {Problem(new IOException("操作超时，请检查文件或设备后重试。"));}
        catch (Exception ex) {Problem(ex);}
        finally {operation=null;SetBusy(Phase.Idle);}
    }

    private void CancelAction(object sender,RoutedEventArgs e)
    {
        if (CancelButton.Visibility==Visibility.Visible) operation?.Cancel();
    }

    private void ShowResult(object sender,RoutedEventArgs e)
    {
        if (resultPath==null) return;
        try
        {
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),
                $"/select,\"{resultPath}\"") { UseShellExecute=true });
        }
        catch (Exception ex){Problem(ex);}
    }

    private void About(object sender,RoutedEventArgs e)
    {
        Pause();
        using var stream=typeof(App).Assembly.GetManifestResourceStream("DogSC.LICENSE")!;
        using var reader=new StreamReader(stream);
        var about=new Window { Owner=this,Title="使用指南 · DogSC for Windows",Width=530,Height=584,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=System.Windows.Media.Brushes.White,
            FontFamily=FontFamily,ShowInTaskbar=false };
        string licenses="";
        using var notice=typeof(App).Assembly.GetManifestResourceStream("DogSC.NOTICES");
        if (notice!=null) {using var sr=new StreamReader(notice); licenses=sr.ReadToEnd();}
        about.Content=new ScrollViewer { Content=new TextBlock
        {
            Margin=new Thickness(21),TextWrapping=TextWrapping.Wrap,FontSize=13,LineHeight=22,
            Text="DogSC for Windows    ·    0.2 Beta\n基于 laogou717/dogsc v0.4.3 的 Windows 移植\n\n"+
              "录制中\nCtrl + Shift + F9   停止并保存\nCtrl + Shift + F10   暂停 / 继续\nCtrl + Alt + M   标记需要回看的时刻\n\n"+
              "编辑时\n空格   播放或暂停      ← / →   前后逐帧\nS   分割      D / Delete   删除片段或选区\nQ / W   修剪当前片段左侧 / 右侧\nShift + 拖动   选取时间范围      Esc   取消选择\nCtrl + 滚轮   缩放时间线      M   添加标记\n单击画面   添加运镜焦点      Ctrl + Z / Y   撤销 / 重做\n\n"+
              "文件\nCtrl + O   打开      Ctrl + I   追加素材\nCtrl + S   保存工程      Ctrl + Shift + S   另存工程\nCtrl + E   导出 MP4 / M4A\n\n"+
              "工程引用本地素材，请一起保留。字幕识别使用本地模型，需自行校对。FFmpeg 为外部程序。\n\n"+
              reader.ReadToEnd()+"\n\n"+licenses
        }};
        about.ShowDialog();
    }
}
