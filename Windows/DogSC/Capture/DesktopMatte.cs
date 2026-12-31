using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;

namespace DogSC.Windows;

/// Replace exposed desktop pixels in the recording only. The encoder receives just the requested region.
/// The mask approximates foreground windows by their DWM bounds. It is cosmetic, not a privacy barrier.
internal sealed class DesktopMatte
{
    internal readonly record struct Surface(Rectangle Bounds,bool Taskbar=false);
    private readonly Rectangle region,display;
    private readonly byte[] wallpaper,output;
    private readonly CaptureTarget target;
    private readonly List<Surface> surfaces=[];
    private readonly StringBuilder name=new(128);
    private readonly WindowCallback enumerate;

    internal DesktopMatte(CaptureTarget target,Rectangle display,byte[] wallpaper)
    {
        region=target.Bounds;
        if(!display.Contains(region)||region.Width<1||region.Height<1||wallpaper.Length!=checked(region.Width*region.Height*4))
            throw new ArgumentException("录制区域不在所选显示器内。");
        this.display=display;
        this.wallpaper=wallpaper;
        this.target=target;
        output=new byte[wallpaper.Length];
        enumerate=Visit;
    }

    // EnumWindows is in top-to-bottom order. Consume each visible portion once so a fullscreen
    // app in front of the taskbar survives, as do menus which overlap it.
    internal static List<Rectangle> Exposed(Rectangle region,IEnumerable<Surface> windows,bool desktop,bool taskbar)
    {
        var uncovered=new List<Rectangle>{region};
        var matte=new List<Rectangle>();
        foreach(var surface in windows)
        {
            if(!desktop&&!taskbar)break;
            for(int i=uncovered.Count-1;i>=0;i--)
            {
                var cell=uncovered[i];
                var hit=Rectangle.Intersect(cell,surface.Bounds);
                if(hit.Width<=0||hit.Height<=0)continue;
                uncovered.RemoveAt(i);
                if(surface.Taskbar&&taskbar)matte.Add(hit);
                if(hit.Top>cell.Top)uncovered.Add(Rectangle.FromLTRB(cell.Left,cell.Top,cell.Right,hit.Top));
                if(hit.Bottom<cell.Bottom)uncovered.Add(Rectangle.FromLTRB(cell.Left,hit.Bottom,cell.Right,cell.Bottom));
                if(hit.Left>cell.Left)uncovered.Add(Rectangle.FromLTRB(cell.Left,hit.Top,hit.Left,hit.Bottom));
                if(hit.Right<cell.Right)uncovered.Add(Rectangle.FromLTRB(hit.Right,hit.Top,cell.Right,hit.Bottom));
            }
            if(uncovered.Count==0)break;
        }
        if(desktop)matte.AddRange(uncovered);
        return matte;
    }

    internal byte[] Apply(byte[] full)
    {
        surfaces.Clear();
        if(!EnumWindows(enumerate,0))throw new IOException("无法获取桌面窗口范围，已停止录制。");
        var bytes=Compose(full,surfaces);
        if(target.Cursor)PaintCursor();
        return bytes;
    }

    internal byte[] Compose(byte[] full,IEnumerable<Surface> windows)
    {
        int pitch=region.Width*4;
        int start=((region.Top-display.Top)*display.Width+region.Left-display.Left)*4;
        if(display==region)Buffer.BlockCopy(full,0,output,0,output.Length);
        else for(int i=0;i<region.Height;i++)Buffer.BlockCopy(full,start+display.Width*4*i,output,pitch*i,pitch);
        foreach(var r in Exposed(region,windows,target.HideDesktop,target.HideTaskbar))
        {
            int offset=(r.Top-region.Top)*pitch+(r.Left-region.Left)*4;
            if(r.Width==region.Width)Buffer.BlockCopy(wallpaper,offset,output,offset,pitch*r.Height);
            else for(int j=0;j<r.Height;j++,offset+=pitch)Buffer.BlockCopy(wallpaper,offset,output,offset,r.Width*4);
        }
        return output;
    }

    private bool Visit(nint hwnd,nint data)
    {
        if(!IsWindowVisible(hwnd)||IsIconic(hwnd)||
            (DwmGetWindowAttribute(hwnd,14,out int hidden,4)==0&&hidden!=0)||
            (GetWindowDisplayAffinity(hwnd,out uint flag)&&flag==0x11))return true;
        name.Clear();
        GetClassName(hwnd,name,name.Capacity);
        var cls=name.ToString();
        if(cls is "WorkerW" or "Progman" or "SysShadow" or "ApplicationManager_DesktopShellWindow")return true;
        bool taskbar=cls is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
        Rect rect;
        if((taskbar||DwmGetWindowAttribute(hwnd,9,out rect,16)!=0)&&!GetWindowRect(hwnd,out rect))return true;
        var bounds=Rectangle.FromLTRB(rect.Left,rect.Top,rect.Right,rect.Bottom);
        if(bounds.IntersectsWith(region))surfaces.Add(new(bounds,taskbar));
        return true;
    }

    // Only in the explicit "show without saving the track" mode. A cursor baked by WGC would
    // disappear wherever the desktop was replaced. No pointer event is saved by this code.
    private void PaintCursor()
    {
        var info=new CursorInfo{Size=Marshal.SizeOf<CursorInfo>()};
        if(!GetCursorInfo(ref info)||info.Flags!=1||info.Handle==0||!region.Contains(info.Position))return;
        var pin=GCHandle.Alloc(output,GCHandleType.Pinned);
        try
        {
            using var cursor=new System.Windows.Forms.Cursor(info.Handle);
            using var pixels=new Bitmap(region.Width,region.Height,region.Width*4,PixelFormat.Format32bppRgb,pin.AddrOfPinnedObject());
            using var g=Graphics.FromImage(pixels);
            var h=cursor.HotSpot;
            cursor.Draw(g,new Rectangle(info.Position.X-region.Left-h.X,info.Position.Y-region.Top-h.Y,
                cursor.Size.Width,cursor.Size.Height));
        }
        catch(ArgumentException) {} // The app owning the cursor may have exited.
        finally{pin.Free();}
    }

    [StructLayout(LayoutKind.Sequential)] private struct Rect {public int Left,Top,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential)] private struct CursorInfo {public int Size,Flags;public nint Handle;public Point Position;}
    private delegate bool WindowCallback(nint hwnd,nint arg);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback,nint data);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd,out Rect rect);
    [DllImport("user32.dll")] private static extern bool GetWindowDisplayAffinity(nint hwnd,out uint flags);
    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int GetClassName(nint hwnd,StringBuilder name,int max);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd,int id,out int value,int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd,int id,out Rect rect,int size);
}
