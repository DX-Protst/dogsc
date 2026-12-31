using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace DogSC.Windows;

internal readonly record struct ArtworkFrame(Rect Box,double Degrees)
{
    public Point Center=>new(Box.Left+Box.Width/2,Box.Top+Box.Height/2);
    public Point Rotate(Point point)=>Center+Rotate(point-Center,Degrees);
    private static Vector Rotate(Vector v,double degrees)
    {
        double t=degrees*Math.PI/180;
        return new(v.X*Math.Cos(t)-v.Y*Math.Sin(t),v.X*Math.Sin(t)+v.Y*Math.Cos(t));
    }
    public Point Turn=>Rotate(new(Center.X,Box.Top-20));
    public bool Contains(Point p)=>Box.Contains(Center+Rotate(p-Center,-Degrees));
    public bool Contains(Point p,double radius)
    {
        Vector v=Rotate(p-Center,-Degrees);
        double r=Math.Clamp(radius,0,Math.Min(Box.Width,Box.Height)*.5);
        double x=Math.Max(0,Math.Abs(v.X)-Box.Width*.5+r),y=Math.Max(0,Math.Abs(v.Y)-Box.Height*.5+r);
        return x*x+y*y<=r*r;
    }
    public Point[] Corners()=>[Rotate(Box.TopLeft),Rotate(Box.TopRight),Rotate(Box.BottomRight),Rotate(Box.BottomLeft)];
    public double Angle(Point start,Point end,bool grid,bool free)
    {
        double a=Degrees+Vector.AngleBetween(start-Center,end-Center);
        if(!double.IsFinite(a))return Degrees;
        a=Math.IEEERemainder(a,360);
        double step=grid?15:90,nearest=Math.Round(a/step)*step;
        return !free&&(grid||Math.Abs(nearest-a)<3)?nearest:a;
    }
    public Rect Resize(int grip,Vector change,bool constrain,Size stage)
    {
        double dx=grip is 0 or 3?-1:1,dy=grip is 0 or 1?-1:1;
        var delta=Rotate(change,-Degrees);
        double w=Math.Clamp(Box.Width+dx*delta.X,stage.Width*.015,stage.Width*3);
        double h=Math.Clamp(Box.Height+dy*delta.Y,stage.Height*.015,stage.Height*3);
        if(constrain)
        {
            var diagonal=new Vector(dx*Box.Width,dy*Box.Height);
            double scale=1+Vector.Multiply(delta,diagonal)/diagonal.LengthSquared;
            double max=3*Math.Min(stage.Width/Box.Width,stage.Height/Box.Height);
            double min=Math.Max(.01*stage.Width/Box.Width,.001*stage.Height/Box.Height);
            scale=Math.Clamp(scale,Math.Min(min,max),max);
            w=Box.Width*scale;h=Box.Height*scale;
        }
        Point fixedCorner=Corners()[(grip+2)%4];
        Point center=fixedCorner+Rotate(new Vector(dx*w/2,dy*h/2),Degrees);
        return new(center.X-w/2,center.Y-h/2,w,h);
    }
}

public partial class MainWindow
{
    private ArtworkFrame originalFrame;
    private bool HitsArtwork(Element e,Point p)
    {
        if(e.Hidden||e.Opacity<=0)return false;
        var box=PixelBounds(VideoFraming.Bounds(e,previewWidth/Math.Max(1d,previewHeight)));
        var art=new ArtworkFrame(box,e.Rotation);
        if(e.Framing==null)return art.Contains(p);
        double fraction=e.Shape switch{Shape.Circle=>.5,Shape.Rounded=>e.Framing.Radius,_=>0};
        return art.Contains(p,Math.Min(box.Width,box.Height)*fraction);
    }
    private bool VideoInFront(Element? item)
    {
        if(item?.Framing?.CameraAbove!=false||movie==null)return false;
        var videos=movie.Items.Where(e=>e.Kind==ElementKind.Video&&movie.Tracks.Visible(e.Lane)).OrderBy(e=>e.Layer).ToArray();
        return Array.IndexOf(videos,item)>=VideoFraming.CameraIndex(videos,position);
    }
    private FrameworkElement? quickTools;
    private static bool CanTurn(Element item)=>item.Kind is ElementKind.Title or ElementKind.Image or ElementKind.Video
        or ElementKind.Box or ElementKind.Arrow or ElementKind.Block;
    private bool IsArtwork=>pane==Pane.Element&&Selected is {} item&&CanTurn(item);
    private ArtworkFrame FrameAt(UnitRect box)=>new(PixelBounds(box),IsArtwork?Selected!.Rotation:0);
    private void DrawArtwork(Rect r)
    {
        var frame=new ArtworkFrame(r,IsArtwork?Selected!.Rotation:0);
        var corners=frame.Corners();
        var color=Sky.Ink("Accent");
        var outline=new Polygon{StrokeThickness=1.4,Stroke=color,Points=new(corners),IsHitTestVisible=false};
        Adorners.Children.Add(outline);
        void PointAt(Point pt,bool turn)
        {
            var size=turn?9:8;
            var handle=new Border{Width=size,Height=size,BorderThickness=new(1.25),Background=Brushes.White,BorderBrush=color,
                IsHitTestVisible=false,CornerRadius=new(turn?5:1.25),Effect=Sky.Shadow(4,1,.33),
                RenderTransformOrigin=new(.5,.5),RenderTransform=new RotateTransform(frame.Degrees)};
            Canvas.SetLeft(handle,pt.X-size*.5);Canvas.SetTop(handle,pt.Y-size*.5);
            Adorners.Children.Add(handle);
        }
        foreach(var p in corners)PointAt(p,false);
        if(IsArtwork)PointAt(frame.Turn,true);
        if(dragging!=BoxTarget.None||pane!=Pane.Element||Selected is not {} item||batch.Length>1||picked.Kind!=SelectKind.Element||
            movie?.Tracks.CanEdit(item.Lane)!=true)return;
        var bounds=new Rect(corners[0],corners[1]);bounds.Union(corners[2]);bounds.Union(corners[3]);
        if(IsArtwork)bounds.Union(frame.Turn);
        DrawArtworkTools(item,bounds);
    }
    private void DrawArtworkTools(Element item,Rect bounds)
    {
        var row=Sky.Row();
        void Divider()=>row.Children.Add(new Border{Width=1,Height=16,Margin=new Thickness(2,0,2,0)}.Paint("Rule"));
        if(item.Kind is ElementKind.Title or ElementKind.Image or ElementKind.Video)
        {
            var tr=item.Transition;
            string name=tr.In is >=Animation.SlideLeft and <=Animation.SlideDown?"滑入":AnimationNames[(int)tr.In];
            var button=Sky.Button("贴图动画",()=>{},"Bare");
            button.Height=28;
            button.Content=Sky.Row(Sky.Label(name,12,"Muted",true),new Symbol("chevronDown",11,"Muted").Space(5)).Space(7,0,7);
            button.Click+=(_,_)=>Options(button,new[]{Animation.None,Animation.Fade,Animation.Pop,Animation.SlideLeft}
                .Select(style=>new OptionRow(style==Animation.SlideLeft?"滑入":AnimationNames[(int)style],
                    ()=>SetArtworkMotion(style),Selected:style==tr.In||style==Animation.SlideLeft&&name=="滑入")),150);
            row.Children.Add(button);Divider();
            var hide=Sky.Button("仅背景",()=>AdjustElement(e=>e with{HideScreen=!e.HideScreen}),"Bare");
            hide.Content=Sky.Label("仅背景",12,item.HideScreen?"Accent":"Muted",true).Space(8,0,8);
            hide.Height=28;hide.ToolTip=item.HideScreen?"恢复录屏画面":"隐藏录屏画面，仅保留画布背景与贴图";
            if(item.HideScreen)hide.Paint("Wash");
            row.Children.Add(hide);
        }
        else if(item.Kind is ElementKind.Spotlight or ElementKind.Blur)
        {
            bool spot=item.Kind==ElementKind.Spotlight;
            var mode=Sky.Segments(["柔化","突出"],spot?1:0,i=>AdjustElement(e=>e with{Kind=i==0?ElementKind.Blur:ElementKind.Spotlight}),28);
            mode.Width=86;row.Children.Add(mode);Divider();
            var level=new Slider{Minimum=0,Maximum=spot?.75:1,Value=item.Strength,Width=76,Height=20,
                VerticalAlignment=VerticalAlignment.Center,ToolTip=spot?"突出暗度":"柔化强度"};
            var percent=Sky.Label($"{item.Strength:P0}",11,"Muted");
            percent.Width=34;percent.TextAlignment=TextAlignment.Center;
            level.ValueChanged+=(_,_)=>{
                percent.Text=$"{level.Value:P0}";
                AdjustElement(e=>e with{Strength=level.Value},"quickFocus");
            };
            level.MouseDoubleClick+=(_,_)=>level.Value=spot?.45:.65;
            level.LostMouseCapture+=(_,_)=>{mergeKey=null;Dispatcher.InvokeAsync(()=>{RebuildInspector();DrawSelection();});};
            row.Children.Add(level);row.Children.Add(percent);Divider();
            row.Children.Add(Sky.Icon("duplicate","复制",()=>
            {
                var b=item.Bounds;
                AddItem(item with{Layer=0,Bounds=b with {X=Math.Min(b.X+.03,Math.Max(0,1-b.W)),Y=Math.Min(b.Y+.03,Math.Max(0,1-b.H))}});
            },15,27));
        }
        else return;
        Divider();
        row.Children.Add(Sky.Icon("trash","删除",()=>DeleteObject(this,new()),15,27).Tone("Muted"));
        var bar=new Border{CornerRadius=new(10),Child=row,Padding=new(4,3,4,3),Effect=Sky.Shadow(11,3,.17),
            Cursor=Cursors.Arrow}.Paint("Tools");
        bar.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        double w=bar.DesiredSize.Width,h=bar.DesiredSize.Height;
        var left=Math.Clamp(bounds.Left,4,Math.Max(4,previewWidth-w-4));
        double y=bounds.Top-h-16;
        if(y<5)y=bounds.Bottom+h+14<previewHeight?bounds.Bottom+10:5;
        Canvas.SetLeft(bar,left);Canvas.SetTop(bar,Math.Clamp(y,4,Math.Max(4,previewHeight-h-4)));
        bar.MouseLeftButtonDown+=(_,e)=>e.Handled=true;
        Adorners.Children.Add(bar);quickTools=bar;
    }

    internal void SetArtworkMotion(Animation animation)
    {
        AdjustElement(e=>e with{Transition=e.Transition with{In=animation,Out=e.Transition.AutoExit?AutomaticExit(animation):e.Transition.Out}});
    }
    internal static Animation AutomaticExit(Animation animation)=>animation switch
    {
        Animation.SlideLeft=>Animation.SlideRight,Animation.SlideRight=>Animation.SlideLeft,
        Animation.SlideUp=>Animation.SlideDown,Animation.SlideDown=>Animation.SlideUp,_=>animation
    };
}
