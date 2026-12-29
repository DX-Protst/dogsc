using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace DogSC.Windows;

/// A transparent hit-test surface leaves the actual editing controls operable during the tour.
public sealed class LessonShade:FrameworkElement
{
    internal Rect FocusBox {get;private set;}
    internal void FocusOn(Rect next)
    {
        if(next==FocusBox)return;
        FocusBox=next;InvalidateVisual();
    }
    protected override void OnRender(DrawingContext g)
    {
        if(FocusBox.IsEmpty)return;
        var cutout=new RectangleGeometry(FocusBox,10,10);
        var rest=new CombinedGeometry(GeometryCombineMode.Exclude,new RectangleGeometry(new Rect(RenderSize)),cutout);
        g.DrawGeometry(new SolidColorBrush(Color.FromArgb(104,9,15,25)),null,rest);
        g.DrawGeometry(null,new Pen(Sky.Ink("Accent"),2),cutout);
    }
}
internal sealed class EditorLesson:FrameworkElement
{
    private readonly int page;
    private readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(1000d/30)};
    private long start;
    public EditorLesson(int index)
    {
        page=index;Width=258;Height=82;Cursor=Cursors.Hand;ToolTip="重播演示";
        timer.Tick+=(_,_)=>{InvalidateVisual();if(Environment.TickCount64-start>4100)timer.Stop();};
        Loaded+=(_,_)=>Replay();
        MouseLeftButtonDown+=(_,_)=>Replay();
        Unloaded+=(_,_)=>timer.Stop();
    }
    private void Replay(){start=Environment.TickCount64;if(Sky.Motion)timer.Start();InvalidateVisual();}
    protected override void OnRender(DrawingContext g)
    {
        double t=Sky.Motion?Math.Clamp((Environment.TickCount64-start)/3700d,0,1):1;
        static double Ease(double t){t=Math.Clamp(t,0,1);return t*t*(3-2*t);}
        double p=Ease((t-.1)/.58);
        void Box(double x,double y,double w,double h,string fill,double r=4)=>
            g.DrawRoundedRectangle(Sky.Ink(fill),null,new Rect(x,y,Math.Max(0,w),h),r,r);
        void Icon(string icon,double x,double y,int size=15,string color="Muted")=>Symbol.Draw(g,icon,Sky.Ink(color),new(x,y,size,size));
        void Preview(double x,double y,double w,double h)
        {
            Box(x,y,w,h,"Wash",5);
            Box(x+5,y+4,w-10,h-8,"Tools",3);
            Box(x+10,y+8,Math.Max(0,w*.36),3,"Accent",1.5);
            Box(x+10,y+15,Math.Max(0,w*.58),2,"Rail",1);
        }
        Box(0,0,258,82,"Well",9);
        switch(page)
        {
            case 0:
                Box(9,8,71,66,"Tools");
                Icon("mediaLibrary",20,15);
                Preview(91,9,73,36);
                Box(91,51,156,22,"Rail");
                Box(92,52,69,20,"Sheet");
                Preview(19+145*p,36+12*p,50+28*p,32-6*p);
                Icon("cursor",47+145*p,52+12*p,15,"Ink");break;
            case 1:
                Preview(56,8,146,66);
                Box(150-73*p,44-25*p,40,21,"Accent",6);
                Icon("camera",162-73*p,47-25*p,15,"Inverse");
                Icon("cursor",178-73*p,54-25*p,16,"Ink");break;
            case 2:
                Preview(12+p*10,10+p*8,135-p*20,62-p*16);
                Box(158,8,89,66,"Tools");
                for(int i=0;i<3;i++){Box(167,19+18*i,70,3,"Rail");Box(166+(i==1?60*p:20),16+18*i,9,9,"Accent",6);}
                Icon("cursor",170+60*p,39,15,"Ink");break;
            case 3:
                Box(10,19,238,45,"Rail");
                Preview(90-77*p,22,75,39);Preview(169-77*p,22,75,39);
                Box(12+156*p,22-9*Math.Sin(p*Math.PI),75,39,"Accent");
                Icon("move",40+156*p,37,16,"Inverse");break;
            case 4:
                double gap=Ease((t-.45)*3),remove=Ease((t-.65)*3);
                Box(12,23,83,36,"Sheet");
                if(remove<1)Box(95+4*gap,23-16*remove,59*(1-remove),36,"Wash");
                Box(154+8*gap-67*remove,23,82,36,"Sheet");
                Box(95,12,2,56,"Accent");
                Icon("scissors",88+61*gap,29,18,"Accent");break;
            case 5:
                Box(45,9,168,64,"Tools");
                Icon("lightning",57,20,16,"Accent");
                for(int i=0;i<3;i++)Box(82+i*40,20,37,14,i==1?"Accent":"Hot");
                Box(57,48,143,8,"Rail");Box(57,48,143*p,8,"Accent");break;
            default:
                Preview(25,11,105,60);Box(141,11,92,60,"Tools");
                Box(152,23,68,4,"Rail");Box(152,33,52,4,"Rail");
                Box(166,44,54,20,"Accent");
                Icon(t>.65?"check":"arrowUpRight",185,47,14,"Inverse");break;
        }
    }
}

public partial class MainWindow
{
    private FloatingCard? lessonCard;
    private FrameworkElement? lessonAnchor;
    private int lessonIndex;
    private Rect lessonBounds=Rect.Empty;
    private static readonly (string Title,string Detail,string Icon)[] lessons=[
        ("把素材放进时间线","从左侧导入素材，双击插入或拖到目标位置。点按当前栏目可以收起面板。","mediaLibrary"),
        ("在监视器里调整构图","拖动画面里的镜头或图层调整位置。在进度条下方更改全片比例，点裁剪后拖动边角，回车完成。","editorLayout"),
        ("看清正在调整的范围","选中画面段，切到「画布」调整这一段的背景和边距。画布比例会应用到全片。","sliders"),
        ("安排片段的顺序","拖动片段重新排序，拖两端修剪。点时间尺定位播放头，空格播放或暂停。","film"),
        ("留下需要的部分","S 在播放头切开，D 删除选中内容。Q 向前修剪，W 向后修剪。按 Ctrl + Z 撤销。","scissors"),
        ("提前准备导出","在这里设置画质和编码，查看预渲染进度。可存为新项目的默认值，也可直接导出。","lightning"),
        ("保存成片","选择文件名和保存位置。剪辑会保存在项目里，导出的视频可以单独分享。","arrowUpRight")];
    private async void OfferLesson()
    {
        if(Prefs.SeenEditor||!Interactive)return;
        await Task.Delay(370);
        if(IsVisible&&movie!=null&&!Prefs.SeenEditor&&lessonCard==null)ShowLesson(Math.Clamp(Prefs.EditorStep,0,lessons.Length-1));
    }
    private void RestartLessons()
    {
        Pause();EndLesson(false);
        Prefs.SeenEditor=Prefs.SeenRecorder=false;Prefs.EditorStep=0;Prefs.Save();
        Home(true);
    }
    private bool LessonKey(KeyEventArgs e)
    {
        if(lessonCard==null||Keyboard.Modifiers!=ModifierKeys.None)return false;
        if(e.Key==Key.Escape)EndLesson(true);
        else if(e.Key is Key.Left or Key.Right or Key.Enter)
            ShowLesson(Math.Max(0,lessonIndex+(e.Key==Key.Left?-1:1)));
        else return false;
        return e.Handled=true;
    }
    internal FloatingCard? ShowLesson(int index)
    {
        if(index>=lessons.Length){EndLesson(true);return null;}
        EndLesson(false);
        lessonIndex=Prefs.EditorStep=index;
        var lesson=lessons[index];
        if(index==2&&!inspectorVisible)SetInspector(true);
        lessonAnchor=index switch{0=>Tabs,1=>Transport,2=>Details,3=>Rail,4=>TrimTools,5=>ExportPrefs,_=>ExportButton};
        if(lessonAnchor.Visibility!=Visibility.Visible)lessonAnchor=TimelinePanel;
        var card=lessonCard=new FloatingCard(296){Owner=this,ShowActivated=false,Topmost=false};
        var back=Sky.Button("上一步",()=>ShowLesson(Math.Max(0,index-1)),"Tool");
        back.Visibility=Visible(index>0);back.Height=29;
        var next=Sky.Button(index==lessons.Length-1?"完成":"下一步",()=>ShowLesson(index+1),"Primary");
        next.Height=29;
        var top=Sky.Pair(Sky.Row(new Symbol(lesson.Icon,18,"Accent").Space(0,0,7),Sky.Label(lesson.Title,14,"Ink",true)),
            Sky.Icon("close","跳过引导",()=>EndLesson(true),15,24),28);
        var bottom=Sky.Pair(Sky.Label($"{index+1} / {lessons.Length}",12,"Muted"),Sky.Row(back,next.Space(7)),30);
        card.Face.Child=Sky.Column(top,new EditorLesson(index).Space(0,9,0,10),Sky.Hint(lesson.Detail,12).Space(0,0,0,12),bottom).Space(17,12,17,13);
        card.PreviewKeyDown+=(_,e)=>LessonKey(e);
        LessonLight.Visibility=Visibility.Visible;UpdateLayout();
        card.DockTo(lessonAnchor,index is 3 or 4,10);LayoutUpdated+=PositionLesson;
        LocationChanged+=MoveLesson;
        PositionLesson(null,EventArgs.Empty);return card;
    }
    private void MoveLesson(object? sender,EventArgs args)
    {lessonBounds=Rect.Empty;PositionLesson(sender,args);}
    private void PositionLesson(object? sender,EventArgs args)
    {
        if(lessonAnchor==null||lessonCard==null||!IsVisible||!lessonAnchor.IsVisible||!lessonCard.IsVisible)return;
        var origin=lessonAnchor.TranslatePoint(new(0,0),LessonLight);
        var next=new Rect(origin,lessonAnchor.RenderSize);
        if(next==lessonBounds)return;
        lessonBounds=next;
        next.Inflate(3,3);next.Intersect(new Rect(4,4,Math.Max(0,LessonLight.ActualWidth-8),Math.Max(0,LessonLight.ActualHeight-8)));
        LessonLight.FocusOn(next);
        if(!Interactive)return;
        if(lessonIndex is 0 or 2)
        {
            var dpi=VisualTreeHelper.GetDpi(this);
            var corner=LessonLight.PointToScreen(new Point(0,0));
            lessonCard.Left=corner.X/dpi.DpiScaleX+(lessonIndex==0?lessonBounds.Right-4:lessonBounds.Left-lessonCard.Width+4);
            lessonCard.Top=corner.Y/dpi.DpiScaleY+Math.Clamp(lessonBounds.Top+(lessonBounds.Height-lessonCard.ActualHeight)*.5,0,Math.Max(0,ActualHeight-lessonCard.ActualHeight));
        }
        else lessonCard.PlaceNear(lessonAnchor,lessonIndex is 3 or 4,10);
    }
    internal void EndLesson(bool seen)
    {
        if(lessonCard==null)return;
        LayoutUpdated-=PositionLesson;LocationChanged-=MoveLesson;
        var closing=lessonCard;lessonCard=null;lessonAnchor=null;lessonBounds=Rect.Empty;
        LessonLight.Visibility=Visibility.Collapsed;closing.Close();
        if(seen){Prefs.SeenEditor=true;Prefs.EditorStep=0;}
        Prefs.Save();
    }
}
