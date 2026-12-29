using Microsoft.Win32;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace DogSC.Windows;

public partial class MainWindow : Window
{
    enum Phase { Idle, Preparing, Recording, Saving, Opening, Exporting }
    private Phase phase;
    private CancellationTokenSource? cancel;
    private Clip? clip;
    private EditRange cut;
    private readonly List<ClickPoint> clicks = [];
    private int originalClicks;
    private ZoomPlan plan = ZoomPlan.Create([], 0);
    private double scale = 1.6;
    private bool closeRequested;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(25) };
    private readonly string title;

    public MainWindow()
    {
        InitializeComponent();
        title = Title;
        PlayButton.Content = "\uE768";
        RefreshDisplays();
        SetPhase(Phase.Idle);
        timer.Tick += Tick;
        timer.Start();
        Closed += (_, _) => { timer.Stop(); Player.Close(); };
        Loaded += (_, _) =>
        {
            try { MediaTools.Find(); }
            catch (FileNotFoundException e) { Notify(e.Message); }
        };
    }

    private void SetPhase(Phase next, string activity = "", string detail = "")
    {
        phase = next;
        bool idle = phase == Phase.Idle, live = phase == Phase.Recording;
        bool exporting = phase == Phase.Exporting;
        OpenButton.IsEnabled = Settings.IsEnabled = Lens.IsEnabled = FolderButton.IsEnabled = idle;
        RecordButton.IsEnabled = (idle && !bounds.IsEmpty) || live;
        StopHint.Text = !idle && !registered ? "从任务栏恢复窗口，单击停止" : "Ctrl + Shift + F9  停止录制";
        ExportButton.IsEnabled = Timeline.IsEnabled = idle && clip != null;
        Transport.IsEnabled = idle && ready;
        RecordLabel.Text = live ? "停止录制" : "开始录制";
        RecordButton.Background = live ? Brushes.Firebrick : (Brush)FindResource("Accent");
        RecordDot.Fill = live ? Brushes.White : new SolidColorBrush(Color.FromRgb(255, 106, 117));
        Curtain.Visibility = idle ? Visibility.Collapsed : Visibility.Visible;
        Activity.Text = activity;
        Detail.Text = detail;
        CancelButton.Visibility = cancel != null ? Visibility.Visible : Visibility.Collapsed;
        Progress.Visibility = exporting ? Visibility.Visible : Visibility.Collapsed;
        Progress.Value = 0;
        if (idle)
        {
            if (displayChanged) RefreshDisplays();
            Title = title;
            if (closeRequested) Dispatcher.InvokeAsync(Close);
        }
    }

    private void Notify(string message)
    {
        Status.Text = message;
        Status.ToolTip = message;
    }

    private void Problem(Exception e)
    {
        Notify(e.Message);
        if (!closeRequested) MessageBox.Show(this, e.Message, "DogSC", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void CancelAction(object sender, RoutedEventArgs e) => cancel?.Cancel();

    private async void OpenVideo(object sender, RoutedEventArgs e)
    {
        if (phase != Phase.Idle) return;
        Pause();
        var picker = new OpenFileDialog { Filter = "视频文件|*.mp4;*.mov;*.m4v", Title = "打开视频或 Mac 工程中的原始录屏" };
        if (picker.ShowDialog(this) == true) await LoadVideoAsync(picker.FileName);
    }

    private async void DropVideo(object sender, DragEventArgs e)
    {
        if (phase == Phase.Idle && e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
            await LoadVideoAsync(files[0]);
    }

    internal async Task LoadVideoAsync(string path, IReadOnlyList<ClickPoint>? recorded = null)
    {
        Pause();
        SetPhase(Phase.Opening, "正在读取视频");
        try
        {
            if (Path.GetExtension(path).ToLowerInvariant() is not (".mp4" or ".mov" or ".m4v"))
                throw new InvalidDataException("请选择 MP4、MOV 或 M4V 视频。");
            var next = await MediaTools.Find().ProbeAsync(path);
            string? warning = null;
            if (recorded == null)
            {
                try { recorded = await Task.Run(next.ReadClicks); }
                catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException or InvalidDataException)
                {
                    warning = "点击记录无法读取，已打开原始视频。";
                    recorded = [];
                }
            }
            ready = false;
            Player.Close();
            clip = next;
            clicks.Clear();
            clicks.AddRange(recorded);
            originalClicks = clicks.Count;
            cut = new(0, clip.Duration);
            Filename.Text = Path.GetFileName(path);
            Filename.ToolTip = path;
            Welcome.Visibility = Visibility.Collapsed;
            Viewport.Visibility = Visibility.Visible;
            VideoInfo.Text = $"{clip.Width} × {clip.Height}  ·  {clip.Fps} fps";
            Runtime.Text = Stamp(clip.Duration);
            FitPreview();
            position = 0;
            Replan();
            Notify(warning ?? $"已载入 {clicks.Count} 个点击位置。单击画面可添加焦点，空格键播放。");
            Player.Source = new Uri(clip.Path);
            Player.Play();
            Player.Pause();
        }
        catch (Exception ex) { Problem(ex); }
        finally { SetPhase(Phase.Idle); }
    }

    private async void ExportVideo(object sender, RoutedEventArgs e)
    {
        if (phase != Phase.Idle || clip == null) return;
        Pause();
        var dialog = new SaveFileDialog {
            Title = "导出 H.264 视频", Filter = "MP4 视频|*.mp4", OverwritePrompt = true, DefaultExt = ".mp4",
            FileName = Path.GetFileNameWithoutExtension(clip.Path) + "-剪辑.mp4",
            InitialDirectory = Path.GetDirectoryName(clip.Path)
        };
        if (dialog.ShowDialog(this) != true) return;
        using var operation = new CancellationTokenSource();
        cancel = operation;
        SetPhase(Phase.Exporting, "正在导出", $"H.264   /   {clip.Width} × {clip.Height}   /   {clip.Fps} fps");
        var progress = new Progress<double>(p =>
        {
            if (cancel != operation) return;
            Progress.Value = p;
            Activity.Text = $"正在导出   {p:P0}";
        });
        try
        {
            await MediaTools.Find().ExportAsync(clip, cut, plan, dialog.FileName, progress, operation.Token,
                replace: File.Exists(dialog.FileName));
            Notify($"导出完成    {dialog.FileName}");
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested) { Notify("已取消导出"); }
        catch (Exception ex) { Problem(ex); }
        finally { cancel = null; SetPhase(Phase.Idle); }
    }

    private void HandleKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && cancel != null) { cancel.Cancel(); e.Handled = true; return; }
        if (phase != Phase.Idle || Displays.IsDropDownOpen) return;
        switch (Keyboard.Modifiers, e.Key)
        {
            case (ModifierKeys.Control, Key.O): OpenVideo(this, e); break;
            case (ModifierKeys.Control, Key.E): ExportVideo(this, e); break;
            case (ModifierKeys.Control, Key.Z): UndoPoint(this, e); break;
            case (ModifierKeys.None, Key.Space) when ready: Play(this, e); break;
            case (ModifierKeys.None, Key.Left): PreviousFrame(this, e); break;
            case (ModifierKeys.None, Key.Right): NextFrame(this, e); break;
            case (ModifierKeys.None, Key.Q): TrimStart(this, e); break;
            case (ModifierKeys.None, Key.W): TrimEnd(this, e); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Tick(object? sender, EventArgs e)
    {
        if (phase == Phase.Recording && recording != null)
        {
            if (recording.HasExited) { _ = StopRecordingAsync(); return; }
            string time = recording.Elapsed.ToString(@"hh\:mm\:ss");
            Title = $"●  {time}   正在录制   ·   {StopHint.Text}";
            Activity.Text = "正在录制    " + time;
        }
        else if (playing && clip != null)
        {
            position = Player.Position.TotalSeconds;
            if (position >= cut.End) { Pause(); Seek(cut.End); }
            else UpdateHead();
        }
    }

    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (phase == Phase.Idle) return;
        e.Cancel = closeRequested = true;
        cancel?.Cancel();
        if (phase == Phase.Recording) await StopRecordingAsync();
    }

    private void ShowFolder(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(DogSC.Windows.Clip.RecordingsFolder()) { UseShellExecute = true }); }
        catch (Exception ex) { Problem(ex); }
    }

    private void About(object sender, RoutedEventArgs e)
    {
        using var stream = typeof(App).Assembly.GetManifestResourceStream("DogSC.LICENSE")!;
        using var text = new StreamReader(stream);
        MessageBox.Show(this, "DogSC · Windows 技术预览 0.1\n基于 laogou717/dogsc v0.4.3\n" +
            "录制使用外部 FFmpeg。手动添加的焦点和裁剪范围仅在本次编辑中生效。\n\n" + text.ReadToEnd(), "关于 DogSC");
    }
}
