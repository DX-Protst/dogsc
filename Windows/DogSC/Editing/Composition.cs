using System.Text.Json.Serialization;

namespace DogSC.Windows;

internal enum Backdrop { Solid, Gradient, Fluid, Grid, Dots, Lines, Wallpaper, Picture, Blur, Waves, Checker }
internal enum Mockup { None, Mac, Windows, Browser, Phone, Tablet, Display }
internal enum FrameFit { Fit,Fill,Stretch }
internal enum Shape { Frame, Rounded, Circle, Squircle }
internal enum Lane { Keys,Title,Overlay,Caption,Effect,Picture,Zoom,Tilt,Camera,Audio,Music,Narration }
internal enum ElementKind { Title,Image,Video,Html,Spotlight,Blur,Block,Arrow,Box,Zoom,Tilt,Audio,Music,Narration,ScreenEffect }
internal enum Animation { None,Fade,Rise,Drop,Push,Pop,Type,Blur,Spin,SlideLeft,SlideUp,SlideRight,SlideDown }
internal enum Timing { Spring,Ease,Linear,Slow,Quick,Custom }
internal enum Heading { Bold,Spaced,Chapter,Serif }
internal enum LensMode { Follow,Fixed,Push,Pull,Hold }
internal enum TextAlign { Left,Center,Right }

internal readonly record struct UnitRect(double X,double Y,double W,double H)
{
    public static readonly UnitRect Full=new(0,0,1,1);
    [JsonIgnore] public double CenterX=>X+W/2;
    [JsonIgnore] public double CenterY=>Y+H/2;
    public UnitRect CenterAt(double x,double y)=>this with {X=x-W/2,Y=y-H/2};
    public bool Contains(double x,double y)=>x>=X&&x<=X+W&&y>=Y&&y<=Y+H;
}

internal sealed record Decoration(Backdrop Kind=Backdrop.Solid,string End="6699F8",string Third="1950D3",
    double Angle=40,double Intensity=.6,double PatternSize=40,double Blur=0,string? Picture=null,
    double Radius=0,double Shadow=0,double Border=0,string Edge="FFFFFF",Mockup Frame=Mockup.None,
    FrameFit Fit=FrameFit.Fit,UnitRect? Crop=null,double X=.5,double Y=.5,double Scale=1,bool Dark=false,
    string Url="",double Tilt=0,string Title="",double Bezel=1,double Toolbar=1,
    double? Outside=null,double? Inside=null,double BorderAlpha=1,int Orientation=0);

internal sealed record CameraStyle(Shape Shape=Shape.Frame,double Radius=24,double Shadow=0,double Border=2,
    string Edge="FFFFFF",double? X=null,double? Y=null,double Zoom=1,double FocusX=.5,double FocusY=.5,
    double Opacity=1,double Brightness=0,double Beauty=0,double ScaleOnZoom=1,bool Follow=false);

internal sealed record CaptionStyle(string Family="Microsoft YaHei UI",bool Bold=true,bool Secondary=true,
    bool TranslationFirst=false,double TranslationSize=.72,string SecondColor="FFFFFF",
    double Margin=.05,double Alpha=1,string Fill="000000",double Radius=10,double Width=.9,
    double LineHeight=1.2,bool Shadow=false,double Stroke=0,string Outline="000000",TextAlign Alignment=TextAlign.Center,Animation Entrance=Animation.None);

internal enum OpeningKind { Classic,Spotlight,Triptych,Headline }
internal sealed record Opening(bool Enabled=false,string Title="DogSC",string Subtitle="",double Duration=2,
    Animation Animation=Animation.Rise,string Color="FFFFFF",string Background="11264A",double Opacity=.88,
    bool ShowLogo=true,OpeningKind Kind=OpeningKind.Classic)
{
    internal static readonly Opening Default=new(Title:"",Duration:1.5,Kind:OpeningKind.Spotlight);
    internal OpeningKind Effective=>Kind==OpeningKind.Headline&&string.IsNullOrWhiteSpace(Title)?OpeningKind.Spotlight:Kind;
}

/// <summary>Style properties that can be detached from the project for one main clip.</summary>
internal sealed record SceneStyle(Decoration Decor,PointerLook Pointer,double Inset,string Background,bool ClickRings,
    CameraStyle Pip,bool Camera,double CameraWidth,Corner CameraCorner,bool Mirror,double Zoom,
    bool ContinuousMotion=false,double FollowThreshold=.22,Optics? Effects=null)
{
    public static SceneStyle From(Layout view)=>new(view.Decor,view.Pointer,view.Inset,view.Background,view.ClickRings,
        view.Pip,view.Camera,view.CameraWidth,view.CameraCorner,view.Mirror,view.Zoom,view.ContinuousMotion,view.FollowThreshold,view.Effects);
    public Layout Apply(Layout view)=>view with {Decor=Decor,Pointer=Pointer,Inset=Inset,Background=Background,
        ClickRings=ClickRings,Pip=Pip,Camera=Camera,CameraWidth=CameraWidth,CameraCorner=CameraCorner,Mirror=Mirror,Zoom=Zoom,
        ContinuousMotion=ContinuousMotion,FollowThreshold=FollowThreshold,Effects=Effects??view.Effects};
}

internal sealed record TitleStyle(Heading Template=Heading.Bold,string Text="标题文字",string Secondary="",
    string Family="Microsoft YaHei UI",double Size=66,bool Bold=true,bool Italic=false,bool Underline=false,
    string Color="FFFFFF",string Accent="2166DA",TextAlign Alignment=TextAlign.Center,double Spacing=0,
    double LineHeight=1.15,double Shadow=.4,double Stroke=0,string Outline="101213",
    string Box="141B28",double BoxOpacity=0,double Radius=12,double Padding=20)
{
    public string? ArtworkId {get;init;}
    [JsonIgnore] public TitlePlate? Plate {get;init;}
    internal TitleStyle Editable=>this with {ArtworkId=null,Plate=null};
    [JsonIgnore] public bool Fitted=>Plate!=null&&Plate.Source==(Editable with{Shadow=Plate.Source.Shadow});
}

internal enum Flight { None,Top,Bottom,Left,Right }
internal sealed record Lens(LensMode Mode=LensMode.Fixed,double Amount=1.65,double X=.5,double Y=.5,
    double Pitch=0,double Yaw=0,double Roll=0,double Perspective=.74,double MotionBlur=0,
    double Depth=0,double Direction=-26,double Focus=.5,double Clear=.38,double Vignette=0,
    double EaseIn=.7,double EaseOut=.7,Timing Curve=Timing.Spring,double X1=.35,double Y1=0,
    double X2=.16,double Y2=1,bool FromPrevious=false,double Stability=.5,bool Continuous=true,double Threshold=.22,
    bool InheritMotion=false,bool DynamicTilt=false,Flight Flight=Flight.None,
    bool OwnDepth=false,bool OwnVignette=false,bool AutoDirection=true,Glass? Texture=null);

internal sealed partial record AudioStyle(double Gain=1,double FadeIn=0,double FadeOut=0,bool Loop=false,
    double Pan=0,bool Voice=false,double Duck=0);
internal sealed record Transition(Animation In=Animation.None,Animation Out=Animation.None,double Enter=.42,double Exit=.32,
    Timing Curve=Timing.Ease,bool AutoExit=false);

/// <summary>Project-time graphics and audio. Bounds use the canvas with a top-left origin.
/// SourceIn is an offset into an imported asset and advances when the head is trimmed.</summary>
internal sealed record Element(ElementKind Kind,double Start,double End,UnitRect Bounds)
{
    public string? File {get;init;}
    public string Name {get;init;}="";
    public int Layer {get;init;}
    public double SourceIn {get;init;}
    public double? StillAt {get;init;}
    public double Speed {get;init;}=1;
    public double Rotation {get;init;}
    public double Opacity {get;init;}=1;
    public double Radius {get;init;}=12;
    public double Strength {get;init;}=.65;
    public double Width {get;init;}=4;
    public string Color {get;init;}="FFFFFF";
    public bool Hidden {get;init;}
    public bool Muted {get;init;}
    public double Shadow {get;init;}=.24;
    public double BackgroundBlur {get;init;}
    public bool BlurCamera {get;init;}
    public bool HideScreen {get;init;}
    public bool HideCamera {get;init;}
    public bool LockAspect {get;init;}=true;
    public bool Mirror {get;init;}
    public bool Sound {get;init;}
    public bool HasSourceAudio {get;init;}
    public VideoSound? VideoSound {get;init;}
    public AudioOrigin? Origin {get;init;}
    public Shape Shape {get;init;}
    public VideoFraming? Framing {get;init;}
    public Lens Lens {get;init;}=new();
    public Optics? Effects {get;init;}
    public TitleStyle Title {get;init;}=new();
    public AudioStyle Audio {get;init;}=new();
    public MotionEdits Html {get;init;}=new([],[]);
    public string? AttachedSound {get;init;}
    public double? MotionGain {get;init;}
    public Transition Transition {get;init;}=new();
    [JsonIgnore] public Lane Lane=>Kind switch
    {
        ElementKind.Zoom=>Lane.Zoom,ElementKind.Tilt=>Lane.Tilt,ElementKind.Title=>Lane.Title,
        ElementKind.Audio=>Lane.Audio,ElementKind.Music=>Lane.Music,ElementKind.Narration=>Lane.Narration,
        ElementKind.Video or ElementKind.Image or ElementKind.Html=>Lane.Overlay,_=>Lane.Effect
    };
    [JsonIgnore] public bool AudioOnly=>Kind is ElementKind.Audio or ElementKind.Music or ElementKind.Narration;
    [JsonIgnore] public bool IsLens=>Kind is ElementKind.Zoom or ElementKind.Tilt;
    [JsonIgnore] public bool Sticker=>Kind is ElementKind.Title or ElementKind.Image;
    [JsonIgnore] public bool EditableBox=>!IsLens&&!AudioOnly&&Kind!=ElementKind.ScreenEffect;
    [JsonIgnore] public double Length=>End-Start;
    [JsonIgnore] public string Label=>Name.Length>0?Name:Kind switch
    {
        ElementKind.Title=>Title.Text,ElementKind.Tilt=>"3D",ElementKind.Zoom=>$"{Lens.Amount:0.##}×",
        ElementKind.Spotlight=>"突出",ElementKind.Blur=>"柔化",ElementKind.Block=>"遮挡",ElementKind.Box=>"方框",
        ElementKind.Arrow=>"箭头",ElementKind.ScreenEffect=>"画面效果",_=>Path.GetFileNameWithoutExtension(File)??"素材"
    };
    public bool Active(double t)=>!Hidden&&t>=Start&&t<End;
    public Element Shift(double d)=>this with {Start=Start+d,End=End+d};
    public Element Trim(double start,double end)=>this with {Start=start,End=end,SourceIn=StillAt??Math.Max(0,SourceIn+(start-Start)*Speed)};
}

internal sealed record TrackState(Lane[] Locked,Lane[] Hidden)
{
    public bool Visible(Lane lane)=>!Hidden.Contains(lane);
    public bool CanEdit(Lane lane)=>!Locked.Contains(lane);
    public TrackState Toggle(Lane lane,bool locked)
    {
        var set=(locked?Locked:Hidden).ToHashSet();
        if(!set.Remove(lane))set.Add(lane);
        return locked?this with {Locked=set.ToArray()}:this with {Hidden=set.ToArray()};
    }
}

internal sealed record LibraryAsset(string Path,string Label="",double Start=0,double? End=null,Guid? Folder=null,MediaSourceInfo? Remote=null);

internal sealed partial record Movie
{
    public Element[] Items {get;init;}=[];
    public LibraryAsset[] Library {get;init;}=[];
    public MediaFolder[] Folders {get;init;}=[];
    internal MediaIndex Media=>new(Folders,Library);
    internal Movie Organize(MediaIndex index)=>this with{Library=index.Items,Folders=index.Folders};
    internal string? MediaLabel(string path)=>Array.Find(Library,a=>a.Path.Equals(path,StringComparison.OrdinalIgnoreCase))?.Label;
    public TrackState Tracks {get;init;}=new([],[]);
    public string Name {get;init;}="";
    public Layout StyleAt(int index)=>Scenes[index].Edit.Style?.Apply(View)??View;
    public Layout DisplayAt(int index)
    {
        var view=StyleAt(index);
        return view with {Camera=view.Camera&&Tracks.Visible(Lane.Camera),ShowCaptions=view.ShowCaptions&&Tracks.Visible(Lane.Caption),
            Hints=view.Hints with {Visible=view.Hints.Visible&&Tracks.Visible(Lane.Keys)},
            Zoom=Tracks.Visible(Lane.Zoom)?view.Zoom:1};
    }
    public Movie WithStyle(int index,Layout next)
    {
        if(Scenes[index].Edit.Style==null)return this with {View=next};
        return Update(index,Scenes[index].Edit with {Style=SceneStyle.From(next)});
    }
    public IEnumerable<Element> ActiveElements(double from,double to)=>Items.Where(e=>!e.Hidden&&Tracks.Visible(e.Lane)
        &&e.Start<to&&e.End>from).OrderBy(e=>e.Layer);
    public Movie Add(Element e)=>this with {Items=[..Items,e]};
    public Movie Set(int i,Element e)
    {
        var copy=(Element[])Items.Clone();copy[i]=e;return this with {Items=copy};
    }
    public Movie Drop(int i)=>this with {Items=[..Items[..i],..Items[(i+1)..]]};
    public Movie Insert(double time,params Scene[] insert)
    {
        if(insert.Length==0)return this;
        time=Math.Clamp(time,0,Length);
        var loc=Locate(time);
        var s=Scenes[loc.Index];
        double min=1d/s.Source.Video.Fps;
        Movie target=this;int index=loc.Index;
        if(loc.Local<min)time=loc.Offset;
        else if(s.Length-loc.Local<min){time=loc.Offset+s.Length;index++;}
        else {target=Split(time);index++;}
        double delta=insert.Sum(item=>item.Length);
        var result=target.WithScenes([..target.Scenes[..index],..insert,..target.Scenes[index..]]) with
            {Items=InsertItems(Items,time,delta).ToArray()};
        var crossing=Subtitles().Where(c=>c.Start<time-1e-6&&c.End>time+1e-6).ToArray();
        if(crossing.Length!=0&&insert.All(s=>s.Edit.Captions.Length==0))
            result=result.WithSubtitles(Subtitles().Select(c=>c.Start>=time-1e-6?c with{Start=c.Start+delta,End=c.End+delta}:
                c.End>time+1e-6?c with{End=c.End+delta}:c));
        return result;
    }
    public Movie Freeze(double at,double duration=2)
    {
        var pos=Locate(at);
        var scene=Scenes[pos.Index];
        var still=scene.Edit.FreezeAt??Math.Clamp(pos.Source,0,Math.Max(0,scene.Source.Video.Duration-1d/scene.Source.Video.Fps));
        var cut=new Cut(0,duration,1,0,[],[],[],true){FreezeAt=still,Style=scene.Edit.Style};
        return Insert(at,new Scene(scene.Source,cut));
    }
    private static Element[] Ripple(Element[] elements,IReadOnlyList<SpanTime> kept)
    {
        var result=new List<Element>();
        foreach(var e in elements)
        {
            double cursor=0;
            foreach(var span in kept)
            {
                double a=Math.Max(span.Start,e.Start),b=Math.Min(span.End,e.End);
                if(b-a>=.001)result.Add(e.Trim(a,b).Shift(cursor-span.Start));
                cursor+=span.Length;
            }
        }
        return result.ToArray();
    }
}
