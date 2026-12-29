using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Rectangle = System.Drawing.Rectangle;

namespace DogSC.Windows;

internal sealed class AreaSelector : Window
{
    private readonly Rectangle screen;
    private readonly Canvas canvas = new() { Background = new SolidColorBrush(Color.FromArgb(85, 5, 14, 32)) };
    private readonly Border box = new() {
        BorderBrush = Brushes.DeepSkyBlue, BorderThickness = new Thickness(2),
        Background = new SolidColorBrush(Color.FromArgb(28, 88, 166, 255))
    };
    private readonly TextBlock label = new() {
        Text = "拖动框选录制区域    ·    Esc 取消", Foreground = Brushes.White,
        Background = new SolidColorBrush(Color.FromArgb(230, 17, 35, 66)),
        FontSize = 15, Padding = new Thickness(12, 6, 12, 6)
    };
    private Point start;
    public Rectangle Result { get; private set; }

    public AreaSelector(Rectangle screen)
    {
        this.screen = screen;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        Cursor = Cursors.Cross;
        Content = canvas;
        canvas.Children.Add(box);
        canvas.Children.Add(label);
        Canvas.SetLeft(label, 18);
        Canvas.SetTop(label, 18);
        Loaded += (_, _) => SetWindowPos(new WindowInteropHelper(this).Handle, -1, screen.X, screen.Y, screen.Width, screen.Height, 0);
        KeyDown += (_, e) => { if (e.Key == Key.Escape) DialogResult = false; };
        MouseRightButtonDown += (_, _) => DialogResult = false;
        MouseLeftButtonDown += (_, e) => { start = e.GetPosition(canvas); canvas.CaptureMouse(); };
        MouseMove += (_, e) => { if (canvas.IsMouseCaptured) UpdateBox(e.GetPosition(canvas)); };
        MouseLeftButtonUp += (_, e) =>
        {
            if (!canvas.IsMouseCaptured) return;
            UpdateBox(e.GetPosition(canvas));
            canvas.ReleaseMouseCapture();
            if (Result.Width >= 32 && Result.Height >= 32) DialogResult = true;
            else label.Text = "区域至少为 32 × 32 像素，请重新框选";
        };
    }

    private void UpdateBox(Point point)
    {
        var rect = new Rect(start, point);
        rect.Intersect(new Rect(canvas.RenderSize));
        if (rect.IsEmpty) return;
        Canvas.SetLeft(box, rect.Left);
        Canvas.SetTop(box, rect.Top);
        box.Width = rect.Width;
        box.Height = rect.Height;
        var a = canvas.PointToScreen(rect.TopLeft);
        var b = canvas.PointToScreen(rect.BottomRight);
        Result = Constrain(screen, a, b);
        label.Text = $"{Result.Width & ~1} × {Result.Height & ~1} px    ·    松开确认    ·    Esc 取消";
    }

    internal static Rectangle Constrain(Rectangle display, Point a, Point b)
    {
        // Round inward at fractional DPI boundaries so no pixel outside the requested area is captured.
        int x = (int)Math.Ceiling(Math.Min(a.X, b.X)), y = (int)Math.Ceiling(Math.Min(a.Y, b.Y));
        int right = (int)Math.Floor(Math.Max(a.X, b.X)), bottom = (int)Math.Floor(Math.Max(a.Y, b.Y));
        if (right <= x || bottom <= y) return Rectangle.Empty;
        var clipped = Rectangle.Intersect(display, Rectangle.FromLTRB(x, y, right, bottom));
        return new Rectangle(clipped.X, clipped.Y, clipped.Width & ~1, clipped.Height & ~1);
    }

    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
}
