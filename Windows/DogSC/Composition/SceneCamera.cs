using SkiaSharp;

namespace DogSC.Windows;

/// <summary>One transform for canvas hit testing, paused preview, playback and each output frame.</summary>
internal sealed class SceneCamera
{
    private readonly Scene scene;
    private readonly Layout view;
    private readonly ZoomPlan auto;
    private readonly double offset;
    private readonly Element[] zooms,tilts;
    internal PointerTrajectory Trajectory {get;}
    public ClickPoint[] Clicks {get;}
    public SceneCamera(Movie movie,int index)
    {
        scene=movie.Scenes[index];
        offset=movie.Start(index);
        view=movie.DisplayAt(index);
        Clicks=scene.Clicks();
        auto=scene.Plan(view.Zoom);
        var elements=movie.ActiveElements(offset,offset+scene.Length).ToArray();
        zooms=elements.Where(x=>x.Lane==Lane.Zoom).ToArray();
        tilts=elements.Where(x=>x.Lane==Lane.Tilt).ToArray();
        Trajectory=new(scene.Source.Input?.Pointer??[]);
    }

    public static double Ease(double p,Timing curve,Lens? lens=null)
    {
        if(p is <=0 or >=1)return Math.Clamp(p,0,1);
        return curve switch
        {
            Timing.Linear=>p, Timing.Slow=>PointerTrajectory.Ease(p,.65,0,.35,1),
            Timing.Quick=>PointerTrajectory.Ease(p,.16,1,.3,1),
            Timing.Spring=>ZoomPlan.Spring(p),
            Timing.Custom when lens!=null=>PointerTrajectory.Ease(p,lens.X1,lens.Y1,lens.X2,lens.Y2),
            _=>PointerTrajectory.Ease(p,.35,0,.16,1)
        };
    }
    public static double Strength(Element cue,double t)
    {
        if(!cue.Active(t))return 0;
        var lens=cue.Lens;
        double factor=Math.Min(1,cue.Length/Math.Max(.0001,lens.EaseIn+lens.EaseOut));
        double enter=lens.EaseIn*factor,exit=lens.EaseOut*factor;
        if(t-cue.Start<enter)return Ease((t-cue.Start)/enter,lens.Curve,lens);
        if(cue.End-t<exit)return 1-Ease(1-(cue.End-t)/exit,lens.Curve,lens);
        return 1;
    }
    private ZoomFrame Viewport(double local,double source)
    {
        double t=offset+local;
        var entry=zooms.LastOrDefault(e=>e.Active(t));
        if(entry==null)return auto.At(local);
        var lens=entry.Lens;
        double q=(t-entry.Start)/entry.Length;
        double strength=lens.Mode switch
        {
            LensMode.Push=>Ease(q,lens.Curve,lens),
            LensMode.Pull=>1-Ease(q,lens.Curve,lens),
            LensMode.Hold=>1,_=>Strength(entry,t)
        };
        double x=lens.X,y=lens.Y;
        if(lens.Mode==LensMode.Follow&&Trajectory.At(source,view.Pointer.Motion) is {} focus)
        {
            double sum=1;x=focus.X;y=focus.Y;
            // Finite support ensures the same focus on random seeks and after a split.
            for(int i=-8;i<=8;i++)
            {
                if(i==0||Trajectory.At(source+i*.06*lens.Stability,view.Pointer.Motion) is not {} p)continue;
                double w=1-Math.Abs(i)/9d;
                x+=p.X*w;y+=p.Y*w;sum+=w;
            }
            x/=sum;y/=sum;
            double zone=lens.Threshold/Math.Max(1,lens.Amount);
            double Aim(double origin,double v)
            {
                double d=v-origin;
                if(lens.Continuous)return v-Math.Clamp(d,-zone,zone)*.38;
                return origin+Math.Sign(d)*Math.Max(0,Math.Abs(d)-zone);
            }
            x=Aim(lens.X,x);y=Aim(lens.Y,y);
        }
        double amount=Math.Max(lens.Amount,1);
        double scale=Math.Max(1,1+(amount-1)*strength),edge=.5/scale,full=.5/amount;
        double Anchor(double v)=>Math.Clamp(.5+(Math.Clamp(v,full,1-full)-.5)*amount*strength/scale,edge,1-edge);
        return new(scale,Anchor(x),Anchor(y));
    }

    internal readonly record struct Pose(SKRect Screen,SKRect Frame,SKRect Source,SKMatrix Transform,Element? Tilt,
        double Amount,ZoomFrame Zoom,UnitRect Crop)
    {
        internal SKPoint Project(double x,double y)=>Transform.MapPoint(Source.Left+Source.Width*(float)x,Source.Top+Source.Height*(float)y);
        internal SKPoint? Unproject(float x,float y)
        {
            if(!Transform.TryInvert(out var inverse))return null;
            var p=inverse.MapPoint(x,y);
            if(!Screen.Contains(p))return null;
            return new(Math.Clamp((p.X-Source.Left)/Source.Width,0,1),Math.Clamp((p.Y-Source.Top)/Source.Height,0,1));
        }
    }

    public Pose At(double local,float width,float height)
    {
        double time=offset+local;
        var clip=scene.Source.Video;
        var decor=view.Decor;
        var zoom=Viewport(local,scene.Edit.FreezeAt??scene.Edit.ToSource(local));
        var crop=decor.Crop??UnitRect.Full;
        float unit=Math.Min(width,height)/1080;
        float top=decor.Frame switch {Mockup.Mac=>32,Mockup.Windows=>38,Mockup.Browser=>68,
            Mockup.Phone=>22,Mockup.Tablet=>26,Mockup.Display=>20,_=>0};
        float bottom=decor.Frame switch {Mockup.Phone=>22,Mockup.Tablet=>26,Mockup.Display=>48,_=>0};
        float rim=decor.Frame switch {Mockup.Phone=>22,Mockup.Tablet=>26,Mockup.Display=>20,_=>0};
        float maxW=width*(float)(1-2*view.Inset),maxH=height*(float)(1-2*view.Inset);
        bool device=decor.Frame is Mockup.Phone or Mockup.Tablet or Mockup.Display;
        float bar=Math.Min(unit*(float)(device?decor.Bezel:decor.Toolbar),Math.Min(maxH/(top+bottom+1),maxW/(rim*2+1))*.8f);
        top*=bar;bottom*=bar;rim*=bar;
        float w=maxW-rim*2,h=maxH-top-bottom;
        if(decor.Frame is Mockup.Mac or Mockup.Windows or Mockup.Browser)
            h=Math.Min(maxH,height-top);
        float sourceW=(float)(clip.Width*crop.W),sourceH=(float)(clip.Height*crop.H);
        if(decor.Orientation!=0&&decor.Frame is Mockup.Phone or Mockup.Tablet)
        {
            float aspect=decor.Frame==Mockup.Phone?19.5f/9f:4f/3;
            if(decor.Orientation==1)aspect=1/aspect;
            w=Math.Min(w,h*aspect);h=w/aspect;
            float fit=Math.Max(w/sourceW,h/sourceH);
            crop=new(crop.CenterX-w/fit/clip.Width/2,crop.CenterY-h/fit/clip.Height/2,w/fit/clip.Width,h/fit/clip.Height);
        }
        else if(decor.Fit==FrameFit.Fit)
        {
            float fit=Math.Min(w/sourceW,h/sourceH);w=fit*sourceW;h=fit*sourceH;
        }
        else if(decor.Fit==FrameFit.Fill)
        {
            float f=Math.Max(w/sourceW,h/sourceH);
            crop=new(crop.CenterX-w/f/clip.Width/2,crop.CenterY-h/f/clip.Height/2,w/f/clip.Width,h/f/clip.Height);
        }
        var screen=SKRect.Create((width-w)/2,(height-h+top-bottom)/2,w,h);
        var frame=new SKRect(screen.Left-rim,screen.Top-top,screen.Right+rim,screen.Bottom+bottom);
        float sw=(float)(w*zoom.Scale/crop.W),sh=(float)(h*zoom.Scale/crop.H);
        float cx=(float)(.5+(Math.Clamp((zoom.X-crop.X)/crop.W,.5/zoom.Scale,1-.5/zoom.Scale)-.5));
        float cy=(float)(.5+(Math.Clamp((zoom.Y-crop.Y)/crop.H,.5/zoom.Scale,1-.5/zoom.Scale)-.5));
        var source=SKRect.Create(screen.MidX-(float)(crop.X+cx*crop.W)*sw,screen.MidY-(float)(crop.Y+cy*crop.H)*sh,sw,sh);
        var tilt=tilts.LastOrDefault(e=>e.Active(time));
        double strength=tilt==null?0:Strength(tilt,time);
        var m=Transform(width,height,decor,tilt?.Lens,strength);
        if(tilt==null&&zooms.LastOrDefault(z=>z.Active(time)) is {} target)
        {
            tilt=target;
            strength=Math.Clamp((zoom.Scale-1)/Math.Max(.001,target.Lens.Amount-1),0,1);
        }
        return new(screen,frame,source,m,tilt,strength,zoom,crop);
    }

    // Project a plane rotated X, Y, Z onto a pinhole camera. The denominator is bounded
    // at every corner so the card never flips across the observer at steep settings.
    private static SKMatrix Transform(double w,double h,Decoration d,Lens? lens,double k)
    {
        if(lens==null&&d.X==.5&&d.Y==.5&&d.Tilt==0&&d.Scale==1)return SKMatrix.Identity;
        const double deg=Math.PI/180;
        double x=deg*k*(lens?.Pitch??0),y=deg*k*(lens?.Yaw??0),z=deg*(d.Tilt+k*(lens?.Roll??0));
        double tx=w*(d.X+k*((lens?.X??.5)-.5)),ty=h*(d.Y+k*((lens?.Y??.5)-.5));
        double sc=d.Scale*(1+k*((lens?.Amount??1)-1));
        double ax=Math.Sin(x),bx=Math.Cos(x),ay=Math.Sin(y),by=Math.Cos(y),az=Math.Sin(z),bz=Math.Cos(z);
        double p=(lens?.Perspective??0)/Math.Max(w,h),u=ay*p,v=-ax*by*p;
        double norm=Math.Max(1,(Math.Abs(u*w)+Math.Abs(v*h))/1.65);
        u/=norm;v/=norm;
        double a=sc*by*bz+tx*u,b=sc*(bz*ay*ax-az*bx)+tx*v;
        double c=sc*by*az+ty*u,e=sc*(az*ay*ax+bz*bx)+ty*v;
        return new((float)a,(float)b,(float)(tx-a*w/2-b*h/2),(float)c,(float)e,(float)(ty-c*w/2-e*h/2),
            (float)u,(float)v,(float)(1-u*w/2-v*h/2));
    }
}
