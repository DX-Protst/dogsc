using SkiaSharp;

namespace DogSC.Windows;

/// <summary>One transform for canvas hit testing, paused preview, playback and each output frame.</summary>
internal sealed class SceneCamera
{
    private readonly Scene scene;
    private readonly Layout view;
    private readonly CameraPlan plan;
    private readonly CameraPlan.Run group;
    private readonly double openingEnd;
    private readonly Element[] coverage;
    private readonly double offset;
    private readonly Element[] zooms,tilts;
    internal PointerTrajectory Trajectory {get;}
    public ClickPoint[] Clicks {get;}
    public SceneCamera(Movie movie,int index)
    {
        scene=movie.Scenes[index];
        offset=movie.Start(index);
        view=movie.DisplayAt(index);
        coverage=movie.ActiveElements(offset,offset+scene.Length).Where(e=>e.Kind==ElementKind.ScreenEffect).ToArray();
        plan=CameraPlan.For(movie);group=plan.Group(index);
        openingEnd=movie.View.Opening.Enabled?movie.View.Opening.Duration:0;
        var taps=scene.Clicks().ToList();
        for(int i=index-1;i>=0&&CameraPlan.SameSource(movie.Scenes[i],movie.Scenes[i+1]);i--)
        {
            double shift=plan.Start(i)-offset;
            taps.InsertRange(0,movie.Scenes[i].Clicks().Where(c=>c.Time+shift>-.42).Select(c=>c with{Time=c.Time+shift}));
            if(shift<-.42)break;
        }
        Clicks=taps.ToArray();
        bool Near(Element e)=>e.End>=offset-.00001&&e.Start<=offset+scene.Length+.00001;
        zooms=plan.Zooms.Where(Near).ToArray();
        tilts=plan.Tilts.Where(Near).ToArray();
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
            Timing.Ease when lens?.Continuous==true=>PointerTrajectory.Ease(p,.48,0,.21,1),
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
    private static (double Enter,double Exit) Durations(Element entry)
    {
        var l=entry.Lens;
        double k=Math.Min(1,entry.Length/Math.Max(.00001,l.EaseIn+l.EaseOut));
        return (l.EaseIn*k,l.EaseOut*k);
    }
    private static double Arrival(Element cue,double t)
    {
        var enter=Durations(cue).Enter;
        return enter<=0?1:Ease((t-cue.Start)/enter,cue.Lens.Curve,cue.Lens);
    }
    private Element? Next(Element cue)
    {
        if(cue.Lens.Mode==LensMode.Pull)return null;
        var choices=cue.Kind==ElementKind.Tilt?plan.Tilts:plan.Zooms;
        return choices.LastOrDefault(n=>n!=cue&&Math.Abs(n.Start-cue.End)<.00001&&n.Lens.Mode is LensMode.Fixed or LensMode.Follow);
    }
    private Element? Previous(Element cue)
    {
        var choices=cue.Kind==ElementKind.Tilt?plan.Tilts:plan.Zooms;
        return choices.LastOrDefault(n=>n!=cue&&n.Lens.Mode!=LensMode.Pull&&Math.Abs(n.End-cue.Start)<.00001);
    }
    private double Weight(Element cue,double t)
    {
        var l=cue.Lens;
        double q=(t-cue.Start)/cue.Length;
        return l.Mode switch
        {
            LensMode.Push=>Ease(q,l.Curve,l),
            LensMode.Pull=>1-Ease(q,l.Curve,l),
            LensMode.Hold=>1,
            _ when Next(cue)!=null=>Arrival(cue,t),
            _=>Strength(cue,t)
        };
    }
    private ZoomFrame Volume(Element cue,double t,UnitRect crop,double weight)
    {
        var lens=cue.Lens;
        double x=lens.X,y=lens.Y;
        if(lens.Mode==LensMode.Follow)
        {
            if(lens.Continuous)
            {
                var target=plan.Follow(cue,crop,t);
                x=target.Focus.X;y=target.Focus.Y;
            }
            else if(plan.PointerAt(Math.Min(t,cue.End-Durations(cue).Exit)) is {} raw)
            {
                double zone=lens.Threshold/Math.Max(1,lens.Amount);
                x=raw.X-Math.Clamp(raw.X-x,-zone*crop.W,zone*crop.W);
                y=raw.Y-Math.Clamp(raw.Y-y,-zone*crop.H,zone*crop.H);
            }
        }
        double amount=Math.Max(lens.Amount,1);
        double scale=Math.Max(1,1+(amount-1)*weight),edge=.5/scale,full=.5/amount;
        double Anchor(double v)=>Math.Clamp(.5+(Math.Clamp(v,full,1-full)-.5)*amount*weight/scale,edge,1-edge);
        return new(scale,crop.X+crop.W*Anchor((x-crop.X)/crop.W),crop.Y+crop.H*Anchor((y-crop.Y)/crop.H));
    }
    private static ZoomFrame Blend(ZoomFrame a,ZoomFrame b,double p)
    {
        double q=1-p,s=a.Scale*q+b.Scale*p;
        return new(s,(a.X*a.Scale*q+b.X*b.Scale*p)/s,(a.Y*a.Scale*q+b.Y*b.Scale*p)/s);
    }
    private ZoomFrame Viewport(double t,UnitRect crop,out Element? active)
    {
        var entry=active=zooms.LastOrDefault(e=>e.Active(t));
        if(entry==null)return new(1,crop.CenterX,crop.CenterY);
        if(group.Generated.Contains(entry)&&(!view.ContinuousMotion||entry.Lens.Mode!=LensMode.Follow&&group.First==group.Last&&crop==UnitRect.Full))
            return group.Classic.At(t-group.Offset);
        double weight=Weight(entry,t);
        if(t<entry.Start+Durations(entry).Enter&&Previous(entry) is {} previous&&
            entry.Lens.Mode is LensMode.Follow or LensMode.Fixed)
        {
            var a=Volume(previous,previous.End,crop,1);
            return Blend(a,Volume(entry,t,crop,1),Arrival(entry,t));
        }
        return Volume(entry,t,crop,weight);
    }

    internal (double X,double Y) HoldPosition(Element cue,double t)
    {
        var pose=Spatial(cue,view.Decor.Crop??UnitRect.Full,Math.Clamp(t,cue.Start,cue.End));
        return (Math.Clamp(pose.X,0,1),Math.Clamp(pose.Y,0,1));
    }
    private Lens Spatial(Element tilt,UnitRect crop,double time)
    {
        var l=tilt.Lens;
        if(l.Mode!=LensMode.Follow)return l;
        var pose=plan.Follow(tilt,crop,time);
        var point=l.Continuous?pose.Focus:plan.PointerAt(time)??pose.Focus;
        var dx=(point.X-crop.CenterX)/crop.W;var dy=(point.Y-crop.CenterY)/crop.H;
        // During tracking X/Y are the on-canvas anchor. Static pitch and yaw
        // stay authored unless dynamic tilt was explicitly enabled.
        return l with {X=l.X-dx*l.Amount,Y=l.Y-dy*l.Amount,
            Pitch=l.DynamicTilt?Math.Clamp(l.Pitch+pose.Velocity.Y*18,-75,75):l.Pitch,
            Yaw=l.DynamicTilt?Math.Clamp(l.Yaw-pose.Velocity.X*18,-75,75):l.Yaw};
    }
    private static Lens MixPose(Lens a,Lens b,double q)
    {
        double Lerp(double x,double y)=>x+(y-x)*q;
        return b with {X=Lerp(a.X,b.X),Y=Lerp(a.Y,b.Y),Amount=Lerp(a.Amount,b.Amount),
            Pitch=Lerp(a.Pitch,b.Pitch),Yaw=Lerp(a.Yaw,b.Yaw),Roll=a.Roll+Math.IEEERemainder(b.Roll-a.Roll,360)*q,
            Perspective=Lerp(a.Perspective,b.Perspective)};
    }
    internal Optics Appearance(double local,Optics? monitor=null)
    {
        if(monitor!=null)return monitor;
        double t=offset+local;
        var inherited=coverage.LastOrDefault(e=>e.Active(t))?.Effects??view.Effects;
        var initial=inherited.ShotsOnly?Optics.Off:inherited;
        var zoom=zooms.LastOrDefault(e=>e.Active(t));
        var tilt=tilts.LastOrDefault(e=>e.Active(t));
        if(zoom==null&&tilt==null)return initial;
        Optics Layer(Optics baseValue,Element e)
        {
            var target=inherited.OverriddenBy(e.Lens);
            if(t<e.Start+Durations(e).Enter&&Previous(e) is {} before)
                return Optics.Blend(inherited.OverriddenBy(before.Lens),target,Arrival(e,t));
            return Optics.Blend(baseValue,target,Weight(e,t));
        }
        if(zoom==null)return Layer(initial,tilt!);
        if(tilt==null)return Layer(initial,zoom);
        return zoom.Start>tilt.Start?Layer(Layer(initial,tilt),zoom):Layer(Layer(initial,zoom),tilt);
    }
    internal SKPoint Attention(double local,Pose pose)
    {
        double t=offset+local;
        if(pose.Tilt is {Lens.Mode:LensMode.Follow,Lens.Continuous:true} cue)
        {
            var p=plan.Follow(cue,pose.Crop,t).Optical;
            return pose.Project(p.X,p.Y);
        }
        if(plan.PointerAt(t) is {} input&&pose.Crop.Contains(input.X,input.Y))
            return pose.Project(input.X,input.Y);
        if(pose.Tilt is {} move)return pose.Project(move.Lens.X,move.Lens.Y);
        return pose.Transform.MapPoint(pose.Screen.MidX,pose.Screen.MidY);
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
        var zoom=Viewport(time,crop,out var active);
        float sw=(float)(w*zoom.Scale/crop.W),sh=(float)(h*zoom.Scale/crop.H);
        float cx=(float)(.5+(Math.Clamp((zoom.X-crop.X)/crop.W,.5/zoom.Scale,1-.5/zoom.Scale)-.5));
        float cy=(float)(.5+(Math.Clamp((zoom.Y-crop.Y)/crop.H,.5/zoom.Scale,1-.5/zoom.Scale)-.5));
        var source=SKRect.Create(screen.MidX-(float)(crop.X+cx*crop.W)*sw,screen.MidY-(float)(crop.Y+cy*crop.H)*sh,sw,sh);
        var tilt=tilts.LastOrDefault(e=>e.Active(time));
        double strength=tilt==null?0:Weight(tilt,time);
        Lens? space=null;
        if(tilt!=null)
        {
            space=Spatial(tilt,crop,time);
            if(time<tilt.Start+Durations(tilt).Enter&&Previous(tilt) is {} previous)
            {
                space=MixPose(Spatial(previous,crop,previous.End),space,Arrival(tilt,time));
                strength=1;
            }
            else if(tilt.Start>=openingEnd&&space.Flight!=Flight.None&&time<tilt.Start+Durations(tilt).Enter)
            {
                double arrival=Arrival(tilt,time);
                var direction=space.Flight switch
                {
                    Flight.Left=>(-1,0),Flight.Right=>(1,0),Flight.Top=>(0,-1),_=>(0,1)
                };
                double travel=1.4*Math.Pow(1-arrival,2);
                space=MixPose(new(Amount:.81),space,arrival) with
                {
                    X=.5+(space.X-.5)*arrival+direction.Item1*travel,
                    Y=.5+(space.Y-.5)*arrival+direction.Item2*travel
                };
                strength=1;
            }
        }
        var m=Transform(width,height,decor,space,strength);
        if(tilt==null&&active!=null)
        {
            tilt=active;
            strength=Math.Clamp((zoom.Scale-1)/Math.Max(.001,active.Lens.Amount-1),0,1);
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
