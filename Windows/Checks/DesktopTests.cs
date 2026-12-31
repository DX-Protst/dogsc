using System.Drawing;
using System.Text.Json;
using SkiaSharp;

namespace DogSC.Windows;

internal static class DesktopTests
{
    public static void Run()
    {
        static void Check(bool ok,string label){if(!ok)throw new Exception("Desktop: "+label);}
        var p=new Preferences{Starred="隐藏",Presets=[new("隐藏",new Layout{Pointer=new(Visible:false)},new())]};
        Check(!p.ShowPointer&&p.CollectPointer,"inherit the starred preset");
        p.ShowPointer=true;
        Check(p.PointerOverride==true&&JsonSerializer.Deserialize<Preferences>(JsonSerializer.Serialize(p))!.ShowPointer,
            "explicit override survives restart");
        p.ShowPointer=false;p.Starred="";
        Check(p.PointerOverride==null&&p.ShowPointer,"return to inherited preference");
        Check(!JsonSerializer.Deserialize<Preferences>("""{"ShowPointer":false}""")!.ShowPointer,"previous profile");
        var monitor=new Rectangle(-80,-14,80,70);
        var region=new Rectangle(-72,-8,62,60);
        var all=new Rectangle(-80,-14,160,100);
        var display=new CaptureTarget(region,Cursor:false,HideDesktop:true);
        Check(display.MaskDesktop&&!(display with{Window=123}).MaskDesktop&&!(display with{Camera="test"}).MaskDesktop,
            "mask only desktops or regions");
        using var b=new SKBitmap(7,4);
        using(var c=new SKCanvas(b)){c.Clear(SKColors.Orange);using var paint=new SKPaint{Color=SKColors.SkyBlue};c.DrawRect(1,0,4,2,paint);}
        using var wallpaper=SKImage.FromBitmap(b);
        foreach(var mode in Enum.GetValues<DesktopWallpaper.Position>())
        {
            var full=DesktopWallpaper.Render(wallpaper,SKColors.DarkGreen,mode,monitor,all,monitor);
            var part=DesktopWallpaper.Render(wallpaper,SKColors.DarkGreen,mode,monitor,all,region);
            for(int y=0;y<region.Height;y++)for(int x=0;x<region.Width;x++)for(int h=0;h<4;h++)
                Check(Math.Abs(part[(y*region.Width+x)*4+h]-full[((y+6)*monitor.Width+x+8)*4+h])<=3,"crop consistency "+mode);
        }
        var random=new Random(347);
        byte[] pixels=new byte[monitor.Width*monitor.Height*4], background=new byte[region.Width*region.Height*4];
        random.NextBytes(pixels); random.NextBytes(background);
        var original=pixels.ToArray();
        for(int i=1;i<=3;i++)
        {
            var target=display with {HideDesktop=(i&1)!=0,HideTaskbar=(i&2)!=0};
            var matte=new DesktopMatte(target,monitor,background);
            for(int j=0;j<50;j++)
            {
                var surfaces=new List<DesktopMatte.Surface>();
                for(int k=0;k<j%13;k++)
                    surfaces.Add(new(new(random.Next(-90,30),random.Next(-30,80),random.Next(1,52),random.Next(1,56))));
                surfaces.Insert(j%(surfaces.Count+1),new(new(-80,45,80,11),true));
                var result=matte.Compose(pixels,surfaces);
                Check(result.Length==background.Length,"region only");
                for(int y=region.Top;y<region.Bottom;y++)for(int x=region.Left;x<region.Right;x++)
                {
                    bool mask=target.HideDesktop;
                    foreach(var s in surfaces)if(s.Bounds.Contains(x,y)){mask=s.Taskbar&&target.HideTaskbar;break;}
                    int src=((y-monitor.Top)*monitor.Width+x-monitor.Left)*4;
                    int dst=((y-region.Top)*region.Width+x-region.Left)*4;
                    Check(result.AsSpan(dst,4).SequenceEqual(mask?background.AsSpan(dst,4):original.AsSpan(src,4)),"z order");
                }
            }
        }
        Check(original.SequenceEqual(pixels),"capture buffer untouched");
        Console.WriteLine("PASS desktop and taskbar masks, 150 synthetic z-order cases, 6 wallpaper modes, negative monitor origin, inherited pointer");
    }
}
