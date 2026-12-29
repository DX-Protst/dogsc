using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace DogSC.Windows;

internal sealed class MemoWindow : FloatingCard
{
    private readonly Preferences prefs;
    private readonly TextBox notes=new(){AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,MinHeight=145,MaxLength=50000,
        BorderThickness=new Thickness(0),Padding=new Thickness(12),Background=Brushes.Transparent};
    private readonly ScrollViewer scroll=new(){VerticalScrollBarVisibility=ScrollBarVisibility.Hidden,Visibility=Visibility.Collapsed};
    private readonly TextBlock reader=Sky.Label("",28);
    private readonly Button start;
    private readonly DispatcherTimer tick=new(){Interval=TimeSpan.FromMilliseconds(24)};
    private readonly DispatcherTimer debounce=new(){Interval=TimeSpan.FromMilliseconds(600)};
    private readonly Border sheet=new(){CornerRadius=new CornerRadius(14)};
    private static string PathName=>Path.Combine(Preferences.Root,"recorder-notes.txt");
    internal static string Draft {get;private set;}="";
    private long last;
    private bool running;
    public MemoWindow(Preferences settings) :base(470,340)
    {
        prefs=settings;
        Title="DogSC · 备忘录";
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        Face.Background=Brushes.Transparent;
        var body=new Grid();
        Face.Child=body;
        sheet.Paint("Raised");
        body.Children.Add(sheet);
        var frame=new DockPanel{Margin=new Thickness(14,10,14,13)};
        body.Children.Add(frame);
        var heading=Sky.Pair(Sky.Row(new Symbol("recNote",17,"Mark"),Sky.Label("备忘录",14,"Ink",true).Space(6)),
            Sky.Row(Sky.Icon("mirror","水平镜像",()=>{prefs.MirrorPrompt=!prefs.MirrorPrompt;ApplyLook();}),
                Sky.Icon("close","关闭",Close)),32);
        heading.MouseLeftButtonDown+=(_,e)=>Sky.Drag(this,e);
        heading.Background=Brushes.Transparent;
        DockPanel.SetDock(heading,Dock.Top);frame.Children.Add(heading);
        Slider Slider(double minimum,double maximum,double value,Action<double> update,double width)
        {
            var slider=new Slider{Width=width,Minimum=minimum,Maximum=maximum,Value=value,Margin=new Thickness(7,0,7,0)};
            slider.ValueChanged+=(_,_)=>{update(slider.Value);ApplyLook();};
            return slider;
        }
        start=Sky.Button("滚动",Toggle,"Primary","play",12);
        start.Width=76;
        var toolbar=Sky.Pair(Sky.Row(Sky.Label("速度",11,"Muted"),Slider(5,140,prefs.PromptSpeed,x=>prefs.PromptSpeed=x,62),
            Sky.Label("字号",11,"Muted"),Slider(16,66,prefs.PromptSize,x=>prefs.PromptSize=x,62),
            Sky.Label("背景",11,"Muted"),Slider(20,100,prefs.PromptOpacity*100,x=>prefs.PromptOpacity=x/100,62)),start);
        DockPanel.SetDock(toolbar,Dock.Bottom);
        frame.Children.Add(toolbar);
        reader.TextTrimming=TextTrimming.None;reader.TextWrapping=TextWrapping.Wrap;reader.Margin=new Thickness(8,84,8,160);
        scroll.Content=reader;
        var center=new Grid{Margin=new Thickness(0,9,0,9)};
        center.Children.Add(notes);center.Children.Add(scroll);
        frame.Children.Add(center);
        if(Application.Current is App && File.Exists(PathName))
        {
            try {if(new FileInfo(PathName).Length<300_000)Draft=File.ReadAllText(PathName);}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException){ }
        }
        notes.Text=Draft;
        notes.ToolTip="输入文字后点「滚动」，草稿只保存在本机。";
        notes.TextChanged+=(_,_)=>{Draft=notes.Text;debounce.Stop();debounce.Start();};
        debounce.Tick+=(_,_)=>Save();
        tick.Tick+=(_,_)=>{
            long now=Environment.TickCount64;
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset+prefs.PromptSpeed*Math.Min(120,now-last)/1000d);
            last=now;
            if(scroll.ScrollableHeight>0&&scroll.VerticalOffset>=scroll.ScrollableHeight-.1)Toggle();
        };
        Closed+=(_,_)=>{tick.Stop();Save();};
        PreviewKeyDown+=(_,e)=>
        {
            if(e.Key==Key.Escape){if(running)Toggle();else Close();e.Handled=true;}
            else if(e.Key==Key.Space && running){Toggle();e.Handled=true;}
        };
        ApplyLook();
    }
    private void ApplyLook()
    {
        sheet.Opacity=Math.Clamp(prefs.PromptOpacity,.2,1);
        notes.FontSize=Math.Clamp(prefs.PromptSize,16,66);
        reader.FontSize=notes.FontSize;
        reader.LineHeight=reader.FontSize*1.52;
        reader.RenderTransformOrigin=new Point(.5,.5);
        reader.RenderTransform=new ScaleTransform(prefs.MirrorPrompt?-1:1,1);
    }
    private void Save()
    {
        debounce.Stop();prefs.Save();
        if(Application.Current is not App)return;
        try{Directory.CreateDirectory(Preferences.Root);File.WriteAllText(PathName,Draft);}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){Title="草稿未保存";}
    }
    private void Toggle()
    {
        if(!running && string.IsNullOrWhiteSpace(notes.Text)){notes.Focus();return;}
        running=!running;
        start.Content=running?"暂停":"继续";
        notes.Visibility=running?Visibility.Collapsed:Visibility.Visible;
        scroll.Visibility=running?Visibility.Visible:Visibility.Collapsed;
        if(running)
        {
            if(reader.Text!=notes.Text || scroll.VerticalOffset>=scroll.ScrollableHeight-.1)scroll.ScrollToTop();
            reader.Text=notes.Text;
            last=Environment.TickCount64;
            tick.Start();
        }
        else{tick.Stop();notes.ScrollToVerticalOffset(Math.Max(0,scroll.VerticalOffset-72));}
    }
    public void Open(FrameworkElement? anchor=null,bool auto=false)
    {
        if(!Protect())throw new InvalidOperationException("系统无法从录屏中排除提词器。");
        if(anchor==null)Show();else DockTo(anchor);
        if(auto)Toggle();else notes.Focus();
    }
}
