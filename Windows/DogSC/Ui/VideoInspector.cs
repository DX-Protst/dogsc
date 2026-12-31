using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static DogSC.Windows.StudioKit;

namespace DogSC.Windows;

public partial class MainWindow
{
    internal void OrderCamera(bool above)
    {
        if(movie==null||Selected is not {Kind:ElementKind.Video} v||!movie.Tracks.CanEdit(v.Lane))return;
        double canvas=VideoFraming.Canvas(movie);
        AdjustElement(e=>e with{Framing=VideoFraming.Resolve(e,canvas) with{CameraAbove=above}});
        if(Selected?.Framing?.CameraAbove==above)
        {
            Prefs.OverlayCameraAbove=above;
            if(Interactive)Prefs.Save();
        }
    }
    private void VideoInspector(Element item)
    {
        InspectorTitle.Text="视频";
        double canvas=VideoFraming.Canvas(movie!);
        VideoFraming Get(Element e)=>VideoFraming.Resolve(e,canvas);
        var mask=Get(item);
        var b=VideoFraming.Bounds(item,canvas);
        TitleLine("布局");
        Append(Tiles(2,[
            Sky.Button("铺满画布",()=>AdjustElement(e=>VideoFraming.Set(e,Get(e),canvas,Shape.Frame,Get(e).Fill(canvas),.5,.5))).Space(0,1,4,5),
            Sky.Button("缩为小窗",()=>AdjustElement(e=>VideoFraming.Set(e,Get(e),canvas,e.Shape,.32,.78,.76))).Space(4,1,0,5)
        ]));
        Append(PositionPad("画布位置",b.CenterX,b.CenterY,(x,y,key)=>
            AdjustElement(e=>VideoFraming.Set(e,Get(e),canvas,e.Shape,x:x,y:y),key),0));
        Percent("大小",b.W,mask.Fit(canvas),w=>AdjustElement(e=>VideoFraming.Set(e,Get(e),canvas,e.Shape,w),"videoWidth"),.1,1.5);
        Rule();TitleLine("蒙版");
        Append(Sky.Segments(["矩形","圆角矩形","圆形"],Math.Min(2,(int)item.Shape),
            i=>AdjustElement(e=>VideoFraming.Set(e,Get(e),canvas,(Shape)i)),30));
        void Frame(Func<VideoFraming,VideoFraming> change,string? key)=>
            AdjustElement(e=>VideoFraming.Set(e,change(Get(e)),canvas,e.Shape),key);
        var pad=new VideoFramingPad(mask,item.Shape,item.Mirror);
        if(item.Shape==Shape.Rounded)
            Percent("圆角程度",mask.Radius,.12,n=>{pad.Set(pad.Frame with{Radius=n});Frame(f=>f with{Radius=n},"videoRadius");},0,.5);
        var axes=new StackPanel();
        DockPanel? zoom=null;
        bool syncing=false;
        void Put(VideoFraming framing,string? key)
        {
            if(syncing)return;
            pad.Set(framing);
            Frame(_=>framing,key);
            if(key==null)return;
            syncing=true;
            try{if(zoom!=null)zoom.Children.OfType<Slider>().Single().Value=framing.Scale;}
            finally{syncing=false;}
            RefreshAxes();
        }
        void RefreshAxes()
        {
            var (w,h)=pad.Frame.Visible(item.Shape);
            int mode=(w<.999999?1:0)+(h<.999999?2:0);
            if(axes.Tag is int last&&last==mode)return;
            axes.Tag=mode;
            axes.Children.Clear();
            if(mode==3)axes.Children.Add(pad);
            if(mode==1)axes.Children.Add(Adjust("水平取景",pad.Frame.X*100,0,100,50,
                n=>Put(pad.Frame with{X=n/100},"videoFocus"),"%"));
            if(mode==2)axes.Children.Add(Adjust("垂直取景",pad.Frame.Y*100,0,100,50,
                n=>Put(pad.Frame with{Y=n/100},"videoFocus"),"%"));
        }
        zoom=Adjust("取景缩放",mask.Scale,1,4,1,n=>Put(pad.Frame with{Scale=n},"videoScale"),"×",2,.01);
        pad.Changed=Put;
        Append(zoom);Append(axes);
        RefreshAxes();
        if(movie!.Scenes.Any(s=>s.Source.Camera!=null))
        {
            Rule();TitleLine("叠放顺序");
            Append(Sky.Segments(["视频在上","摄像头在上"],mask.CameraAbove?1:0,i=>OrderCamera(i==1),30));
        }
        Rule();TitleLine("外观");
        Percent("不透明度",item.Opacity,1,x=>AdjustElement(e=>e with{Opacity=x},"layerOpacity"));
        if(item.VideoSound?.Detached!=null)Help("声音已分离到音频轨");
        else
        {
            Percent("音量",item.Sound?item.Audio.Gain:0,1,x=>AdjustElement(e=>e with{
                Sound=x>0,Audio=e.Audio with{Gain=x}},"layerGain"));
        }
        AudioLink(picked);
        if(item.StillAt==null)
        {
            var rate=Adjust("片段速度",item.Speed,.25,4,1,n=>
            {
                if(Selected is not {} selected||movie==null)return;
                var min=selected.Length*selected.Speed/Math.Max(.001,movie.Length-selected.Start);
                AdjustElement(e=>VideoFraming.SetRate(e,Math.Clamp(Math.Max(n,min),.25,4),movie.Length),"layerSpeed");
                if(n+.00001<min)Notify("已到主轨结尾，继续减速需要先缩短片段或延长主轨。");
            },"×",2,.05);
            rate.LostMouseCapture+=(_,_)=>Dispatcher.InvokeAsync(RebuildInspector);
            Append(rate);
        }
        // Keep additional Windows controls available without displacing the original layout.
        var extra=new StackPanel();
        var previous=inlineControls;
        try
        {
            inlineControls=extra;
            Check("水平镜像",item.Mirror,on=>AdjustElement(e=>e with{Mirror=on}));
            Value("旋转",item.Rotation,-180,180,0,x=>AdjustElement(e=>e with{Rotation=x},"layerAngle"),"°");
            Percent("阴影",item.Shadow,0,x=>AdjustElement(e=>e with {Shadow=x},"layerShadow"));
            Value("描边",item.Width,0,80,0,x=>AdjustElement(e=>e with{Width=x},"layerBorder"));
            VisualBackground(item);
            ArtworkOrder();
            ArtworkAnimations(item);
        }
        finally{inlineControls=previous;}
        Append(new Expander{Header=Sky.Label("更多设置",13,"Muted",true),Content=extra,Margin=new Thickness(0,8,0,8)});
        ActionButton("trash","删除视频",()=>DeleteObject(this,new()));
    }
}

/// <summary>Drag the content beneath a stationary mask. A wheel or pinch adjusts
/// magnification. The grid is clipped to the same aperture as the compositor.</summary>
internal sealed class VideoFramingPad:Border
{
    internal VideoFraming Frame {get;private set;}
    internal Action<VideoFraming,string?>? Changed;
    private readonly Shape shape;
    private readonly bool mirrored;
    private Point down;
    private VideoFraming origin;
    private double travelX,travelY;
    private readonly FrameworkElement hint;
    public VideoFramingPad(VideoFraming framing,Shape shape,bool mirrored)
    {
        origin=Frame=framing;
        this.shape=shape;this.mirrored=mirrored;
        Background=Sky.Ink("Well");CornerRadius=new(9);Height=154;
        ClipToBounds=true;Cursor=Cursors.SizeAll;Focusable=true;IsManipulationEnabled=true;
        ToolTip="拖动平移，滚轮或双指缩放，双击重置取景。方向键可微调。";
        System.Windows.Automation.AutomationProperties.SetName(this,"蒙版内取景");
        hint=Sky.Label("拖动平移 · 滚轮或双指缩放",11,"Muted");
        hint.HorizontalAlignment=HorizontalAlignment.Center;
        hint.VerticalAlignment=VerticalAlignment.Bottom;
        hint.Margin=new Thickness(0,0,0,6);
        Child=hint;
        MouseLeftButtonDown+=(_,e)=>
        {
            Focus();e.Handled=true;
            if(e.ClickCount==2){Changed?.Invoke(Frame with{Scale=1,X=.5,Y=.5},null);return;}
            down=e.GetPosition(this);origin=Frame;CaptureMouse();hint.Visibility=Visibility.Hidden;
        };
        MouseMove+=(_,e)=>{if(IsMouseCaptured&&e.LeftButton==MouseButtonState.Pressed)
            Move(origin,e.GetPosition(this)-down);};
        MouseLeftButtonUp+=(_,e)=>{if(IsMouseCaptured){ReleaseMouseCapture();e.Handled=true;}};
        LostMouseCapture+=(_,_)=>hint.Visibility=Visibility.Visible;
        MouseWheel+=(_,e)=>{Zoom(Math.Pow(1.1,e.Delta/120d));e.Handled=true;};
        ManipulationStarting+=(_,e)=>{e.ManipulationContainer=this;e.Mode=ManipulationModes.Translate|ManipulationModes.Scale;e.Handled=true;};
        ManipulationDelta+=(_,e)=>
        {
            var d=e.DeltaManipulation;
            if(d.Scale.X>0&&Math.Abs(d.Scale.X-1)>.0001)Zoom(d.Scale.X);
            if(d.Translation.Length>0)Move(Frame,d.Translation);
            e.Handled=true;
        };
        KeyDown+=(_,e)=>
        {
            double step=(Keyboard.Modifiers&ModifierKeys.Shift)!=0?.1:.01;
            int x=e.Key==Key.Left?-1:e.Key==Key.Right?1:0,y=e.Key==Key.Up?-1:e.Key==Key.Down?1:0;
            if(x==0&&y==0)return;
            Changed?.Invoke(Frame with{X=Math.Clamp(Frame.X+x*step,0,1),Y=Math.Clamp(Frame.Y+y*step,0,1)},"videoFocus");
            e.Handled=true;
        };
    }
    internal void Set(VideoFraming f){Frame=f;InvalidateVisual();}
    private void Zoom(double factor)=>Changed?.Invoke(Frame with{Scale=Math.Round(Math.Clamp(Frame.Scale*factor,1,4),2)},"videoScale");
    private void Move(VideoFraming f,Vector d)
    {
        double Focus(double start,double change,double travel)
        {
            if(travel<.01)return start;
            double v=start-change/travel;
            return Math.Abs(v-.5)<.018?.5:Math.Clamp(v,0,1);
        }
        Changed?.Invoke(f with{X=Focus(f.X,mirrored?-d.X:d.X,travelX),Y=Focus(f.Y,d.Y,travelY)},"videoFocus");
    }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if(ActualWidth<24||ActualHeight<50)return;
        double aspect=shape==Shape.Circle?1:Frame.Aspect;
        double w=Math.Min(ActualWidth-28,(ActualHeight-44)*aspect),h=w/aspect;
        var rect=new Rect((ActualWidth-w)*.5,(ActualHeight-21-h)*.5,w,h);
        double radius=(shape==Shape.Circle?.5:shape==Shape.Rounded?Frame.Radius:0)*Math.Min(w,h);
        var visible=Frame.Visible(shape);
        travelX=w/visible.W-w;travelY=h/visible.H-h;
        double x=rect.Left-travelX*(mirrored?1-Frame.X:Frame.X),y=rect.Top-travelY*Frame.Y;
        double iw=w+travelX,ih=h+travelY;
        var aperture=new RectangleGeometry(rect,radius,radius);
        void Grid()
        {
            var pen=new Pen(Sky.Ink("Mark"),.7);
            dc.DrawRectangle(Sky.Ink("Rule"),null,new Rect(x,y,iw,ih));
            for(int i=0;i<=8;i++)
            {
                double p=x+iw*i/8,q=y+ih*i/8;
                dc.DrawLine(pen,new(p,y),new(p,y+ih));
                dc.DrawLine(pen,new(x,q),new(x+iw,q));
            }
            dc.DrawEllipse(Sky.Ink("Accent"),null,new(x+iw/2,y+ih/2),3.5,3.5);
        }
        dc.PushOpacity(.16);Grid();dc.Pop();
        dc.PushClip(aperture);dc.PushOpacity(.65);Grid();dc.Pop();dc.Pop();
        dc.DrawGeometry(null,new Pen(Sky.Ink("Accent"),1.5),aperture);
    }
}
