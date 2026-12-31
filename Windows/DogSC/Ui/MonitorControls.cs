using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using static DogSC.Windows.StudioKit;

namespace DogSC.Windows;

public partial class MainWindow
{
    private double viewRate=1,listenVolume=1,lastVolume=1;
    private bool loop,gridLines,wideStage;
    private GridLength oldHeight;
    private WindowState oldState;
    private FrameworkElement? quality,volumeTools,gridButton,addLayer,frameButton,wideButton;
    private Button? ratio,rateButton,repeatButton;
    private Slider? level;
    private static readonly (string Name,double Value)[] Ratios=
        [("适应",0),("16:9",16d/9),("4:3",4d/3),("9:16",9d/16),("1:1",1),("3:4",.75),("2.39:1",2.39),("1:2.39",1/2.39)];
    internal static string RatioText(double aspect)=>Ratios.FirstOrDefault(a=>Math.Abs(a.Value-aspect)<.0001).Name??"自定义";
    private void SetupMonitor()
    {
        void Frame(UIElement e)=>Framing.Children.Add(e);
        void Extra(UIElement e)=>MonitorRight.Children.Add(e);
        Scrub.Changed+=p=>{if(Idle&&movie!=null){Pause();Seek(movie.Length*p);}};
        Frame(Divider());
        ratio=Sky.Button("画布比例",CanvasRatio,"Bare");
        ratio.Width=66;Frame(ratio);
        Frame(frameButton=Sky.Icon("crop","裁剪素材",()=>Inspect(Pane.Crop),17,32).Tone("Muted"));
        Frame(addLayer=Sky.Icon("plus","在播放头添加",()=>AddMenu(addLayer!),16,30).Tone("Muted"));
        Frame(gridButton=Sky.Icon("grid","构图参考线",()=>
        {
            gridLines=!gridLines;UpdateMonitor();DrawSelection();
        },16,31));
        rateButton=Sky.Button("1×",()=>
        {
            Options(rateButton!,new[]{.25,.5,.75,1,1.25,1.5,1.75,2}.Select(speed=>new OptionRow($"{speed:0.##}×",()=>
            {
                viewRate=speed;UpdateMonitor();
                if(movie!=null){Seek(position);if(playing)SyncAux(true);}
            },Selected:speed==viewRate)),154,true,"预览倍速");
        },"Bare");
        rateButton.Width=47;rateButton.ToolTip="预览倍速，不改变片段时长";
        Extra(rateButton);
        repeatButton=Sky.Icon("repeatPlayback","循环播放",()=>{loop=!loop;UpdateMonitor();},17,30);
        Extra(repeatButton);
        var smooth=Sky.Segments(["流畅","原画"],Prefs.SmoothPreview?0:1,i=>
        {
            Prefs.SmoothPreview=i==0;Prefs.Save();FitPreview();QueuePausedPreview();
        },28);
        smooth.Width=84;
        Extra(quality=Sky.Row(Divider(8),smooth,Divider(8)));
        Extra(wideButton=Sky.Icon("wideMonitor","扩大监视器    Tab",ToggleWide,17,30).Tone("Muted"));
        Extra(focusTool=Sky.Icon("expand","专注预览",FullPreview,17,30).Tone("Muted"));
        var speaker=Sky.Icon("speaker","试听静音",()=>
        {
            if(level==null)return;
            if(listenVolume==0)level.Value=Math.Max(.05,lastVolume);
            else {lastVolume=listenVolume;level.Value=0;}
        },17,27);
        level=StudioKit.Slider(0,1,1,v=>
        {
            listenVolume=v;
            if(assetPlaying&&Interactive)sourcePlayer.Volume=v;
            if(effectSession!=null&&Interactive)effectPlayer.Volume=v*effectLevel;
            speaker.Content=new Symbol(v<=0?"speakerOff":"speaker",17,"Muted");
            if(movie!=null)SyncAux(false);
        });
        level.Width=78;level.ToolTip="监听音量，不影响导出";
        Extra(volumeTools=Sky.Row(Divider(8),speaker,level));
        UpdateMonitor();
    }
    private void UpdateMonitor()
    {
        if(ratio==null)return;
        ratio.Content=Sky.Row(new Symbol("aspect",16,"Muted"),Sky.Label(RatioText(movie?.View.Aspect??0),13,"Accent",true).Space(5));
        repeatButton!.Tone(loop?"Accent":"Muted");
        rateButton!.Content=Sky.Label($"{viewRate:0.##}×",13,"Body",true);
        gridButton!.Tone(gridLines?"Accent":"Muted");
        wideButton!.Tone(wideStage?"Accent":"Muted");
        if(level!=null)level.Value=listenVolume;
    }
    private void UpdatePlayButton()
    {
        PlayButton.Content=new Border{Width=36,Height=36,CornerRadius=new CornerRadius(18),
            Child=new Symbol(playing?"pause":"play",18,Sky.Dark?"Sheet":"Tools").Space(playing?0:2)}.Paint("Ink");
    }
    private void MonitorSize(object sender,SizeChangedEventArgs e)=>RefreshMonitorLayout();
    private void RefreshMonitorLayout()
    {
        if(quality==null)return;
        double w=Monitor.ActualWidth;
        bool two=w<928,small=w<625,mini=w<397;
        Transport.Margin=new Thickness(w<645?8:22,0,w<645?8:22,6);
        SecondaryRow.Height=new(two?34:0);
        if(two)
        {
            if(Framing.Parent==MonitorLeft)
            {
                MonitorLeft.Children.Remove(Framing);
                Transport.Children.Add(Framing);
            }
            Grid.SetRow(Framing,2);
            Framing.HorizontalAlignment=HorizontalAlignment.Left;
            Grid.SetRow(MonitorRight,2);
            Playback.HorizontalAlignment=w<454?HorizontalAlignment.Right:HorizontalAlignment.Center;
        }
        else
        {
            if(Framing.Parent!=MonitorLeft)
            {
                Transport.Children.Remove(Framing);MonitorLeft.Children.Add(Framing);
            }
            Grid.SetRow(MonitorRight,1);Playback.HorizontalAlignment=HorizontalAlignment.Center;
        }
        quality.Visibility=Visible(!small);
        volumeTools!.Visibility=Visible(w>=494);
        wideButton!.Visibility=Visible(!mini);
        gridButton!.Visibility=Visible(!mini);
        addLayer!.Visibility=Visible(!mini);
        TimeLabel.FontSize=mini?11:w<455?13:15;
        frameButton!.Visibility=Visible(w>285);
        if(w<286)Framing.Visibility=Visibility.Collapsed;else Framing.Visibility=Visibility.Visible;
    }
    private void CanvasRatio()
    {
        if(movie==null)return;
        var rows=Ratios.Select(r=>new OptionRow(r.Name,()=>SetRatio(r.Value),
            "aspect",Selected:Math.Abs(movie.View.Aspect-r.Value)<.0001)).ToList();
        rows.Add(new("自定义…",()=>Prompt(ratio!,"自定义画布比例","16:9",text=>
        {
            var parts=text.Replace('：',':').Split(':','/','×','x');
            if(parts.Length==2&&double.TryParse(parts[0],out double a)&&double.TryParse(parts[1],out double b)
                &&a>0&&b>0&&a/b is >=.125 and <=8)SetRatio(a/b);
            else Notify("请输入宽高比，如 16:9，范围为 1:8 至 8:1。");
        },"应用"),"pencil",Selected:RatioText(movie.View.Aspect)=="自定义"));
        Options(ratio!,rows,206,true,"画布比例");
    }
    private void SetRatio(double value)
    {
        if(movie==null)return;
        Apply(movie with {View=movie.View with {Aspect=value}},position,"已更新画布比例。");
    }
    private void ToggleWide()
    {
        if(previewOnly)return;
        wideStage=!wideStage;
        if(wideStage){oldHeight=TrackSpace.Height;TrackSpace.Height=new(144);}
        else TrackSpace.Height=oldHeight;
        UpdateMonitor();
    }
    private void FullPreview()
    {
        if(movie==null)return;
        previewOnly=!previewOnly;
        if(previewOnly)
        {
            oldState=WindowState;
            oldHeight=TrackSpace.Height;
            TrackSpace.MinHeight=0;TrackSpace.Height=new(0);
            FrameRoot.RowDefinitions[0].Height=new(0);Bench.ColumnDefinitions[0].Width=new(0);
            Drawer.Visibility=Details.Visibility=ShowInspector.Visibility=TimelinePanel.Visibility=Visibility.Collapsed;
            Stage.Margin=new Thickness(0);
            WindowState=WindowState.Maximized;
            Monitor.Background=Brushes.Black;
            Transport.Visibility=Visibility.Collapsed;
            Notify("按 Esc 返回剪辑台，空格播放或暂停。");
        }
        else
        {
            Monitor.Background=null;Stage.Margin=new Thickness(12,10,12,0);
            Transport.Visibility=TimelinePanel.Visibility=Visibility.Visible;
            TrackSpace.MinHeight=140;TrackSpace.Height=oldHeight;
            FrameRoot.RowDefinitions[0].Height=new(51);Bench.ColumnDefinitions[0].Width=new(60);
            Drawer.Visibility=Visible(drawer!=DrawerPage.None);
            SetInspector(inspectorVisible);WindowState=oldState;
        }
        WindowChrome.GetWindowChrome(this).CaptionHeight=previewOnly?0:50;
        AdaptChrome();DrawSelection();
    }
    private void EndPlayback(double end)
    {
        if(voiceBusy){_=FinishVoiceAsync(true);return;}
        var range=Rail.Range;
        Pause();
        if(loop&&movie!=null){Seek(range?.Start??0);auditionEnd=range?.End;StartPlayback();}
        else Seek(end);
    }
}
