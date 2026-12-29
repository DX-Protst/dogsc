using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace DogSC.Windows;

public partial class MainWindow
{
    private bool ready, playing;
    private double position;

    private static string Stamp(double seconds) =>
        TimeSpan.FromSeconds(seconds).ToString(seconds >= 3600 ? @"hh\:mm\:ss\.ff" : @"mm\:ss\.ff");

    private void VideoReady(object sender, RoutedEventArgs e)
    {
        ready = true;
        Transport.IsEnabled = phase == Phase.Idle;
        Seek(position);
    }

    private void VideoEnded(object sender, RoutedEventArgs e)
    {
        Pause();
        Seek(cut.End);
    }

    private void VideoFailed(object sender, ExceptionRoutedEventArgs e)
    {
        ready = playing = Transport.IsEnabled = false;
        PlayButton.Content = "\uE768";
        Notify("Windows 无法预览此视频。仍可用时间线定位并导出 H.264，再打开导出的视频。");
    }

    private void Play(object sender, RoutedEventArgs e)
    {
        if (!ready || clip == null) return;
        if (playing) { Pause(); return; }
        if (position < cut.Start || position >= cut.End - 0.5 / clip.Fps) Seek(cut.Start);
        playing = true;
        Player.Play();
        PlayButton.Content = "\uE769";
    }

    private void Pause()
    {
        if (!playing) return;
        playing = false;
        Player.Pause();
        PlayButton.Content = "\uE768";
    }

    private void Seek(double time)
    {
        if (clip == null) return;
        position = Math.Clamp(time, 0, clip.Duration);
        if (ready)
            Player.Position = TimeSpan.FromSeconds(Math.Min(position, Math.Max(0, clip.Duration - 0.5 / clip.Fps)));
        UpdateHead();
    }

    private void PreviousFrame(object sender, RoutedEventArgs e) => Step(-1);
    private void NextFrame(object sender, RoutedEventArgs e) => Step(1);

    private void Step(int direction)
    {
        if (clip == null) return;
        Pause();
        Seek(position + (double)direction / clip.Fps);
    }

    private void ResizeStage(object sender, SizeChangedEventArgs e) => FitPreview();
    private void FitPreview()
    {
        if (clip == null || Stage.ActualHeight < 1 || Stage.ActualWidth < 1) return;
        double fit = Math.Min(Stage.ActualWidth / clip.Width, Stage.ActualHeight / clip.Height);
        Viewport.Width = Player.Width = fit * clip.Width;
        Viewport.Height = Player.Height = fit * clip.Height;
        UpdateHead();
    }

    private void UpdateHead()
    {
        if (clip == null) return;
        Playhead.Text = Stamp(position);
        Needle.Margin = new Thickness(Math.Max(0, Rail.ActualWidth - 2) * position / clip.Duration, 0, 0, 0);
        var view = plan.At(position - cut.Start);
        Camera.Matrix = new Matrix(view.Scale, 0, 0, view.Scale,
            (0.5 - view.Scale * view.X) * Viewport.Width, (0.5 - view.Scale * view.Y) * Viewport.Height);
    }

    private void StartSeek(object sender, MouseButtonEventArgs e)
    {
        Pause();
        Rail.CaptureMouse();
        DragSeek(sender, e);
    }

    private void DragSeek(object sender, MouseEventArgs e)
    {
        if (Rail.IsMouseCaptured && clip != null)
            Seek(clip.Duration * e.GetPosition(Rail).X / Rail.ActualWidth);
    }

    private void EndSeek(object sender, MouseButtonEventArgs e) => Rail.ReleaseMouseCapture();

    private void TrimStart(object sender, RoutedEventArgs e) => SetRange(new(position, cut.End));
    private void TrimEnd(object sender, RoutedEventArgs e) => SetRange(new(cut.Start, position));
    private void ResetCut(object sender, RoutedEventArgs e) => SetRange(new(0, clip?.Duration ?? 0));

    private void SetRange(EditRange range)
    {
        if (clip == null) return;
        Pause();
        if (!range.IsValid(clip)) { Notify("终点必须晚于起点，至少保留一帧。"); return; }
        cut = range;
        Replan();
        Notify("蓝色范围将导出为新视频。原片保持不变。");
    }

    private void AddFocus(object sender, MouseButtonEventArgs e)
    {
        if (!ready || clip == null || phase != Phase.Idle) return;
        if (position < cut.Start || position >= cut.End) { Notify("请先将播放头移到蓝色范围内。"); return; }
        Pause();
        // WPF translates the click back through the current camera transform.
        Point p = e.GetPosition(Player);
        clicks.Add(new(position, Math.Clamp(p.X / Player.ActualWidth, 0, 1), Math.Clamp(p.Y / Player.ActualHeight, 0, 1)));
        Replan();
        Notify(scale > 1 ? "已添加焦点。播放可查看运镜效果，Ctrl+Z 可撤销。" : "已添加焦点。选择缩放倍率即可查看效果。");
    }

    private void UndoPoint(object sender, RoutedEventArgs e)
    {
        if (clicks.Count <= originalClicks) return;
        clicks.RemoveAt(clicks.Count - 1);
        Replan();
        Notify("已撤销最近添加的焦点。");
    }

    private void ScaleChanged(object sender, RoutedEventArgs e)
    {
        scale = double.Parse((string)((RadioButton)sender).Tag, CultureInfo.InvariantCulture);
        if (clip != null) Replan();
    }

    private void Replan()
    {
        plan = cut.Plan(clicks, scale);
        Shots.Text = scale > 1 ? $"{plan.Count} 段运镜" : "已关闭";
        UndoFocus.Visibility = clicks.Count > originalClicks ? Visibility.Visible : Visibility.Collapsed;
        Selection.Text = $"{Stamp(cut.Start)}  –  {Stamp(cut.End)}    ·    {cut.Duration:0.00} 秒";
        DrawRail();
    }

    private void ResizeRail(object sender, SizeChangedEventArgs e) => DrawRail();

    private void DrawRail()
    {
        if (clip == null) return;
        double factor = Rail.ActualWidth / clip.Duration;
        Retained.Visibility = Visibility.Visible;
        Retained.Margin = new Thickness(cut.Start * factor, 0, (clip.Duration - cut.End) * factor, 0);
        Pins.Children.Clear();
        // Limit the number of WPF elements to one per four logical pixels even on long recordings.
        var positions = new HashSet<int>();
        foreach (var click in clicks)
        {
            int x = (int)(click.Time * factor);
            if (!positions.Add(x / 4)) continue;
            var pin = new Rectangle { Width = 2, Height = 16, Fill = Brushes.CornflowerBlue };
            Canvas.SetLeft(pin, x);
            Canvas.SetTop(pin, 6);
            Pins.Children.Add(pin);
        }
        UpdateHead();
    }
}
