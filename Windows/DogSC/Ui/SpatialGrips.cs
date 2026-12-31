using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using SkiaSharp;

namespace DogSC.Windows;

internal enum SpatialPart { None,Plane,Anchor,Resize,Rotate }
internal readonly record struct SpatialGrip(SpatialPart Part,Point Origin,Point Center,Lens Lens)
{
    internal Lens Update(Point value,double width,double height,bool free)
    {
        Vector movement=value-Origin;
        if(movement.Length<3)return Lens;
        var l=Lens;
        double x=movement.X/Math.Max(1,width),y=movement.Y/Math.Max(1,height);
        switch(Part)
        {
            case SpatialPart.Plane:
                return l with{Pitch=Math.Clamp(l.Pitch-y*150,-75,75),Yaw=Math.Clamp(l.Yaw+x*150,-75,75)};
            case SpatialPart.Resize:
                double scale=(value-Center).Length/Math.Max(1,(Origin-Center).Length);
                return l with{Amount=Math.Clamp(l.Amount*scale,.35,3)};
            case SpatialPart.Rotate:
                double angle=l.Roll+Vector.AngleBetween(Origin-Center,value-Center);
                if(!double.IsFinite(angle))return l;
                angle=Math.IEEERemainder(angle,360);
                double close=Math.Round(angle/90)*90;
                if(!free&&Math.Abs(angle-close)<3.5)angle=close;
                return l with{Roll=angle};
            case SpatialPart.Anchor:
                double u=l.X+x,v=l.Y+y;
                if(!free&&Math.Abs(u-.5)*width<6)u=.5;
                if(!free&&Math.Abs(v-.5)*height<6)v=.5;
                return l with{X=Math.Clamp(u,0,1),Y=Math.Clamp(v,0,1)};
            default:return l;
        }
    }
}
internal sealed record SpatialGuide(Point[] Corners,Point Anchor,Point Top,Point Rotate)
{
    public SpatialPart Hit(Point point)
    {
        if((Rotate-point).Length<12)return SpatialPart.Rotate;
        if((Anchor-point).Length<13)return SpatialPart.Anchor;
        if(Corners.Any(c=>(point-c).Length<11))return SpatialPart.Resize;
        return Inside(point)?SpatialPart.Plane:SpatialPart.None;
    }
    private bool Inside(Point p)
    {
        bool? last=null;
        for(int i=0;i<Corners.Length;i++)
        {
            var a=Corners[i];var b=Corners[(i+1)%4];
            bool side=Vector.CrossProduct(b-a,p-a)>0;
            if(last!=null&&last!=side)return false;
            last=side;
        }
        return true;
    }
    internal static SpatialGuide Of(SceneCamera.Pose pose,double width,double height)
    {
        var frame=pose.Frame;
        Point Map(float x,float y)
        {
            var pt=pose.Transform.MapPoint(x,y);
            return new(pt.X,pt.Y);
        }
        var center=Map(frame.MidX,frame.MidY);
        Point[] points=[Map(frame.Left,frame.Top),Map(frame.Right,frame.Top),Map(frame.Right,frame.Bottom),Map(frame.Left,frame.Bottom)];
        var top=Map(frame.MidX,frame.Top);
        var d=top-center;d/=Math.Max(1,d.Length);
        var rotate=top+d*24;
        // On a tight zoom the top edge can be outside the monitor. Keep its
        // rotation control reachable in the same direction from the anchor.
        double limit=1;var ray=rotate-center;
        if(ray.X!=0)limit=Math.Min(limit,((ray.X>0?width-12:12)-center.X)/ray.X);
        if(ray.Y!=0)limit=Math.Min(limit,((ray.Y>0?height-12:12)-center.Y)/ray.Y);
        if(limit is >0 and <1){rotate=center+ray*limit;top=rotate-d*20;}
        return new(points,center,top,rotate);
    }
}

public partial class MainWindow
{
    private SpatialGrip spatialDrag;
    private SpatialGuide? spatialGuide;
    private void DrawSpatial()
    {
        spatialGuide=null;
        if(movie==null||pane!=Pane.Tilt||Selected is not {Kind:ElementKind.Tilt} item||!item.Active(position)||
            !movie.Tracks.Visible(Lane.Tilt)||!movie.Tracks.CanEdit(Lane.Tilt))return;
        var camera=layered?.Motion??new SceneCamera(movie,cursor.Index);
        var pose=camera.At(cursor.Local,(float)previewWidth,(float)previewHeight);
        var guide=spatialGuide=SpatialGuide.Of(pose,previewWidth,previewHeight);
        void Add(FrameworkElement child,double x=0,double y=0)
        {
            child.IsHitTestVisible=false;Canvas.SetLeft(child,x);Canvas.SetTop(child,y);Adorners.Children.Add(child);
        }
        void PointAt(Point point,double d,bool active=false)
        {
            Add(new Ellipse{Width=d,Height=d,Fill=active?Sky.Ink("Accent"):Brushes.White,Stroke=active?Brushes.White:Sky.Ink("Accent"),
                StrokeThickness=1.7,Effect=Sky.Shadow(2,1)},point.X-d/2,point.Y-d/2);
        }
        var stroke=Sky.Ink("Accent");
        Add(new Polygon{Points=new PointCollection(guide.Corners),StrokeThickness=1.5,Stroke=stroke,StrokeLineJoin=PenLineJoin.Round});
        foreach(var p in guide.Corners)PointAt(p,10);
        Add(new Line{X1=guide.Top.X,Y1=guide.Top.Y,X2=guide.Rotate.X,Y2=guide.Rotate.Y,Stroke=stroke,StrokeThickness=1.6});
        PointAt(guide.Rotate,15);PointAt(guide.Anchor,18,true);
        Add(new Ellipse{Width=6,Height=6,Fill=Brushes.White},guide.Anchor.X-3,guide.Anchor.Y-3);
        if(dragging==BoxTarget.Spatial)
        {
            var l=item.Lens;
            string text=spatialDrag.Part switch {SpatialPart.Rotate=>$"{l.Roll:0}°",SpatialPart.Resize=>$"{l.Amount:0.00}×",
                SpatialPart.Anchor=>$"{l.X:P0}   {l.Y:P0}",_=>$"X {l.Pitch:0}°   Y {l.Yaw:0}°"};
            Add(new Border{Background=new SolidColorBrush(Color.FromArgb(200,19,22,31)),CornerRadius=new(6),Padding=new(9,4,9,4),
                Child=new TextBlock{Text=text,Foreground=Brushes.White,FontSize=12}},Math.Max(6,previewWidth/2-49),previewHeight-34);
        }
    }
    private bool StartSpatial(Point pixel,int clicks)
    {
        if(spatialGuide==null||pane!=Pane.Tilt||Selected is not {Kind:ElementKind.Tilt} item)return false;
        var part=spatialGuide.Hit(pixel);
        if(part==SpatialPart.None)return false;
        if(clicks==2&&part==SpatialPart.Rotate){LensEdit(l=>l with{Roll=0});return true;}
        spatialDrag=new(part,pixel,spatialGuide.Anchor,item.Lens);
        dragging=BoxTarget.Spatial;
        Adorners.CaptureMouse();return true;
    }
}
