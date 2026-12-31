using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using WinRT;

namespace DogSC.Windows;

/// <summary>
/// Windows Graphics Capture targets the selected HWND or the monitor used for desktop masking.
/// WGC only emits frames when something changes. Feed occasional repeats into the wall-clocked
/// encoder so a static window can start, stop and synchronise with audio without a repaint.
/// </summary>
internal sealed class WindowFrames : IDisposable
{
    private readonly IDirect3DDevice device;
    private readonly GraphicsCaptureItem item;
    private readonly Direct3D11CaptureFramePool pool;
    private readonly GraphicsCaptureSession session;
    private readonly int width, height;
    private readonly Rectangle client;
    private readonly CaptureTarget target;
    private readonly DesktopMatte? matte;
    public string Size => matte==null?$"{width}x{height}":$"{client.Width}x{client.Height}";
    public string Filter => $"crop={client.Width}:{client.Height}:{client.X}:{client.Y},setsar=1";

    public WindowFrames(CaptureTarget target)
    {
        this.target = target;
        var bounds = target.CurrentBounds();
        if ((!target.IsWindow&&!target.MaskDesktop) || bounds.IsEmpty || !GraphicsCaptureSession.IsSupported())
            throw new NotSupportedException("无法使用 Windows 图形捕获。");
        var interop = GraphicsCaptureItem.As<ICaptureInterop>();
        Guid id = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
        var display=Rectangle.Empty;
        nint pointer;
        if(target.IsWindow)pointer=interop.CreateForWindow(target.Window,ref id);
        else
        {
            display=System.Windows.Forms.Screen.FromRectangle(bounds).Bounds;
            nint monitor=MonitorFromPoint(bounds.Location,0);
            if(monitor==0||!display.Contains(bounds))throw new IOException("显示器布局已变化，请重新选择录制范围。");
            pointer=interop.CreateForMonitor(monitor,ref id);
        }
        try { item = GraphicsCaptureItem.FromAbi(pointer); }
        finally { Marshal.Release(pointer); }
        var size = item.Size;
        width = size.Width;
        height = size.Height;
        if (width < bounds.Width || height < bounds.Height || (long)width*height>67_108_864)
            throw new InvalidOperationException("目标窗口的可录制大小已经变化。");
        if(target.IsWindow)
        {
            Marshal.ThrowExceptionForHR(DwmGetWindowAttribute(target.Window,9,out var frame,16));
            int x = Math.Clamp(bounds.Left - frame.Left, 0, width-bounds.Width);
            int y = Math.Clamp(bounds.Top - frame.Top, 0, height-bounds.Height);
            client = new(x, y, bounds.Width, bounds.Height);
        }
        else
        {
            if(width!=display.Width||height!=display.Height)throw new IOException("显示器大小已变化，请重新选择录制范围。");
            client=new(Point.Empty,bounds.Size);
            matte=new(target,display,DesktopWallpaper.Read(display,bounds));
        }
        device = CreateDevice();
        try
        {
            pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device,
                DirectXPixelFormat.B8G8R8A8UIntNormalized, 3, size);
            session = pool.CreateCaptureSession(item);
            session.IsCursorCaptureEnabled = target.Cursor&&matte==null;
        }
        catch { Dispose(); throw; }
    }

    public async Task SendAsync(Stream pipe, int fps, CancellationToken stop)
    {
        try
        {
            byte[] pixels = new byte[checked(width*height*4)];
            var buffer = pixels.AsBuffer();
            session.StartCapture();
            bool haveFrame = false;
            double last = 0;
            var clock = Stopwatch.StartNew();
            while (!stop.IsCancellationRequested)
            {
                var latest = pool.TryGetNextFrame();
                // Releasing old surfaces before waiting avoids accumulating a queue of stale frames.
                while (pool.TryGetNextFrame() is {} newer)
                {
                    latest?.Dispose();
                    latest = newer;
                }
                bool changed = latest != null;
                using (latest)
                {
                    if (latest != null)
                    {
                        if (latest.ContentSize.Width != width || latest.ContentSize.Height != height)
                            throw new IOException("目标窗口已调整大小，原始画面已保留。");
                        using var bitmap = await SoftwareBitmap.CreateCopyFromSurfaceAsync(latest.Surface);
                        bitmap.CopyToBuffer(buffer);
                        haveFrame = true;
                    }
                }
                double elapsed = clock.Elapsed.TotalSeconds;
                if (changed || (haveFrame && elapsed-last >= (matte!=null&&target.Cursor?1d/fps:.08)))
                {
                    last = elapsed;
                    await pipe.WriteAsync(matte?.Apply(pixels)??pixels).ConfigureAwait(false);
                }
                if (target.CurrentBounds().IsEmpty) break;
                int wait = haveFrame ? (int)Math.Max(1,(1d/fps-(clock.Elapsed.TotalSeconds-last))*1000-2) : 3;
                await Task.Delay(Math.Min(wait,15),stop).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally
        {
            // Flush the final frame before EOF. Cancelling a write halfway through would corrupt it.
            pipe.Dispose();
            Dispose();
        }
    }

    private int disposed;
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        session?.Dispose();
        pool?.Dispose();
        device?.Dispose();
    }

    private static IDirect3DDevice CreateDevice()
    {
        Marshal.ThrowExceptionForHR(D3D11CreateDevice(0,1,0,0x20,0,0,7,out var native,0,0));
        try
        {
            Guid iid = new("54EC77FA-1377-44E6-8C32-88FD5F44C84C");
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(native,ref iid,out var dxgi));
            try
            {
                Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi,out var inspectable));
                try { return MarshalInterface<IDirect3DDevice>.FromAbi(inspectable); }
                finally { Marshal.Release(inspectable); }
            }
            finally { Marshal.Release(dxgi); }
        }
        finally { Marshal.Release(native); }
    }

    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICaptureInterop
    {
        nint CreateForWindow(nint window,ref Guid iid);
        nint CreateForMonitor(nint monitor,ref Guid iid);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left,Top,Right,Bottom; }
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(Point location,uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd,int code,out Rect rect,int size);
    [DllImport("d3d11.dll")] private static extern int D3D11CreateDevice(nint adapter,int driver,nint software,
        uint flags,nint levels,int count,uint sdk,out nint device,nint feature,nint context);
    [DllImport("d3d11.dll")] private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgi,out nint device);
}
