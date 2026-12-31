using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace DogSC.Windows;

internal sealed record CaptureTarget(Rectangle Bounds, nint Window = 0, string? Camera = null, bool Cursor = true,
    uint ProcessId = 0, int MaxHeight = 0, int Quality = 18, int CameraHeight = 0, bool MirrorCamera = false, double Beauty = 0, bool Keyboard=false,
    bool HideDesktop=false,bool HideTaskbar=false)
{
    public bool MaskDesktop=>!IsCamera&&!IsWindow&&(HideDesktop||HideTaskbar);
    public Size OutputSize()
    {
        Size size=IsCamera ? new Size(CameraHeight>0 ? CameraHeight*16/9:1920,CameraHeight>0?CameraHeight:1080) : CurrentBounds().Size;
        if(MaxHeight<=0 || size.Width<=0 || size.Height<=0)return size;
        int w=Math.Max(size.Width,size.Height), h=Math.Min(size.Width,size.Height);
        double ratio=Math.Min(1,Math.Min(MaxHeight*16d/(9*w),MaxHeight/(double)h));
        return new(Math.Max(2,(int)(size.Width*ratio)&~1),Math.Max(2,(int)(size.Height*ratio)&~1));
    }
    public static string BeautyFilter(double amount)
    {
        amount=Math.Clamp(amount,0,1);
        return $"hqdn3d={MediaTools.Number(2+amount*6)}:3:3:2,eq=brightness={MediaTools.Number(amount*.04)}:saturation={MediaTools.Number(1+amount*.08)}";
    }
    public bool IsCamera => Camera is not null;
    public bool IsWindow => Window != 0;
    internal uint AudioProcess()
    {
        if(!IsWindow||GetWindowThreadProcessId(Window,out uint pid)==0||pid==0||(ProcessId!=0&&pid!=ProcessId))
            throw new InvalidOperationException("所选窗口已关闭或更换应用，请重新选择。");
        return pid;
    }

    public Rectangle CurrentBounds()
    {
        if (!IsWindow) return Bounds;
        GetWindowThreadProcessId(Window, out uint current);
        if ((ProcessId != 0 && current != ProcessId) || IsIconic(Window) ||
            !GetClientRect(Window, out var rect) || !ClientToScreen(Window, out var p)) return Rectangle.Empty;
        return new(p.X, p.Y, rect.Right & ~1, rect.Bottom & ~1);
    }

    public bool OwnsFocus(nint hwnd)
    {
        if(hwnd==0 || IsCamera || IsIconic(hwnd) || !IsWindowVisible(hwnd))return false;
        GetWindowThreadProcessId(hwnd,out var pid);
        if(pid==0||pid==Environment.ProcessId)return false;
        if(IsWindow)return hwnd==Window && (ProcessId==0||ProcessId==pid);
        if(!GetClientRect(hwnd,out var rect)||!ClientToScreen(hwnd,out var p))return false;
        return Bounds.IntersectsWith(new Rectangle(p.X,p.Y,rect.Right,rect.Bottom));
    }

    public bool ContainsClick(int x, int y)
    {
        nint root = GetAncestor(WindowFromPoint(new Point(x, y)), 2);
        GetWindowThreadProcessId(root, out uint process);
        // Recorder, countdown, controls and the editor never generate automatic zooms.
        return process != Environment.ProcessId && (!IsWindow || root == Window);
    }

    public static IReadOnlyList<(string Title, CaptureTarget Target)> VisibleWindows()
    {
        var windows = new List<(string, CaptureTarget)>();
        EnumWindows((window, _) =>
        {
            if (!IsWindowVisible(window) || IsIconic(window)) return true;
            GetWindowThreadProcessId(window, out var pid);
            if (pid == Environment.ProcessId || pid == 0) return true;
            var title = new StringBuilder(300);
            if (GetWindowText(window, title, title.Capacity) <= 0) return true;
            if (DwmGetWindowAttribute(window, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
            var candidate = new CaptureTarget(default, window, ProcessId: pid);
            var bounds = candidate.CurrentBounds();
            if (bounds.Width >= 32 && bounds.Height >= 32) windows.Add((title.ToString(), candidate with { Bounds = bounds }));
            return true;
        }, 0);
        return windows;
    }

    public static async Task<IReadOnlyList<string>> CamerasAsync(MediaTools tools, CancellationToken ct)
    {
        var names = new List<string>();
        try
        {
            // Device enumeration ends with "dummy input" failure and never starts camera streaming.
            await MediaTools.RunAsync(tools.FFmpeg, ["-hide_banner", "-nostdin", "-list_devices", "true",
                "-f", "dshow", "-i", "dummy"], _ => { }, ct, onError: line =>
                {
                    var match = Regex.Match(line, "\"(.+)\"\\s+\\(video\\)");
                    if (match.Success) names.Add(match.Groups[1].Value);
                }).ConfigureAwait(false);
        }
        catch (InvalidOperationException) { }
        return names.Distinct().ToArray();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    private delegate bool WindowCallback(nint hwnd, nint arg);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback cb, nint data);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint h, StringBuilder text, int max);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint h, out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint hwnd, out Point p);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Point p);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint h, uint type);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint h, out uint pid);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint h, int attribute, out int value, int size);
}
