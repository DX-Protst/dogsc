using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace DogSC.Windows;

internal sealed partial class RecorderIsland
{
    internal FlyCard? Panel=>pop;
    private readonly (string Name,string Text,string Icon)[] tour=
    [
        ("先选录制范围","点按或滚动切换模式。选「窗口」或「区域」时，点蓝色录制键再选择范围。拖动右侧手柄可移动录制条。","recRegion"),
        ("选好声音和镜头","点麦克风查看音量。旁边可调摄像头和声音。切到「相机」模式，后两项改为镜像和美颜。","recMic"),
        ("准备好就开始","在「···」里调整倒计时、画质和保存位置。点蓝色圆键开始录制。「相机」模式先点箭头预览，再录制。","folder")
    ];
    internal void Tour(int page)
    {
        if(page>=tour.Length){EndGuide();return;}
        guide?.Close();guide=null;
        guideStep=page;
        var (heading,detail,icon)=tour[page];
        FrameworkElement anchor=page switch{0=>source,1=>inputs,_=>more};
        var origin=anchor.TranslatePoint(new Point(0,0),layout);
        highlight.Margin=new Thickness(origin.X-3,origin.Y-3,0,0);
        highlight.Width=anchor.ActualWidth+6;highlight.Height=anchor.ActualHeight+6;
        highlight.Visibility=Visibility.Visible;
        var back=Sky.Button("上一步",()=>Tour(page-1),"Tool");
        back.Visibility=page==0?Visibility.Collapsed:Visibility.Visible;
        var next=Sky.Button(page==2?"知道了":"下一步",()=>Tour(page+1),"Primary");
        next.Height=30;
        var title=Sky.Pair(Sky.Row(new Symbol(icon,19,"Accent"),Sky.Label(heading,14,"Ink",true).Space(8)),Sky.Icon("close","跳过引导",EndGuide,16,24),28);
        var box=Sky.Column(title,Sky.Hint(detail,12).Space(0,6,0,13),Sky.Pair(Sky.Label($"{page+1} / 3",12,"Muted"),Sky.Row(back,next),31));
        guide=new FloatingCard(296){Owner=this,ShowActivated=false};
        guide.Face.Child=box.Space(16,12,16,14);
        guide.DockTo(Face,true,11);
    }
    private void EndGuide()
    {
        if(guide!=null){P.SeenRecorder=true;P.Save();}
        guide?.Close();guide=null;highlight.Visibility=Visibility.Collapsed;
    }
    private FlyCard NewCard(FrameworkElement anchor,double width=312)
    {
        Dismiss();
        guide?.Hide();highlight.Visibility=Visibility.Collapsed;
        var card=new FlyCard(anchor,width);
        pop=card;
        card.Closed+=(_,_)=>{
            if(pop==card)pop=null;
            P.Save();RefreshFace();
            if(guide!=null && IsVisible && state==0){guide.Show();highlight.Visibility=Visibility.Visible;}
        };
        return card;
    }
    private void CameraAction()
    {
        if(P.Mode!=SourceMode.Camera)Input(1);
        else{P.Mirror=!P.Mirror;P.Save();RefreshFace();}
    }
    private void SoundAction()
    {
        if(P.Mode!=SourceMode.Camera){Input(2);return;}
        var card=NewCard(speaker);
        card.Page("美颜",p=>Beauty(p));
        card.Present();
    }
    private void Beauty(StackPanel box,Action? updated=null)
    {
        var range=new Slider{Minimum=0,Maximum=100,Value=P.BeautyStrength*100,IsEnabled=P.Beauty};
        var value=Sky.Label($"{P.BeautyStrength:P0}",12,"Muted");
        box.Children.Add(Sky.Option("美颜",P.Beauty,x=>{P.Beauty=x;range.IsEnabled=x;updated?.Invoke();RefreshFace();},"调节柔肤和亮度"));
        box.Children.Add(Sky.Pair(Sky.Label("强度"),value,29));
        box.Children.Add(range);
        range.ValueChanged+=(_,_)=>{P.BeautyStrength=range.Value/100;value.Text=$"{P.BeautyStrength:P0}";};
        range.PreviewMouseLeftButtonUp+=(_,_)=>updated?.Invoke();
    }
    internal void Input(int type)
    {
        bool isCam=type==1,isMic=type==0,device=type==2 && P.Mode==SourceMode.Device;
        string title=isMic?"麦克风":isCam?"摄像头":device?"设备声音":"系统声音";
        var card=NewCard(type switch{0=>mic,1=>camera,_=>speaker},isCam?332:312);
        var meter=new InputMeter();
        var monitor=waitingCamera;
        if(isCam){cameraMenu=true;cameraRequested=true;}
        bool enabled=isMic?P.Mic:isCam?P.Cam:P.SystemSound;
        void Show()
        {
            card.Page(title,p=>
            {
                var options=new StackPanel();
                void Update()
                {
                    RefreshFace();
                    options.IsEnabled=enabled;
                    options.Opacity=enabled?1:.58;
                    if(isMic)
                    {
                        if(enabled)meter.Start(P.MicId);else meter.Dispose();
                    }
                    if(isCam)
                    {
                        monitor.Visibility=enabled?Visibility.Visible:Visibility.Collapsed;
                    }
                }
                p.Children.Add(Sky.Option("录制"+title,enabled,on=>
                {
                    enabled=on;
                    if(isMic)P.Mic=on;else if(isCam)P.Cam=on;else P.SystemSound=on;
                    Update();card.UpdateLayout();card.PlaceNear(type switch{0=>mic,1=>camera,_=>speaker});
                }));
                var refresh=Sky.Icon("refresh","重新查找设备",async ()=>
                {
                    card.IsEnabled=false;
                    await host.RefreshDevicesAsync();
                    if(!card.IsVisible)return;
                    card.Close();Input(type);
                });
                var pick=new ComboBox{Height=32};
                var endpoint=isMic||device?host.Microphones:host.Speakers;
                if(isCam)
                {
                    pick.ItemsSource=host.Cameras;pick.SelectedItem=P.Camera;
                }
                else
                {
                    var devices=endpoint.Where(d=>!device||d.Id.Length!=0).ToArray();
                    pick.ItemsSource=devices;
                    pick.SelectedItem=devices.FirstOrDefault(d=>d.Id==(isMic?P.MicId:device?P.DeviceAudioId:P.SystemId));
                }
                pick.SelectionChanged+=(_,_)=>{
                    if(isCam)P.Camera=(string?)pick.SelectedItem??"";
                    else if(pick.SelectedItem is DeviceChoice d)
                    {
                        if(isMic)P.MicId=d.Id;else if(device)P.DeviceAudioId=d.Id;else P.SystemId=d.Id;
                    }
                    Update();
                };
                bool scope=!isMic&&!isCam&&!device&&P.Mode==SourceMode.Window;
                var selection=Sky.Pair(pick,refresh.Space(4),34).Space(0,3,0,4);
                if(scope)
                {
                    var hint=Sky.Hint("");
                    void ScopeChanged()
                    {
                        selection.Visibility=P.ApplicationSound?Visibility.Collapsed:Visibility.Visible;
                        hint.Text=P.ApplicationSound?
                            "按窗口所属应用和子进程收音。同一浏览器其他标签页的声音也可能录入。":
                            "收录所选播放设备上全部应用的声音。";
                    }
                    if(ApplicationSound.Supported||P.ApplicationSound)
                    {
                        var modes=Sky.Segments(["全部系统声音","所选窗口 App"],P.ApplicationSound?1:0,n=>
                        {
                            P.ApplicationSound=n==1;P.Save();ScopeChanged();
                            card.UpdateLayout();card.PlaceNear(speaker);
                        });
                        options.Children.Add(modes.Space(0,4,0,6));
                    }
                    if(!ApplicationSound.Supported)
                        options.Children.Add(Sky.Hint("仅录应用声音需要系统版本 20348 或更高。"));
                    ScopeChanged();options.Children.Add(selection);options.Children.Add(hint.Space(0,4));
                }
                else options.Children.Add(selection);
                if(isCam)
                {
                    options.Children.Add(monitor.Space(0,8,0,6));
                    options.Children.Add(Sky.Option("镜像",P.Mirror,x=>{P.Mirror=x;Update();}));
                    Beauty(options,Update);
                }
                if(isMic)options.Children.Add(meter.Space(2,9,2,9));
                p.Children.Add(options);
                if(isCam)p.Children.Add(Sky.LinkRow("单独录制摄像头","","camera",()=>{card.Close();host.OpenCamera();}));
                else if(device)p.Children.Add(Sky.Hint("选择采集卡的 USB 音频输入。未接入声音时可关闭这一路。").Space(0,6));
                if(pick.Items.Count==0&&!(scope&&P.ApplicationSound))p.Children.Add(Sky.Hint($"未发现{title}设备，请连接后刷新。"));
                Update();
            });
        }
        Show();
        card.Closed+=(_,_)=>{
            meter.Dispose();
            if(!isCam)return;
            if(monitor.Parent is Panel container)container.Children.Remove(monitor);
            cameraMenu=false;cameraRequested=P.Cam;
            UpdateCameraMonitor();
        };
        card.Present();
    }

    internal void Options()
    {
        var card=NewCard(more);
        void Page()
        {
            card.Page("录制设置",p=>
            {
                p.Children.Add(Sky.LinkRow("文件与画质",CaptureChoices.CodecName(P.Codec),"folder",Files));
                p.Children.Add(Sky.LinkRow("提词器",P.Teleprompter?"开关状态 · 开启":"开关状态 · 关闭","recNote",Prompt));
                p.Children.Add(Sky.Rule(10));
                p.Children.Add(CaptureChoices.Countdown(P));
                if(P.Mode is not (SourceMode.Device or SourceMode.Camera))
                {
                    p.Children.Add(CaptureChoices.FrameRate(P));
                    p.Children.Add(Sky.Option("显示鼠标与点击",P.ShowPointer,on=>P.ShowPointer=on));
                    if(P.Mode!=SourceMode.Window)
                    {
                        p.Children.Add(Sky.Option("隐藏桌面文件",P.HideDesktop,on=>P.HideDesktop=on));
                        p.Children.Add(Sky.Option("隐藏任务栏",P.HideTaskbar,on=>P.HideTaskbar=on));
                    }
                }
                p.Children.Add(Sky.Option("录完直接进入剪辑台",P.OpenEditor,on=>P.OpenEditor=on));
                p.Children.Add(Sky.Rule(9));
                var theme=Sky.Icon(Sky.Dark?"moon":"sun","切换外观",()=>{host.ChangeTheme();Page();},18,28);
                var home=Sky.Button("主页",()=>{card.Close();host.Home();},"Tool","chevronLeft",13);
                var settings=Sky.Icon("recDots","体验设置    Ctrl+,",()=>{card.Close();host.Settings(this);},16,28);
                var quit=Sky.Button("退出 DogSC",()=>{card.Close();host.Quit();},"ButtonBaseStyle","power",16);
                quit.Padding=new Thickness(10,0,10,0);quit.Height=32;
                p.Children.Add(Sky.Pair(Sky.Row(theme,home,settings),quit,34));
            });
        }
        void Files()
        {
            card.Page("文件与画质",p=>
            {
                string folder=new DirectoryInfo(host.Folder).Name;
                var destination=Sky.LinkRow(folder,"","folder",()=>
                {
                    card.Hold=true;
                    try{host.ChooseFolder(card);}finally{card.Hold=false;}
                    Files();
                });
                destination.ToolTip=host.Folder;
                p.Children.Add(destination);
                var edit=new Grid{Height=34,Margin=new Thickness(2,6,2,8)};
                var title=new TextBox{Text=ProjectName??"",MaxLength=100,ToolTip="文件名，留空时按录制时间自动命名",Height=34};
                var hint=Sky.Label("自动命名",13,"Muted").Space(12);
                hint.IsHitTestVisible=false;
                hint.Visibility=title.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
                title.TextChanged+=(_,_)=>{ProjectName=title.Text;hint.Visibility=title.Text.Length==0?Visibility.Visible:Visibility.Collapsed;};
                edit.Children.Add(title);edit.Children.Add(hint);p.Children.Add(edit);
                CaptureChoices.FilePage(p,P,()=>{card.UpdateLayout();card.PlaceNear(more);});
            },Page);
        }
        void Prompt()
        {
            card.Page("提词器",p=>
            {
                p.Children.Add(Sky.Option("录制时显示提词器",P.Teleprompter,on=>P.Teleprompter=on,"悬浮在录制画面上方，内容不会入镜。"));
                p.Children.Add(Sky.Button("编辑讲稿",()=>{card.Close();ToggleMemo();},"Soft","recNote").Space(0,10));
            },Page);
        }
        Page();card.Present();
    }
    private void ToggleMemo()
    {
        if(memo!=null){memo.Close();return;}
        memo=new MemoWindow(P);
        memo.Closed+=(_,_)=>memo=null;
        try{memo.Open(Face,state==2 && P.Teleprompter);}
        catch(Exception ex){memo=null;MessageBox.Show(this,ex.Message,"DogSC");}
    }
    private void LiveMenu()
    {
        var card=NewCard(tools,242);
        void Confirm(bool retry)
        {
            card.Page(retry?"重新录制？":"放弃录制？",p=>
            {
                p.Children.Add(Sky.Hint("本次录制将移到回收站，之前的项目不受影响。",12));
                p.Children.Add(Sky.Pair(Sky.Button("取消",card.Close,"Tool"),Sky.Button(retry?"重新录制":"放弃录制",()=>{card.Close();host.RequestDiscard(retry);},"Primary")).Space(0,12));
            });
        }
        card.Page("录制操作",p=>
        {
            var mark=Sky.LinkRow("添加标记","Ctrl+Alt+M","bookmark",()=>{card.Close();host.AddLiveMark();});
            mark.IsEnabled=!paused;
            p.Children.Add(mark);
            if(liveFeed!=null)p.Children.Add(Sky.Option("摄像头悬浮窗",P.ShowCameraBubble,
                b=>{P.ShowCameraBubble=b;P.Save();UpdateCameraMonitor();}));
            p.Children.Add(Sky.LinkRow("重新录制","","replay",()=>Confirm(true)));
            p.Children.Add(Sky.LinkRow("放弃录制","","trash",()=>Confirm(false)));
        });
        try{card.Present(true);}catch(Exception e){card.Close();MessageBox.Show(this,e.Message);}
    }
    internal async void MarkAdded(int count)
    {
        var tag=new FloatingCard(110,34,12){Owner=this,ShowActivated=false};
        tag.Face.Child=Sky.Row(new Symbol("bookmark",15,"Accent").Space(12,0,4),Sky.Label("标记 "+count,12,"Ink",true));
        if(!tag.Protect()){tag.Close();return;}
        tag.DockTo(Face);
        await Task.Delay(850);
        if(tag.IsVisible)tag.Close();
    }

    internal void ChooseDevice(Action<string> select)
    {
        var card=NewCard(take,330);
        void Devices()
        {
            card.Page("选择设备",p=>
            {
                p.Children.Add(Sky.Hint("选择已在 Windows 中注册的视频输入，如连接手机的 HDMI 采集卡或 USB 视频源。",12).Space(0,0,0,10));
                var list=new ListBox{ItemsSource=host.Cameras,MaxHeight=164};
                list.SelectedIndex=Math.Max(0,Array.IndexOf(host.Cameras,P.Mobile));
                p.Children.Add(list);
                void Go(){if(list.SelectedItem is string name){card.Close();select(name);}}
                var start=Sky.Button("开始录制",Go,"Primary","record");start.IsEnabled=host.Cameras.Length>0;
                if(host.Cameras.Length==0)p.Children.Add(Sky.Hint("没有找到可用设备。"));
                list.MouseDoubleClick+=(_,_)=>Go();
                list.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;Go();}};
                p.Children.Add(Sky.Pair(Sky.Button("刷新",async ()=>{await host.RefreshDevicesAsync();if(card.IsVisible)Devices();},"Tool","refresh"),start).Space(0,10));
                list.Loaded+=(_,_)=>{list.Focus();if(list.ItemContainerGenerator.ContainerFromIndex(list.SelectedIndex) is ListBoxItem item)item.Focus();};
            });
        }
        Devices();card.Present();
    }
}

internal static class CaptureChoices
{
    public static string CodecName(FormatKind format)=>format switch{FormatKind.Hevc=>"HEVC",FormatKind.ProRes=>"ProRes 422",_=>"H.264"};
    internal static FrameworkElement Choice(string label,string[] values,int selected,Action<int> change,double width=202)
    {
        var control=Sky.Segments(values,selected,change);
        control.Width=width;
        return Sky.Pair(Sky.Label(label,13,"Body",true),control,42);
    }
    internal static FrameworkElement Countdown(Preferences p,double width=211)
    {
        var buttons=Sky.Segments(["开关状态 · 关闭","3 秒","5 秒"],p.Countdown==5?2:p.Countdown==3?1:0,
            n=>p.Countdown=n==2?5:n==1?3:0);
        var options=(Panel)buttons.Child;
        var row=Sky.Row();
        while(options.Children.Count>0)
        {
            var item=(RadioButton)options.Children[0];options.Children.RemoveAt(0);
            item.Width=(width-4)*(row.Children.Count==0?.52:.24);
            row.Children.Add(item);
        }
        buttons.Child=row;
        return Sky.Pair(Sky.Label("倒计时",13,"Body",true),buttons,38);
    }
    internal static FrameworkElement FrameRate(Preferences p)
    {
        var label=Sky.Label("",11,"Muted");
        void Update()
        {
            double mb=p.Fps/60d*(p.Codec==FormatKind.ProRes?4450:p.Codec==FormatKind.Hevc?164:246);
            var size=System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
            double cap=p.MaxHeight==0?size.Height:Math.Min(p.MaxHeight,size.Height);
            mb*=cap*cap/1080/1080;
            label.Text=$"按整屏约 {mb:0.#} MB/分钟";
        }
        Update();
        var rate=Sky.Segments(["30 fps","60 fps"],p.Fps==60?1:0,n=>{p.Fps=n==0?30:60;Update();});
        rate.Width=123;
        return Sky.Pair(Sky.Column(Sky.Label("帧率",13,"Body",true),label).Space(0,4,0,4),rate,46);
    }
    internal static void FilePage(StackPanel box,Preferences p,Action fit)
    {
        var formats=new[]{FormatKind.Hevc,FormatKind.H264,FormatKind.ProRes};
        var heights=new[]{0,2160,1080};
        string[] names=["原始分辨率","最高 4K","最高 1080p"];
        var quality=Sky.Button("画质",()=>{},"Bare");
        quality.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        quality.Height=36;
        bool open=false;
        var list=new StackPanel{Margin=new Thickness(18,0,4,0)};
        var smaller=CompactChoice(p);
        quality.Click+=(_,_)=>ToggleQuality();
        void Refresh()
        {
            quality.Content=Sky.Pair(Sky.Label("画质",13,"Muted"),Sky.Row(
                Sky.Label(names[Math.Max(0,Array.IndexOf(heights,p.MaxHeight))],13,"Ink",true),
                new Symbol(open?"chevronUp":"chevronDown",13,"Muted").Space(10)),32);
            list.Visibility=open?Visibility.Visible:Visibility.Collapsed;
            smaller.Visibility=p.Mode==SourceMode.Window&&p.Codec==FormatKind.Hevc?Visibility.Visible:Visibility.Collapsed;
        }
        void ToggleQuality()
        {
            open=!open;
            list.Children.Clear();
            if(open)for(int i=0;i<names.Length;i++)
            {
                int j=i;
                var item=Sky.Button(names[j],()=>{p.MaxHeight=heights[j];ToggleQuality();},"Bare");
                item.Height=34;item.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                item.Content=Sky.Pair(Sky.Label(names[j]),new Symbol("check",14,"Accent"){Opacity=p.MaxHeight==heights[j]?1:0},32);
                list.Children.Add(item);
            }
            Refresh();fit();
            if(open)Sky.Reveal(list,0,150);
        }
        box.Children.Add(Sky.Segments(["HEVC","H.264","ProRes"],Array.IndexOf(formats,p.Codec),
            i=>{p.Codec=formats[i];Refresh();fit();},34).Space(2,3,2,6));
        box.Children.Add(quality);box.Children.Add(list);box.Children.Add(smaller);
        Refresh();
    }
    private static FrameworkElement CompactChoice(Preferences p)
    {
        var compact=Sky.Option("窗口录制节省空间",p.CompactWindow,b=>p.CompactWindow=b);
        compact.ToolTip="仅用于 HEVC 单窗口录制。保持分辨率和帧率，压缩更强，细节可能略有损失。";
        return compact;
    }
    internal static void Encoding(StackPanel box,Preferences p)
    {
        var formats=new[]{FormatKind.Hevc,FormatKind.H264,FormatKind.ProRes};
        var heights=new[]{0,2160,1080};
        var levels=new[]{23,18,14};
        var quality=Choice("画质",["体积优先","高质量","极致"],Array.IndexOf(levels,p.Quality),n=>p.Quality=levels[n]);
        var hardware=new ComboBox{ItemsSource=OutputDialog.Engines,SelectedIndex=(int)p.Encoder,Width=204};
        hardware.SelectionChanged+=(_,_)=>p.Encoder=(EncoderKind)Math.Max(0,hardware.SelectedIndex);
        var compact=CompactChoice(p);
        void Refresh()
        {
            quality.IsEnabled=hardware.IsEnabled=p.Codec!=FormatKind.ProRes;
            compact.Visibility=p.Codec==FormatKind.Hevc?Visibility.Visible:Visibility.Collapsed;
        }
        box.Children.Add(Choice("分辨率",["原始","最高 4K","1080p"],Array.IndexOf(heights,p.MaxHeight),n=>p.MaxHeight=heights[n]));
        box.Children.Add(Choice("编码",["HEVC","H.264","ProRes 422"],Array.IndexOf(formats,p.Codec),n=>{p.Codec=formats[n];Refresh();}));
        box.Children.Add(quality);
        box.Children.Add(compact);
        box.Children.Add(Sky.Pair(Sky.Label("编码器",13,"Body",true),hardware,42));
        box.Children.Add(Sky.Hint("ProRes 422 使用 MOV 容器，需要更多磁盘空间和 CPU。").Space(0,6));
        Refresh();
    }
}
