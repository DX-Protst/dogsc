using SkiaSharp;

namespace DogSC.Windows;

/// <summary>Aspect is source width/height. Position addresses the available crop travel,
/// so either edge can be reached at any magnification. The mask stays fixed while panning.</summary>
internal sealed record VideoFraming(double Aspect,double Radius=.12,double Scale=1,double X=.5,double Y=.5,bool CameraAbove=true)
{
    internal bool Valid=>Aspect is >=.001 and <=1000&&Radius is >=0 and <=.5&&Scale is >=1 and <=4&&
        X is >=0 and <=1&&Y is >=0 and <=1;
    internal static double Canvas(Movie movie)
    {
        var (w,h)=RenderPlan.Canvas(movie);
        return w/(double)h;
    }
    internal double Fit(double canvas)=>Math.Min(1,Aspect/canvas);
    internal double Fill(double canvas)=>Math.Max(1,Aspect/canvas);
    internal UnitRect Box(Shape shape,double canvas,double width,double x=.5,double y=.5)
    {
        double ratio=canvas/(shape==Shape.Circle?1:Aspect);
        double w=Math.Clamp(width,.001,Math.Min(8,8/ratio)),h=Math.Max(.001,w*ratio);
        return new(x-w/2,y-h/2,w,h);
    }
    internal (double W,double H) Visible(Shape shape)
    {
        double mask=shape==Shape.Circle?1:Aspect;
        return (Math.Min(1,mask/Aspect)/Scale,Math.Min(1,Aspect/mask)/Scale);
    }
    internal SKRect Cover(SKRect box,int sourceWidth,int sourceHeight)
    {
        double scale=Math.Max(box.Width/sourceWidth,box.Height/sourceHeight)*Scale;
        float w=(float)(sourceWidth*scale),h=(float)(sourceHeight*scale);
        return SKRect.Create(box.Left-(w-box.Width)*(float)X,box.Top-(h-box.Height)*(float)Y,w,h);
    }
    internal static VideoFraming Resolve(Element e,double canvas)=>e.Framing??
        new(e.Bounds.W*canvas/e.Bounds.H,Math.Clamp(e.Radius/Math.Max(1,1080*Math.Min(e.Bounds.W*canvas,e.Bounds.H)),0,.5));
    internal static UnitRect Bounds(Element e,double canvas)=>e.Framing is {} f&&e.LockAspect
        ? f.Box(e.Shape,canvas,e.Bounds.W,e.Bounds.CenterX,e.Bounds.CenterY):e.Bounds;
    internal static Element Set(Element item,VideoFraming framing,double canvas,Shape shape,double? width=null,
        double? x=null,double? y=null)=>item with{Shape=shape,Framing=framing,LockAspect=true,
        Bounds=framing.Box(shape,canvas,width??item.Bounds.W,x??item.Bounds.CenterX,y??item.Bounds.CenterY)};
    // Windows visual layers are sorted back-to-front. Insert the camera after the highest
    // active inset host, or immediately before the first covering video if there is no host.
    internal static int CameraIndex(Element[] ordered,double time)
    {
        int first=ordered.Length,host=-1;
        for(int index=0;index<ordered.Length;index++)
        {
            var item=ordered[index];
            if(item.Kind!=ElementKind.Video||item.Hidden||!item.Active(time)||item.Opacity<=0)continue;
            if(item.Framing?.CameraAbove!=false)host=index;
            else if(first==ordered.Length)first=index;
        }
        if(host<0)return first;
        for(int i=host+1;i<ordered.Length;i++)
            if(ordered[i] is {Kind:ElementKind.Video,Hidden:false,Opacity:>0} v&&v.Active(time))return i;
        return ordered.Length;
    }
    internal static Element SetRate(Element item,double rate,double duration)
    {
        if(rate is <.25 or >4||!double.IsFinite(rate))throw new ArgumentOutOfRangeException(nameof(rate));
        double end=item.Start+item.Length*item.Speed/rate;
        if(end>duration+.00001)throw new InvalidOperationException("变速后视频超出主轨，请先缩短片段或延长主轨。");
        return item with{End=Math.Min(end,duration),Speed=rate};
    }
}
