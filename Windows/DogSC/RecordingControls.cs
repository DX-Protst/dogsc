using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Shell;
using Screen = System.Windows.Forms.Screen;
using Brushes = System.Windows.Media.Brushes;

namespace DogSC.Windows;

public partial class MainWindow
{
    private const int StopKey = 1269;
    private Screen[] screens = [];
    private Rectangle bounds;
    private ScreenRecording? recording;
    private string take = "";
    private WindowState restore;
    private nint handle;
    private bool stopRequested;
    private bool registered;
    private bool displayChanged;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        handle = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(handle)?.AddHook(WindowMessage);
    }

    private nint WindowMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == 0x0312 && registered && wParam == StopKey) // WM_HOTKEY
        {
            handled = true;
            if (phase == Phase.Recording) _ = StopRecordingAsync();
            else if (phase == Phase.Preparing)
            {
                stopRequested = true;
                cancel?.Cancel();
            }
        }
        if (message == 0x007E) // WM_DISPLAYCHANGE: never silently expand a selected region
        {
            displayChanged = true;
            stopRequested = true;
            if (phase == Phase.Preparing) cancel?.Cancel();
            Dispatcher.InvokeAsync(async () =>
            {
                if (phase == Phase.Recording) await StopRecordingAsync();
                if (phase == Phase.Idle && displayChanged) RefreshDisplays();
            });
        }
        return 0;
    }

    private void RefreshDisplays()
    {
        bool initial = screens.Length == 0;
        displayChanged = false;
        screens = Screen.AllScreens.OrderByDescending(s => s.Primary).ToArray();
        Displays.ItemsSource = screens.Select((s, i) =>
            $"{(s.Primary ? "主屏幕" : $"屏幕 {i + 1}")}   ·   {s.Bounds.Width} × {s.Bounds.Height}").ToArray();
        Displays.SelectedIndex = 0;
        if (!initial)
        {
            bounds = Rectangle.Empty;
            BoundsText.Text = "屏幕布局已变，请重新选择范围";
            RecordButton.IsEnabled = false;
            FullButton.Foreground = AreaButton.Foreground = Brushes.SlateGray;
        }
    }

    private void SwitchDisplay(object sender, SelectionChangedEventArgs e)
    {
        if (Displays.SelectedIndex >= 0) FullDisplay(sender, e);
    }

    private void FullDisplay(object sender, RoutedEventArgs e)
    {
        if (Displays.SelectedIndex >= 0) SetBounds(screens[Displays.SelectedIndex].Bounds, true);
    }

    private void SelectRegion(object sender, RoutedEventArgs e)
    {
        if (Displays.SelectedIndex < 0) return;
        Pause();
        var overlay = new AreaSelector(screens[Displays.SelectedIndex].Bounds) { Owner = this };
        if (overlay.ShowDialog() == true) SetBounds(overlay.Result, false);
    }

    private void SetBounds(Rectangle selected, bool full)
    {
        bounds = new(selected.X, selected.Y, selected.Width & ~1, selected.Height & ~1);
        RecordButton.IsEnabled = phase == Phase.Idle && !bounds.IsEmpty;
        BoundsText.Text = $"{(full ? "全屏" : "所选区域")}   ·   {bounds.Width} × {bounds.Height} px";
        FullButton.Foreground = full ? (System.Windows.Media.Brush)FindResource("Accent") : Brushes.SlateGray;
        AreaButton.Foreground = !full ? (System.Windows.Media.Brush)FindResource("Accent") : Brushes.SlateGray;
    }

    private async void ToggleRecording(object sender, RoutedEventArgs e)
    {
        if (phase == Phase.Recording) { await StopRecordingAsync(manual: true); return; }
        if (phase != Phase.Idle) return;
        Pause();
        restore = WindowState;
        stopRequested = false;
        try
        {
            var tools = MediaTools.Find();
            if (!Screen.AllScreens.Any(s => s.Bounds.Contains(bounds)) || bounds.Width < 2 || bounds.Height < 2)
            {
                RefreshDisplays();
                throw new InvalidOperationException("屏幕布局已改变，请重新选择录制范围。");
            }
            int fps = Rate60.IsChecked == true ? 60 : 30;
            take = Path.Combine(DogSC.Windows.Clip.RecordingsFolder(), $"DogSC-{DateTime.Now:yyyyMMdd-HHmmss-fff}.mp4");
            if (!RegisterShortcut() && MessageBox.Show(this, "停止快捷键被占用。继续后，请从任务栏恢复 DogSC 并单击“停止录制”。",
                "快捷键不可用", MessageBoxButton.OKCancel, MessageBoxImage.Information) != MessageBoxResult.OK) return;

            using var countdown = new CancellationTokenSource();
            cancel = countdown;
            SetPhase(Phase.Preparing, "", registered ? "Ctrl + Shift + F9 停止录制" : "从任务栏恢复窗口即可停止录制");
            for (int i = 3; i > 0; i--)
            {
                Activity.Text = $"即将开始录制    {i}";
                await Task.Delay(1000, countdown.Token);
            }
            cancel = null;
            WindowState = WindowState.Minimized;
            await Task.Delay(300);
            if (stopRequested || closeRequested || displayChanged) return;
            recording = await ScreenRecording.StartAsync(tools.FFmpeg, take, bounds.X, bounds.Y, bounds.Width, bounds.Height, fps, scale > 1);
            TaskbarItemInfo = new TaskbarItemInfo { ProgressState = TaskbarItemProgressState.Error, ProgressValue = 1 };
            SetPhase(Phase.Recording, "正在录制", registered ? "Ctrl + Shift + F9 停止录制" : "单击右侧按钮停止录制");
            Notify(scale > 1 ? "正在录制画面和点击位置。" : "正在录制画面，点击记录已关闭。");
            if (stopRequested || closeRequested) await StopRecordingAsync();
        }
        catch (OperationCanceledException) { Notify("录制已取消"); }
        catch (Exception ex) { WindowState = restore; Problem(ex); }
        finally
        {
            cancel = null;
            if (phase == Phase.Preparing || phase == Phase.Idle)
            {
                ReleaseShortcut();
                WindowState = restore;
                SetPhase(Phase.Idle);
            }
        }
    }

    private async Task StopRecordingAsync(bool manual = false)
    {
        if (phase != Phase.Recording || recording == null) return;
        SetPhase(Phase.Saving, "正在保存原片");
        ReleaseShortcut();
        TaskbarItemInfo = null;
        var active = recording;
        recording = null;
        try
        {
            await using var lifetime = active;
            var points = await active.StopAsync();
            if (manual && points.Count > 0 && active.Elapsed.TotalSeconds - points[^1].Time < 0.45)
            {
                // Suppress only a click on our stop button, never a hotkey user's final edit.
                var last = points[^1];
                var p = RecordButton.PointFromScreen(new System.Windows.Point(
                    bounds.Left + last.X * bounds.Width, bounds.Top + last.Y * bounds.Height));
                if (new Rect(RecordButton.RenderSize).Contains(p)) points = points.SkipLast(1).ToArray();
            }
            WindowState = restore;
            try { if (scale > 1) await DogSC.Windows.Clip.SaveClicksAsync(take, points); }
            catch (Exception ex) { Problem(new IOException($"原片已保存，点击记录写入失败。{ex.Message}")); }
            if (closeRequested) return;
            Activate();
            await LoadVideoAsync(take, points);
        }
        catch (Exception ex) { WindowState = restore; Problem(ex); }
        finally { if (phase == Phase.Saving) SetPhase(Phase.Idle); }
    }

    internal bool RegisterShortcut()
    {
        // MOD_NOREPEAT | CTRL | SHIFT, F9. Release immediately after recording ends.
        registered = registered || RegisterHotKey(handle, StopKey, 0x4006, 0x78);
        return registered;
    }

    internal void ReleaseShortcut()
    {
        if (registered) UnregisterHotKey(handle, StopKey);
        registered = false;
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint window, int id, uint mods, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint window, int id);
}
