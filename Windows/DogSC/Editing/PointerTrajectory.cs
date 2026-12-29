namespace DogSC.Windows;

/// <summary>Indexed port of PointerGlide. Only retime complete, aimed traversals.
/// Dragging, drawing, role changes and click positions are never retimed independently.</summary>
internal sealed class PointerTrajectory
{
    private readonly record struct Stroke(int Start,int End,double Bend);
    private readonly List<Stroke> strokes=[];
    private readonly PointerFrame[] frames;
    internal PointerTrajectory(PointerFrame[] source)
    {
        frames=source;
        int start=0;
        for(int i=1;i<source.Length;i++)
        {
            var a=source[i-1];var b=source[i];
            double dt=b.Time-a.Time;
            bool hold=a.X==b.X&&a.Y==b.Y&&dt>=.045;
            bool skip=dt<=0 || dt>.12 || hold || a.Down || b.Down && !b.Click || a.Role==PointerRole.Hidden || b.Role==PointerRole.Hidden;
            if(!skip&&!b.Click&&a.Role==b.Role&&i<source.Length-1)continue;
            Fit(start,skip?i-1:i);
            start=i;
        }
    }
    private void Fit(int start,int end)
    {
        if(end-start<2)return;
        var a=frames[start];var b=frames[end];
        double dx=b.X-a.X,dy=b.Y-a.Y,d=dx*dx+dy*dy;
        if(a.Click||b.Time-a.Time is <.18 or >1.6||d<.14*.14)return;
        if(!b.Click&&end+1<frames.Length)
        {
            var after=frames[end+1];
            if(after.Time-b.Time<=.12&&(!after.Click||Math.Pow(after.X-b.X,2)+Math.Pow(after.Y-b.Y,2)>=.012*.012))return;
        }
        double far=0,n=0,denom=0;
        for(int i=start+1;i<end;i++)
        {
            double x=frames[i].X-a.X,y=frames[i].Y-a.Y;
            double u=(x*dx+y*dy)/d,v=(y*dx-x*dy)/d;
            if(u<far-.055||u>1.055||Math.Abs(v)>.18)return;
            far=Math.Max(far,u);
            double w=4*u*(1-u);
            n+=v*w;denom+=w*w;
        }
        strokes.Add(new(start,end,Math.Clamp(n/Math.Max(.001,denom),-.1,.1)));
    }

    internal readonly record struct Pose(double X,double Y,double Roll,PointerRole Role,double Still,bool Down);
    internal Pose? At(double seconds,PointerMotion motion=PointerMotion.Smooth)
    {
        int lo=0,hi=frames.Length;
        while(lo<hi)
        {
            int mid=(lo+hi)/2;
            if(frames[mid].Time<=seconds)lo=mid+1;else hi=mid;
        }
        int index=lo-1;
        if(index<0||frames[index].Role==PointerRole.Hidden)return null;
        var pt=frames[index];
        double x=pt.X,y=pt.Y,roll=0;
        if(index+1<frames.Length)
        {
            var next=frames[index+1];
            if(next.Time-pt.Time<=.12 && next.Role!=PointerRole.Hidden)
            {
                double k=(seconds-pt.Time)/(next.Time-pt.Time);
                x+=(next.X-x)*k;y+=(next.Y-y)*k;
            }
            if(motion!=PointerMotion.None)
            {
                lo=0;hi=strokes.Count;
                while(lo<hi)
                {
                    int mid=(lo+hi)/2;
                    if(strokes[mid].End<=index)lo=mid+1;else hi=mid;
                }
                if(lo<strokes.Count&&strokes[lo].Start<=index)
                {
                    var stroke=strokes[lo];
                    var a=frames[stroke.Start];var b=frames[stroke.End];
                    double dx=b.X-a.X,dy=b.Y-a.Y,d=Math.Sqrt(dx*dx+dy*dy);
                    double k=Ease((seconds-a.Time)/(b.Time-a.Time),d>.2?.595:.61,0,d>.2?.003:.124,1);
                    double lean=4*k*(1-k),bend=lean*stroke.Bend;
                    double blend=motion==PointerMotion.Medium?.66:motion==PointerMotion.Rapid?.32:1;
                    x+=(a.X+dx*k-dy*bend-x)*blend;
                    y+=(a.Y+dy*k+dx*bend-y)*blend;
                    double heading=Math.Atan2(dx,-dy)+34*Math.PI/180;
                    if(heading>Math.PI)heading-=2*Math.PI;
                    roll=Math.Tanh(heading)*.235*lean*Math.Min(1,d/.26);
                }
            }
        }
        return new(Math.Clamp(x,0,1),Math.Clamp(y,0,1),roll,pt.Role,seconds-pt.Time,pt.Down);
    }

    internal static double Ease(double time,double x1,double y1,double x2,double y2)
    {
        if(time<=0||time>=1)return Math.Clamp(time,0,1);
        static double Curve(double t,double a,double b)=>3*t*(1-t)*((1-t)*a+t*b)+t*t*t;
        double lo=0,hi=1;
        for(int i=0;i<16;i++)
        {
            double mid=(lo+hi)/2;
            if(Curve(mid,x1,x2)<time)lo=mid;else hi=mid;
        }
        return Curve((lo+hi)*.5,y1,y2);
    }
    internal static double PressScale(double elapsed)
    {
        if(elapsed<0||elapsed>=.26)return 1;
        if(elapsed<.08)return .82+.18*Math.Pow(1-elapsed/.08,2);
        double q=(elapsed-.08)/.18-1;
        return 1+.18*(2.2*q*q*q+1.2*q*q);
    }
}
