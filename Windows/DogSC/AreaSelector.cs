using System.Windows;
using Rectangle=System.Drawing.Rectangle;
using Pixel=System.Drawing.Point;

namespace DogSC.Windows;

/// <summary>All frame edges and dimensions are physical pixels. DIP conversion belongs to the overlay.</summary>
internal static class AreaSelector
{
    public const int Minimum=64;
    public static readonly double[] Ratios=[0,16d/9,1,9d/16,4d/3];
    [Flags]
    public enum Grip { New=0,Left=1,Right=2,Top=4,Bottom=8,Move=16 }
    public static Rectangle Constrain(Rectangle display,Point a,Point b)
    {
        int x=(int)Math.Ceiling(Math.Min(a.X,b.X)),y=(int)Math.Ceiling(Math.Min(a.Y,b.Y));
        int right=(int)Math.Floor(Math.Max(a.X,b.X)),bottom=(int)Math.Floor(Math.Max(a.Y,b.Y));
        if(right<=x||bottom<=y)return Rectangle.Empty;
        var clipped=Rectangle.Intersect(display,Rectangle.FromLTRB(x,y,right,bottom));
        return new Rectangle(clipped.X,clipped.Y,clipped.Width&~1,clipped.Height&~1);
    }
    public static Rectangle Move(Rectangle box,Rectangle screen,int dx,int dy)
    {
        if(box.IsEmpty)return box;
        return new(Math.Clamp(box.X+dx,screen.Left,screen.Right-box.Width),
                   Math.Clamp(box.Y+dy,screen.Top,screen.Bottom-box.Height),box.Width,box.Height);
    }
    public static Rectangle Fit(Rectangle box,Rectangle screen,int w,int h,double ratio,bool changeHeight=false)
    {
        w=Math.Clamp(w,Minimum,screen.Width);
        h=Math.Clamp(h,Minimum,screen.Height);
        if(ratio>0)
        {
            if(changeHeight)w=(int)Math.Round(h*ratio);
            int maximum=(int)Math.Min(screen.Width,screen.Height*ratio);
            w=Math.Min(maximum,Math.Max((int)Math.Ceiling(Minimum*Math.Max(1,ratio)),w));
            h=Math.Min(screen.Height,(int)Math.Round(w/ratio));
        }
        w&=~1;h&=~1;
        return Move(new(box.X+(box.Width-w)/2,box.Y+(box.Height-h)/2,w,h),screen,0,0);
    }
    public static Grip Hit(Rectangle frame,Pixel p,int pad)
    {
        if(frame.IsEmpty||!Rectangle.Inflate(frame,pad,pad).Contains(p))return Grip.New;
        var hit=Grip.New;
        if(Math.Abs(frame.Left-p.X)<=pad)hit|=Grip.Left;
        if(Math.Abs(frame.Right-p.X)<=pad)hit|=Grip.Right;
        if(Math.Abs(frame.Top-p.Y)<=pad)hit|=Grip.Top;
        if(Math.Abs(frame.Bottom-p.Y)<=pad)hit|=Grip.Bottom;
        return hit==Grip.New?Grip.Move:hit;
    }
    public static Rectangle Drag(Rectangle screen, Rectangle original,Pixel start,Pixel end,Grip grip,double ratio)
    {
        int dx=end.X-start.X,dy=end.Y-start.Y;
        if(grip==Grip.Move)return Move(original,screen,dx,dy);
        bool draw=grip==Grip.New;
        bool left=draw?dx<0:grip.HasFlag(Grip.Left),top=draw?dy<0:grip.HasFlag(Grip.Top);
        bool horizontal=draw||left||grip.HasFlag(Grip.Right),vertical=draw||top||grip.HasFlag(Grip.Bottom);
        int anchorX=draw?start.X:left?original.Right:original.Left;
        int anchorY=draw?start.Y:top?original.Bottom:original.Top;
        int cx=original.Left+original.Width/2,cy=original.Top+original.Height/2;
        int maxW=horizontal?(left?anchorX-screen.Left:screen.Right-anchorX):2*Math.Min(cx-screen.Left,screen.Right-cx);
        int maxH=vertical?(top?anchorY-screen.Top:screen.Bottom-anchorY):2*Math.Min(cy-screen.Top,screen.Bottom-cy);
        if(maxW<2 || maxH<2)return draw?Rectangle.Empty:original;
        double w=draw?Math.Abs(dx):horizontal?original.Width+(left?-dx:dx):original.Width;
        double h=draw?Math.Abs(dy):vertical?original.Height+(top?-dy:dy):original.Height;
        if(ratio>0)
        {
            w=!horizontal?h*ratio:!vertical?w:Math.Min(w,h*ratio);
            w=Math.Min(Math.Min(maxW,maxH*ratio),Math.Max(draw?0:Minimum*Math.Max(1,ratio),w));
            h=w/ratio;
        }
        int width=(int)Math.Clamp(w,draw?0:Math.Min(Minimum,maxW),maxW)&~1;
        int height=(int)Math.Clamp(h,draw?0:Math.Min(Minimum,maxH),maxH)&~1;
        if(width<=0||height<=0)return Rectangle.Empty;
        return new(horizontal?(left?anchorX-width:anchorX):cx-width/2,vertical?(top?anchorY-height:anchorY):cy-height/2,width,height);
    }
}
