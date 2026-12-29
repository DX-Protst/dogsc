using SkiaSharp;

namespace DogSC.Windows;

internal sealed partial class FrameComposer
{
    private void Shadow(SKCanvas c,SKRect box,float r,double strength)
    {
        float y=unit*16*(float)strength;
        box.Offset(0,y);
        using var blur=SKMaskFilter.CreateBlur(SKBlurStyle.Normal,unit*(float)(12+30*strength));
        using var paint=Paint(Color("040817",.54*strength));
        paint.MaskFilter=blur;
        c.DrawRoundRect(box,r,r,paint);
    }
    internal static SKRect Cover(SKRect box,int width,int height,double zoom=1,double x=.5,double y=.5)
    {
        float s=(float)(zoom*Math.Max(box.Width/width,box.Height/height));
        float w=width*s,h=height*s;
        return SKRect.Create(Math.Clamp(box.MidX-w*(float)x,Math.Min(box.Left,box.Right-w),box.Left),
            Math.Clamp(box.MidY-h*(float)y,Math.Min(box.Top,box.Bottom-h),box.Top),w,h);
    }
    private void Background(SKCanvas canvas,SKImage? source,double time)
    {
        var d=view.Decor;var start=Color(view.Background);var end=Color(d.End);var accent=Color(d.Third);
        if(d.Kind==Backdrop.Solid){canvas.Clear(start);return;}
        if(background!=null){canvas.DrawImage(background,0,0);return;}
        bool dynamic=d.Kind is Backdrop.Fluid or Backdrop.Waves or Backdrop.Blur;
        using var surface=dynamic?null:SKSurface.Create(new SKImageInfo(Width,Height));
        var c=surface?.Canvas??canvas;
        c.Clear(start);
        using var paint=Paint(SKColors.White);
        if(d.Kind is Backdrop.Picture or Backdrop.Blur)
        {
            var image=d.Kind==Backdrop.Picture&&d.Picture!=null?Photo(d.Picture):source;
            if(image!=null)
            {
                float sigma=(float)((d.Kind==Backdrop.Blur?.25:0)+d.Blur)*unit*50;
                using var blur=sigma>.5?SKImageFilter.CreateBlur(sigma,sigma,SKShaderTileMode.Clamp):null;
                paint.ImageFilter=blur;
                c.DrawImage(image,Cover(full,image.Width,image.Height,1+sigma/Math.Min(Width,Height)*2),Linear,paint);
                paint.ImageFilter=null;
            }
        }
        else if(d.Kind is Backdrop.Grid or Backdrop.Lines or Backdrop.Dots or Backdrop.Checker)
        {
            float step=Math.Max(3,(float)d.PatternSize*unit);
            float diagonal=MathF.Sqrt(Width*Width+Height*Height);
            c.Save();c.Translate(Width/2f,Height/2f);
            c.RotateDegrees((float)d.Angle);
            paint.Color=end.WithAlpha(Alpha(d.Intensity));
            int n=(int)Math.Ceiling(diagonal/step/2);
            if(d.Kind is Backdrop.Dots or Backdrop.Checker)
            {
                using var shape=new SKPath();
                for(int i=-n;i<=n;i++)for(int j=-n;j<=n;j++)
                {
                    if(d.Kind==Backdrop.Dots)shape.AddCircle(i*step,j*step,Math.Max(.8f,step/22));
                    else if((i+j)%2==0)shape.AddRect(SKRect.Create(i*step,j*step,step,step));
                    if(shape.PointCount>50000){c.DrawPath(shape,paint);shape.Rewind();}
                }
                c.DrawPath(shape,paint);
            }
            else
            {
                paint.StrokeWidth=Math.Max(.65f,unit*1.25f);
                for(int i=-n;i<=n;i++)
                {
                    c.DrawLine(i*step,-diagonal,i*step,diagonal,paint);
                    if(d.Kind==Backdrop.Grid)c.DrawLine(-diagonal,i*step,diagonal,i*step,paint);
                }
            }
            c.Restore();
        }
        else
        {
            float angle=(float)d.Angle*MathF.PI/180;
            float dx=MathF.Cos(angle),dy=MathF.Sin(angle);
            float radius=(Math.Abs(dx)*Width+Math.Abs(dy)*Height)/2;
            bool aurora=d.Kind==Backdrop.Fluid;
            using var gradient=SKShader.CreateLinearGradient(new(full.MidX-dx*radius,full.MidY-dy*radius),
                new(full.MidX+dx*radius,full.MidY+dy*radius),[start,aurora?
                    new SKColor((byte)(start.Red*.6),(byte)(start.Green*.35),(byte)(start.Blue*.38)):end],SKShaderTileMode.Clamp);
            paint.Shader=gradient;c.DrawRect(full,paint);paint.Shader=null;
            if(d.Kind==Backdrop.Fluid)
            {
                // Match the phase offsets and short-edge radii of SharedFrameBackgroundRenderer.
                // Core Image's origin is the lower left. Skia's canvas starts at the upper left.
                (double vx,double vy,float radius,SKColor color,double opacity)[] phases=[
                    (.19,.27,.56f,end,.82),(.14,.22,.42f,accent,.62),(.11,.17,.32f,Color("E6F7FF"),.70)];
                for(int i=0;i<phases.Length;i++)
                {
                    var (vx,vy,size,color,opacity)=phases[i];
                    double shift=i*2.18;
                    var center=new SKPoint(Width*(.5f+.36f*(float)Math.Cos(time*vx+shift)),Height*(.5f-.34f*(float)Math.Sin(time*vy+shift*.73)));
                    var stops=new SKColor[17];
                    for(int j=0;j<stops.Length;j++)stops[j]=color.WithAlpha(j==16?(byte)0:Alpha(opacity*d.Intensity*Math.Exp(-j*j/50d)));
                    using var glow=SKShader.CreateRadialGradient(center,Math.Min(Width,Height)*size*1.55f*(float)(d.PatternSize/40),
                        stops,SKShaderTileMode.Clamp);
                    paint.Shader=glow;c.DrawRect(full,paint);paint.Shader=null;
                }
            }
            if(d.Kind is Backdrop.Wallpaper or Backdrop.Waves)
            {
                for(int i=0;i<8;i++)
                {
                    using var curve=new SKPath();
                    float y=Height*(.09f+.13f*i);
                    float delta=Height*.33f*(float)Math.Cos(i*.77+time*.32);
                    curve.MoveTo(0,y);curve.CubicTo(Width*.24f,y+delta,Width*.68f,y-delta,Width,y-Height*.15f);
                    curve.LineTo(Width,Height);curve.LineTo(0,Height);curve.Close();
                    paint.Color=(i%2==0?accent:start).WithAlpha(Alpha(d.Intensity*.48));
                    c.DrawPath(curve,paint);
                }
            }
        }
        if(surface!=null)
        {
            background=surface.Snapshot();canvas.DrawImage(background,0,0);
        }
    }

    private void Mock(SKCanvas c,SceneCamera.Pose pose,float r)
    {
        var d=view.Decor;var outer=pose.Frame;var area=pose.Screen;
        float bar=area.Top-outer.Top;
        bool device=d.Frame is Mockup.Phone or Mockup.Tablet or Mockup.Display;
        float radius=device&&d.Frame!=Mockup.Display?r+bar:r;
        if(d.Outside!=null)radius=(float)d.Outside*unit;
        using var panel=Paint(device?Color(d.Dark?"111214":"292B30"):Color(d.Dark?"2C2D33":"F5F6F8"));
        c.DrawRoundRect(outer,radius,radius,panel);
        using var edge=Paint(Color(d.Dark?"FFFFFF":"000000",.25),Math.Max(.5f,unit));
        c.DrawRoundRect(outer,radius,radius,edge);
        if(device)
        {
            if(d.Frame==Mockup.Display)
            {
                panel.Color=Color("CCCCD0");
                c.DrawRoundRect(outer.MidX-unit*70,outer.Bottom-unit*2,unit*140,unit*48,unit*2,unit*2,panel);
                c.DrawRoundRect(outer.MidX-unit*104,outer.Bottom+unit*43,unit*208,unit*7,unit*4,unit*4,panel);
            }
            return;
        }
        c.Save();
        c.ClipRect(new(outer.Left,outer.Top,outer.Right,area.Top));
        float u=bar/(d.Frame==Mockup.Browser?68:32),y=outer.Top+16*u;
        if(d.Frame is Mockup.Browser or Mockup.Mac)
        {
            int j=0;
            foreach(var hex in new[]{"FF6058","FFBD44","28C841"})
            {
                panel.Color=Color(hex);
                c.DrawCircle(outer.Left+(19+j++*17)*u,y,5.7f*u,panel);
            }
        }
        if(d.Frame==Mockup.Browser&&outer.Width>140*u)
        {
            panel.Color=Color(d.Dark?"17191E":"E2E5EA");
            float yy=outer.Top+46*u;
            c.DrawRoundRect(outer.Left+79*u,yy-13*u,outer.Width-101*u,26*u,13*u,13*u,panel);
            using var nav=Paint(Color(d.Dark?"B3BAC8":"70747A"),1.7f*u);
            foreach(int dir in new[]{-1,1})
            {
                float x=outer.Left+(36+dir*15)*u;
                c.DrawLine(x-4*u*dir,yy-6*u,x+2*u*dir,yy,nav);
                c.DrawLine(x-4*u*dir,yy+6*u,x+2*u*dir,yy,nav);
            }
            using var font=Font("Segoe UI",15*u,false);
            panel.Color=nav.Color;
            c.DrawText(d.Url,outer.Left+96*u,yy+5*u,SKTextAlign.Left,font,panel);
        }
        if(!string.IsNullOrWhiteSpace(d.Title)&&outer.Width>200*u)
        {
            using var font=Font("Microsoft YaHei UI",14*u,true);
            panel.Color=Color(d.Dark?"EEEEEE":"41454E");
            c.Save();c.ClipRect(new(outer.Left+75*u,outer.Top,outer.Right+(-105)*u,area.Top));
            c.DrawText(d.Title,outer.MidX,y+5*u,SKTextAlign.Center,font,panel);c.Restore();
        }
        if(d.Frame==Mockup.Windows)
        {
            using var button=Paint(Color(d.Dark?"FFFFFF":"36404E"),1.1f*u);
            float x=outer.Right-u*19;
            c.DrawLine(x-4*u,y-4*u,x+4*u,y+4*u,button);c.DrawLine(x-4*u,y+4*u,x+4*u,y-4*u,button);
            c.DrawRect(x-41*u,y-4*u,8*u,8*u,button);c.DrawLine(x-80*u,y,x-71*u,y,button);
        }
        c.Restore();
    }

    internal SKRect CameraBox(SKImage image,SceneCamera.Pose pose)
    {
        var p=view.Pip;
        float margin=.04f*Math.Min(Width,Height);
        float w=(float)(view.CameraWidth*Width*(1+(p.ScaleOnZoom-1)*Math.Clamp(pose.Zoom.Scale-1,0,1)));
        float h=p.Shape is Shape.Circle or Shape.Squircle?w:w*image.Height/image.Width;
        if(h>Height*.88){w*=Height*.88f/h;h=Height*.88f;}
        bool left=view.CameraCorner is Corner.TopLeft or Corner.BottomLeft,top=view.CameraCorner is Corner.TopLeft or Corner.TopRight;
        if(p.Follow&&pose.Zoom.Scale>1){left=pose.Zoom.X>.5;top=pose.Zoom.Y>.5;}
        return SKRect.Create(p.X!=null?(float)p.X*Width-w/2:left?margin:Width-w-margin,
            p.Y!=null?(float)p.Y*Height-h/2:top?margin:Height-h-margin,w,h);
    }
    private void Camera(SKCanvas c,SKImage image,SceneCamera.Pose pose)
    {
        var p=view.Pip;
        if(p.Opacity<=0)return;
        var box=CameraBox(image,pose);
        float r=p.Shape switch{ Shape.Circle=>box.Width/2,Shape.Squircle=>box.Width*.27f,
            Shape.Rounded=>unit*(float)p.Radius,_=>0};
        using var blend=Paint(SKColors.White.WithAlpha(Alpha(p.Opacity)));
        if(p.Opacity<1)c.SaveLayer(blend);else c.Save();
        if(p.Shadow>0)Shadow(c,box,r,p.Shadow);
        if(p.Border>0)
        {
            float rim=unit*(float)p.Border;
            var frame=box;frame.Inflate(rim,rim);
            using var pen=Paint(Color(p.Edge));
            c.DrawRoundRect(frame,r+rim,r+rim,pen);
        }
        using var shape=new SKRoundRect(box,r,r);
        c.ClipRoundRect(shape,SKClipOperation.Intersect,true);
        if(view.Mirror){c.Translate(2*box.MidX,0);c.Scale(-1,1);}
        float lift=(float)(p.Brightness*.24+p.Beauty*.045);
        using var tone=SKColorFilter.CreateColorMatrix([1,0,0,0,lift,0,1,0,0,lift,0,0,1,0,lift,0,0,0,1,0]);
        using var paint=new SKPaint{ColorFilter=lift==0?null:tone};
        var dest=Cover(box,image.Width,image.Height,p.Zoom,p.FocusX,p.FocusY);
        c.DrawImage(image,dest,Linear,paint);
        if(p.Beauty>0)
        {
            using var blur=SKImageFilter.CreateBlur(unit*3,unit*3,SKShaderTileMode.Clamp);
            paint.Color=SKColors.White.WithAlpha(Alpha(p.Beauty*.45));paint.ImageFilter=blur;
            c.DrawImage(image,dest,Linear,paint);
        }
        c.Restore();
    }
}
