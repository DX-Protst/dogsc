using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace DogSC.Windows;

internal sealed partial class RecorderIsland : FloatingCard
{
    private readonly MainWindow host;
    private Preferences P => host.Prefs;
    private readonly Grid layout = new();
    private readonly Grid modes = new(){Width=54,Height=34,ClipToBounds=true};
    private readonly Button source, mic, camera, speaker, more, take;
    private HintState lastHint=HintState.Off;
    private readonly Button timerButton,liveMic,note,pause,tools,stop,keyStatus;
    private readonly TextBlock elapsed=Sky.Label("00:00",16,"Ink",true);
    private readonly Border lamp=new(){Width=16,Height=16,CornerRadius=new CornerRadius(8)};
    private readonly Border grip=new(){Width=23,Cursor=Cursors.SizeAll,Background=Brushes.Transparent};
    private readonly StackPanel standby, live;
    private readonly StackPanel inputs;
    private readonly Grid pill=new();
    private readonly TextBlock countdown=Sky.Label("",14,"Ink",true);
    private readonly Border highlight=new(){IsHitTestVisible=false,CornerRadius=new CornerRadius(12),
        BorderThickness=new Thickness(1.8),Visibility=Visibility.Collapsed,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top};
    private bool compact,paused,busy,finished,hasMic;
    private int state; // 0 prepare, 1 countdown or busy, 2 live
    private FlyCard? pop;
    private FloatingCard? shortcut,guide;
    private MemoWindow? memo;
    private int guideStep;
    private readonly DispatcherTimer resize=new(){Interval=TimeSpan.FromMilliseconds(12)};
    private static readonly string[] Names=["屏幕","窗口","区域","设备","相机"];
    private static readonly string[] Glyphs=["recScreen","recWindow","recRegion","recPhone","recCamera"];
    internal string ModeName=>Names[(int)P.Mode];
    internal Button TakeButton=>take;
    internal Button TimerButton=>timerButton;
    internal Button PauseButton=>pause;
    internal Button StopButton=>stop;
    internal bool IsCompact=>compact;
    internal string? ProjectName {get;set;}

    public RecorderIsland(MainWindow host) :base(358,56)
    {
        this.host=host;
        Title="DogSC · 录制条";
        var work=SystemParameters.WorkArea;
        Left=work.Left+(work.Width-Width)*.5;Top=work.Top+(work.Height-Height)*.65;
        WindowStartupLocation=WindowStartupLocation.Manual;
        ShowInTaskbar=true;
        Face.Child=layout;
        Face.BorderThickness=new Thickness(0);
        layout.ClipToBounds=true;
        source=Sky.Button("录制模式",()=>Roll(1),"Bare");
        source.Width=90;source.Height=40;
        source.Content=Sky.Row(modes,new Symbol("recArrows",20,"Muted").Space(1,0,1)).Space(6,0,2);
        source.PreviewMouseLeftButtonDown+=(_,e)=>
        {
            Point at=e.GetPosition(source);
            if(at.X>=source.ActualWidth-28 && at.Y<source.ActualHeight/2){e.Handled=true;Roll(-1);}
        };
        source.MouseWheel+=(_,e)=>{e.Handled=true;if(e.Delta!=0)Roll(-Math.Sign(e.Delta));};
        source.ToolTip="上箭头选上一项，其他位置选下一项，也可滚动切换";
        for(int i=0;i<Names.Length;i++)modes.Children.Add(Sky.Row(new Symbol(Glyphs[i],18,"Accent"),Sky.Label(Names[i],13,"Ink",true).Space(8)));
        mic=Sky.Icon("recMic","麦克风",()=>Input(0),16,44);
        camera=Sky.Icon("recCamera","摄像头",CameraAction,16,44);
        speaker=Sky.Icon("recSpeaker","系统声音",SoundAction,16,44);
        more=Sky.Icon("recDots","录制设置",Options,15,44).Tone("Muted");
        inputs=Sky.Row(mic,camera,speaker);
        take=ActionKey(false,()=>host.SelectAndRecord());
        standby=Sky.Row(source.Space(8),new Border{Height=20,Width=1}.Paint("Rule").Space(5),inputs,more,take.Space(11));
        standby.HorizontalAlignment=HorizontalAlignment.Left;
        layout.Children.Add(standby);

        var led=new Grid{Width=24,Height=24};
        led.Children.Add(new Border{CornerRadius=new CornerRadius(12),Opacity=.08}.Paint("Accent"));
        led.Children.Add(lamp.Paint("Wash"));
        led.Children.Add(new Border{CornerRadius=new CornerRadius(4),Width=8,Height=8}.Paint("Accent"));
        timerButton=Sky.Button("收起录制条",ToggleCompact,"Bare");
        timerButton.Content=Sky.Row(led,elapsed.Space(5));
        timerButton.ToolTip="点按计时器收起或展开";
        timerButton.Width=90;timerButton.Height=36;timerButton.HorizontalContentAlignment=HorizontalAlignment.Left;timerButton.Padding=new Thickness(6,0,0,0);
        liveMic=Sky.Icon("recMicOff","麦克风",host.LiveMicrophone,16,32);
        note=Sky.Icon("recNote","备忘录与提词",ToggleMemo,15,32).Tone("Muted");
        pause=Sky.Icon("recPause","暂停",()=>host.TogglePause(),14,32);
        tools=Sky.Icon("recDots","更多操作",LiveMenu,14,32).Tone("Muted");
        keyStatus=Sky.Icon("keyboard","键盘提示",()=>{ },15,22);
        keyStatus.IsHitTestVisible=false;
        stop=ActionKey(true,()=>host.FinishCapture());
        live=Sky.Row(timerButton.Space(8),keyStatus,liveMic, note,pause.Space(3),tools.Space(2),stop.Space(6));
        live.HorizontalAlignment=HorizontalAlignment.Left;
        layout.Children.Add(live);

        var close=Sky.Icon("close","取消录制   Esc",host.CancelStart,15,26);
        var skip=Sky.Button("跳过",host.SkipCountdown,"Soft");
        skip.Height=27;
        pill.Children.Add(Sky.Row(close,countdown.Space(7,0,12),skip));
        pill.HorizontalAlignment=HorizontalAlignment.Center;
        layout.Children.Add(pill);
        grip.Child=new Symbol("grip",19,"Mark"){Opacity=.72};
        grip.HorizontalAlignment=HorizontalAlignment.Right;
        grip.MouseLeftButtonDown+=(_,e)=>{Dismiss();Sky.Drag(this,e);e.Handled=true;};
        grip.ToolTip="拖动录制条";
        layout.Children.Add(grip);
        highlight.SetResourceReference(Border.BorderBrushProperty,"Accent");
        layout.Children.Add(highlight);
        LocationChanged+=(_,_)=>{shortcut?.PlaceNear(Face);guide?.PlaceNear(Face,true);};
        PreviewKeyDown+=OnKey;
        Closing+=(_,e)=>
        {
            if(finished)return;
            e.Cancel=true;
            if(state==2)host.FinishCapture();else if(state==1)host.CancelStart();else host.LeaveBar();
        };
        Standby();
    }

    private static Button ActionKey(bool stopping,Action click)
    {
        var b=Sky.Button(stopping?"停止录制":"开始录制",click,"Bare");
        b.Height=b.Width=stopping?36:38;
        var face=new Border{CornerRadius=stopping?new(10):new(11,19,19,11)}.Paint("Accent");
        face.Child=new Symbol(stopping?"recordStop":"record",stopping?20:22,"Inverse");
        b.Content=face;
        b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        face.Width=b.Width;face.Height=b.Height;
        b.ToolTip=stopping?"停止录制    回车":"开始录制    回车或空格";
        b.MouseEnter+=(_,_)=>face.Opacity=.89;
        b.MouseLeave+=(_,_)=>face.Opacity=1;
        return b;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if(Keyboard.FocusedElement is TextBoxBase or ComboBox || e.IsRepeat)return;
        if(e.KeyboardDevice.Modifiers==ModifierKeys.Control && e.Key==Key.OemComma)
        {host.Settings(this);e.Handled=true;return;}
        if(e.KeyboardDevice.Modifiers==ModifierKeys.Control && e.Key==Key.O && state==0)
        {host.PickFromShell();e.Handled=true;return;}
        if(e.KeyboardDevice.Modifiers!=ModifierKeys.None)return;
        if(guide!=null&&e.Key is Key.Left or Key.Right or Key.Enter or Key.Escape)
        {
            e.Handled=true;
            if(e.Key==Key.Escape)EndGuide();else Tour(e.Key==Key.Left?Math.Max(0,guideStep-1):guideStep+1);
            return;
        }
        switch(state,e.Key)
        {
            case (0,Key.Up or Key.Left): Roll(-1);break;
            case (0,Key.Down or Key.Right): Roll(1);break;
            case (0,Key.Escape): host.LeaveBar();break;
            case (0,Key.Enter or Key.Space):host.SelectAndRecord();break;
            case (1,Key.Enter):host.SkipCountdown();break;
            case (1,Key.Escape):host.CancelStart();break;
            case (2,Key.Enter):if(!busy)host.FinishCapture();break;
            case (2,Key.Space):if(!busy)host.TogglePause();break;
            default:return;
        }
        e.Handled=true;
    }

    internal void Roll(int delta)
    {
        if(state!=0)return;
        Dismiss();
        P.Mode=(SourceMode)(((int)P.Mode+delta+Names.Length)%Names.Length);
        P.Save();
        RefreshFace(delta);
    }

    internal void RefreshFace(int direction=0)
    {
        for(int i=0;i<Names.Length;i++)
        {
            var face=(StackPanel)modes.Children[i];
            int offset=i-(int)P.Mode;
            if(offset>2)offset-=5;
            if(offset< -2)offset+=5;
            double distance=offset*30;
            var travel=face.RenderTransform as TranslateTransform;
            var old=travel?.Y??distance;
            travel=new TranslateTransform(0,distance);
            face.RenderTransform=travel;
            double alpha=face.Opacity;
            face.Opacity=offset==0?1:0;
            if(direction!=0 && Sky.Motion && (offset==0 || Math.Abs(old)<=30))
            {
                var duration=TimeSpan.FromMilliseconds(225);
                travel.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(old,distance,duration)
                    {EasingFunction=new QuarticEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop});
                face.BeginAnimation(OpacityProperty,new DoubleAnimation(alpha,offset==0?1:0,duration){FillBehavior=FillBehavior.Stop});
            }
            else face.BeginAnimation(OpacityProperty,null);
        }
        void Set(Button key,string icon,bool enabled,bool active=false)
        {
            var glyph=new Symbol(icon,16,active?"FocusInk":enabled?"Ink":"Mark");
            key.Content=active?new Border{Child=glyph,Width=32,Height=32,CornerRadius=new CornerRadius(9)}.Paint("Wash"):glyph;
        }
        bool solo=P.Mode==SourceMode.Camera;
        Set(mic,P.Mic?"recMic":"recMicOff",P.Mic);
        Set(camera,solo?"mirror":P.Cam?"recCamera":"recCameraOff",solo || P.Cam,solo&&P.Mirror);
        Set(speaker,solo?"sparkle":P.SystemSound?"recSpeaker":"recSpeakerOff",solo||P.SystemSound,solo&&P.Beauty);
        camera.ToolTip=solo?"镜像":"摄像头";
        speaker.ToolTip=solo?"美颜":P.Mode==SourceMode.Device?"设备声音":"系统声音";
        ((Border)take.Content).Child=new Symbol(solo?"arrowRight":"record",22,"Inverse");
        take.ToolTip=solo?"打开相机预览":"开始录制    回车或空格";
        UpdateCameraMonitor();
    }

    private void ResizeTo(double w,double h,bool clockAnchor=false)
    {
        resize.Stop();
        var a=new Rect(Left,Top,Width,Height);
        double width=w+2*ShadowMargin,height=h+2*ShadowMargin;
        var b=new Rect(a.X+(clockAnchor?(compact?14:-14):(a.Width-width)/2),a.Y+(a.Height-height)/2,width,height);
        void Apply(Rect frame){Left=frame.X;Top=frame.Y;Width=frame.Width;Height=frame.Height;}
        if(!Sky.Motion || !IsVisible || a.Size==b.Size){Apply(b);return;}
        long start=Environment.TickCount64;
        void Step(object? sender,EventArgs e)
        {
            double t=Math.Min(1,(Environment.TickCount64-start)/225d);
            double k=1-Math.Pow(1-t,4)*(1+3*t);
            double Mix(double x,double y)=>Math.Round(x+(y-x)*k);
            Apply(new(Mix(a.X,b.X),Mix(a.Y,b.Y),Mix(a.Width,b.Width),Mix(a.Height,b.Height)));
            if(t>=1){resize.Stop();resize.Tick-=Step;Apply(b);}
        }
        if(resizeStep!=null)resize.Tick-=resizeStep;
        resizeStep=Step;
        resize.Tick+=Step;
        resize.Start();
    }
    private EventHandler? resizeStep;

    private void Mode(int current)
    {
        state=current;
        standby.Visibility=state==0?Visibility.Visible:Visibility.Collapsed;
        pill.Visibility=state==1?Visibility.Visible:Visibility.Collapsed;
        live.Visibility=state==2?Visibility.Visible:Visibility.Collapsed;
        grip.Visibility=state==1?Visibility.Collapsed:Visibility.Visible;
        if(current!=0) { Dismiss(); EndGuide(); CloseShortcut(); }
    }
    public void Standby()
    {
        Mode(0);
        compact=paused=busy=false;
        ResizeTo(358,56);
        RefreshFace();
        if(IsVisible)ShowShortcut();
        Title="DogSC · 录制条";
    }
    public void ShowStandby()
    {
        Standby();
        if(!IsVisible)Show();
        if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;
        UpdateCameraMonitor();
        ShowShortcut();
        Activate();
        if(!P.SeenRecorder)Tour(0);
    }
    public void Prepare(string text)
    {
        if(state!=1){Mode(1);ResizeTo(225,48);}
        countdown.Text=text;
        if(!IsVisible)Show();
        Activate();
    }
    public void ShowLive(bool microphone)
    {
        Mode(2);hasMic=microphone;
        if(!IsVisible)Show();
        Reflow(false);
        if(P.Teleprompter && memo==null)ToggleMemo();
    }
    public void Display(TimeSpan duration,CaptureRun? run,bool isPaused,bool saving)
    {
        if(state!=2)return;
        elapsed.Text=duration.ToString(duration.TotalHours>=1?@"h\:mm\:ss":@"mm\:ss");
        Title="DogSC · "+(isPaused?"已暂停 ":"正在录制 ")+elapsed.Text;
        bool microphone=run?.MicrophoneOn??hasMic;
        if(microphone!=hasMic){hasMic=microphone;Reflow(false);}
        if(saving!=busy||paused!=isPaused)
        {
            paused=isPaused;busy=saving;
            Reflow(false);
        }
        var hintState=run?.HintState??HintState.Off;
        if(hintState!=lastHint)
        {
            lastHint=hintState;
            bool shield=hintState is HintState.Protected or HintState.Unknown;
            keyStatus.Content=new Symbol(shield?"shield":"keyboard",15,hintState==HintState.Active?"Accent":shield?"Mark":"Ink");
            keyStatus.IsHitTestVisible=true;
            keyStatus.ToolTip=hintState switch
            {
                HintState.Protected=>"密码输入框，已暂停操作提示",
                HintState.Unknown=>"无法确认输入区域，不记录提示",
                HintState.Active=>"正在记录操作提示，不保留正文",
                HintState.Ready=>"已打开操作提示，不保留正文",
                _=>"操作提示已暂停"
            };
        }
        lamp.Opacity=paused?.25:Math.Max(.55,Math.Sqrt(run?.MicrophoneLevel??0));
        liveMic.ToolTip=hasMic?$"麦克风   {Math.Sqrt(run?.MicrophoneLevel??0):P0}   点按静音":"打开麦克风";
    }
    private void ToggleCompact(){compact=!compact;Reflow(true);}
    private void Reflow(bool animate)
    {
        bool keys=P.Keys&&P.Mode is not(SourceMode.Device or SourceMode.Camera);
        ResizeTo((compact?162:300)+(keys?22:0),compact?40:48,animate);
        timerButton.Width=compact?70:90;timerButton.Space(compact?4:8);
        elapsed.FontSize=compact?13:16;
        timerButton.ToolTip=compact?"展开录制条":"收起录制条";
        ((StackPanel)timerButton.Content).Children[0].Visibility=compact?Visibility.Collapsed:Visibility.Visible;
        note.Visibility=liveMic.Visibility=tools.Visibility=compact?Visibility.Collapsed:Visibility.Visible;
        keyStatus.Visibility=keys?Visibility.Visible:Visibility.Collapsed;
        pause.Width=compact?28:32;
        pause.Space(compact?0:3);
        pause.Content=new Symbol(paused?"recPlay":"recPause",14,paused?"Accent":"Ink");
        pause.ToolTip=paused?"继续录制   空格":"暂停   空格";
        liveMic.Content=new Symbol(hasMic?"recMic":"recMicOff",16,hasMic?"Ink":"Mark");
        pause.IsEnabled=tools.IsEnabled=stop.IsEnabled=!busy;
        liveMic.IsEnabled=!paused && !busy;
        stop.Height=stop.Width=compact?30:36;
        stop.Space(compact?2:6);
        var surface=(Border)stop.Content;
        surface.Height=surface.Width=stop.Width;
        elapsed.Tone(paused?"Accent":"Ink");
        stop.ToolTip=busy?"正在保存…":"停止录制    回车";
        grip.Width=compact?20:23;
    }

    private void ShowShortcut()
    {
        CloseShortcut();
        string label=host.EditorVisible?"隐藏录制条":host.LatestProject==null?"打开项目…":"继续剪辑";
        var action=Sky.Button(label,host.ResumeOrOpen,"Bare",host.EditorVisible?"chevronDown":host.LatestProject==null?"folder":"editorLayout",15);
        action.Height=34;
        shortcut=new FloatingCard(106,36,13){Owner=this,ShowActivated=false};
        shortcut.Face.Child=action;
        shortcut.DockTo(Face);
    }
    private void CloseShortcut(){shortcut?.Close();shortcut=null;}
    private void Dismiss(){pop?.Close();pop=null;}
    internal void Retreat()
    {
        Dismiss();CloseShortcut();EndGuide();memo?.Close();memo=null;
        cameraRequested=false;
        _=ReleaseMonitor();
        Hide();
    }
    internal void Finish()
    {
        finished=true;
        resize.Stop();Retreat();Close();
    }
}
