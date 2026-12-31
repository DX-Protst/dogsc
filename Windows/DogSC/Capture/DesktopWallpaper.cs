using System.Drawing;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace DogSC.Windows;

/// Read the wallpaper for the selected monitor once per take. No shell setting is changed.
internal static class DesktopWallpaper
{
    internal enum Position { Center, Tile, Stretch, Fit, Fill, Span }
    internal static byte[] Read(Rectangle display,Rectangle region)
    {
        var color=GetSysColor(1);
        var mode=Position.Fill;
        string? path=null;
        IWallpaper? desktop=null;
        try
        {
            var t=Type.GetTypeFromCLSID(new("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD"),true)!;
            desktop=(IWallpaper)Activator.CreateInstance(t)!;
            color=desktop.GetBackgroundColor();
            mode=desktop.GetPosition();
            uint count=desktop.GetMonitorDevicePathCount();
            for(uint i=0;i<count;i++)
            {
                var id=desktop.GetMonitorDevicePathAt(i);
                var r=desktop.GetMonitorRect(id);
                if(Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom)!=display)continue;
                path=desktop.GetWallpaper(id);
                break;
            }
        }
        catch(Exception e) when(e is COMException or InvalidCastException or TypeLoadException) {}
        finally { if(desktop!=null)Marshal.ReleaseComObject(desktop); }
        using var image=Decode(path);
        return Render(image,new((byte)color,(byte)(color>>8),(byte)(color>>16)),mode,display,
            System.Windows.Forms.SystemInformation.VirtualScreen,region);
    }

    private static SKImage? Decode(string? path)
    {
        if(string.IsNullOrWhiteSpace(path)||!Path.IsPathFullyQualified(path)||path.StartsWith(@"\\",StringComparison.Ordinal))return null;
        try
        {
            if(new FileInfo(path).Length>128L<<20)return null;
            using var data=SKData.Create(path);
            using var decoder=data==null?null:SKCodec.Create(data);
            if(decoder==null||(long)decoder.Info.Width*decoder.Info.Height>100_000_000)return null;
            return SKImage.FromEncodedData(data);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException){return null;}
    }

    internal static byte[] Render(SKImage? wallpaper,SKColor color,Position mode,Rectangle monitor,Rectangle desktop,Rectangle region)
    {
        using var bitmap=new SKBitmap(region.Width,region.Height,SKColorType.Bgra8888,SKAlphaType.Opaque);
        using var canvas=new SKCanvas(bitmap);
        canvas.Clear(color);
        if(wallpaper!=null)
        {
            var container=mode==Position.Span?desktop:monitor;
            canvas.Translate(container.Left-region.Left,container.Top-region.Top);
            float w=container.Width,h=container.Height,iw=wallpaper.Width,ih=wallpaper.Height;
            if(mode==Position.Tile)
            {
                using var shader=wallpaper.ToShader(SKShaderTileMode.Repeat,SKShaderTileMode.Repeat);
                using var paint=new SKPaint{Shader=shader};
                canvas.DrawPaint(paint);
            }
            else
            {
                float scale=mode switch {Position.Center=>1,Position.Fit=>Math.Min(w/iw,h/ih),_=>Math.Max(w/iw,h/ih)};
                float dw=mode==Position.Stretch?w:iw*scale,dh=mode==Position.Stretch?h:ih*scale;
                canvas.DrawImage(wallpaper,SKRect.Create((w-dw)/2,(h-dh)/2,dw,dh),new SKSamplingOptions(SKFilterMode.Linear));
            }
        }
        canvas.Flush();
        return bitmap.Bytes;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left,Top,Right,Bottom; }
    [DllImport("user32.dll")] private static extern uint GetSysColor(int index);
    // IDesktopWallpaper methods in Windows SDK ShObjIdl_core.h order.
    [ComImport,Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWallpaper
    {
        void ReservedSetWallpaper();
        [return:MarshalAs(UnmanagedType.LPWStr)] string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)]string id);
        [return:MarshalAs(UnmanagedType.LPWStr)] string GetMonitorDevicePathAt(uint index);
        uint GetMonitorDevicePathCount();
        Rect GetMonitorRect([MarshalAs(UnmanagedType.LPWStr)]string id);
        void ReservedSetBackgroundColor();
        uint GetBackgroundColor();
        void ReservedSetPosition();
        Position GetPosition();
    }
}
