using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using Microsoft.Win32;

namespace DogSC.Windows;

internal sealed partial class SettingsWindow : Window
{
    private readonly MainWindow host;
    private Preferences P=>host.Prefs;
    private readonly StackPanel panel=new();
    private readonly ScrollViewer scroll=new(){VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
    private readonly DockPanel layout=new(){Margin=new Thickness(22,0,22,17)};
    private readonly Button back, theme,replay;
    private readonly TextBlock heading=Sky.Label("",16,"Ink",true);
    private static readonly string[] Titles=["体验设置","录制","编辑与导出","快捷键","通用","AI","权限","关于 DogSC"];
    private static Size previous=new(490,490);
    private int section;
    internal bool Replay {get;private set;}
    public SettingsWindow(MainWindow host,int page=0)
    {
        this.host=host;
        Title="体验设置";
        Width=previous.Width;Height=Math.Min(previous.Height,SystemParameters.WorkArea.Height-20);
        MinWidth=482;MinHeight=440;
        MaxWidth=852;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        WindowStyle=WindowStyle.None;ShowInTaskbar=false;
        WindowChrome.SetWindowChrome(this,new WindowChrome{CaptionHeight=0,CornerRadius=new(15),GlassFrameThickness=new(0),ResizeBorderThickness=new(5)});
        FontFamily=Sky.Family;
        FontSize=13;this.Paint("Tools");this.Tone("Ink");
        Content=layout;
        back=Sky.Icon("chevronLeft","返回",()=>Page(0),16,25);
        theme=Sky.Icon(Sky.Dark?"moon":"sun","切换外观",()=>{host.ChangeTheme();themeIcon();},18,30);
        replay=Sky.Button("重播开场",()=>{Replay=true;Close();},"Tool","replay",15);
        var chrome=Sky.Pair(Sky.Row(back,heading),Sky.Row(replay,theme,Sky.Icon("close","关闭",Close,16,26).Paint("Hot").Space(8)),60);
        chrome.Background=Brushes.Transparent;
        chrome.MouseLeftButtonDown+=(_,e)=>Sky.Drag(this,e);
        DockPanel.SetDock(chrome,Dock.Top);layout.Children.Add(chrome);
        var recording=Sky.Button("录制",()=>Page(1),"ButtonBaseStyle","record");
        var editor=Sky.Button("编辑与导出",()=>Page(2),"ButtonBaseStyle","editorLayout");
        var keys=Sky.Button("快捷键",()=>Page(3),"ButtonBaseStyle","keyboard");
        var done=Sky.Button("完成",Close,"Primary","check");
        done.Width=80;
        foreach(var b in new[]{recording,editor,keys,done})
        {b.Padding=new Thickness(9,0,9,0);b.Height=32;}
        var nav=Sky.Pair(Sky.Row(recording,editor.Space(8,0,8),keys),done,36);
        var more=Sky.Row();
        for(int i=4;i<=7;i++)
        {
            int n=i;
            var b=Sky.Button(i==7?"关于":Titles[i],()=>Page(n),"Tool");
            b.Padding=new Thickness(8,0,8,0);b.FontSize=12;b.Height=26;
            if(i>4)more.Children.Add(new Border{Width=1,Height=11,Margin=new Thickness(2,0,2,0)}.Paint("Rule"));
            more.Children.Add(b);
        }
        var bottom=Sky.Column(Sky.Rule(10),nav,Sky.Pair(more.Space(-8),Sky.Label("设置自动保存",11,"Muted"),28).Space(0,6));
        DockPanel.SetDock(bottom,Dock.Bottom);layout.Children.Add(bottom);
        scroll.Content=panel;
        layout.Children.Add(scroll);
        Page(page);
        PreviewKeyDown+=(_,e)=>{if(AssignShortcut(e))return;if(e.Key==Key.Escape){if(section>0)Page(0);else Close();e.Handled=true;}};
        Closed+=(_,_)=>{previous=new Size(ActualWidth,ActualHeight);P.Save();};
        void themeIcon()=>theme!.Content=new Symbol(Sky.Dark?"moon":"sun",18);
    }
    private void Page(int index)
    {
        EndAssignment();replay.Visibility=index==0?Visibility.Visible:Visibility.Collapsed;
        section=index;heading.Text=Titles[index];back.Visibility=index==0?Visibility.Collapsed:Visibility.Visible;
        panel.Children.Clear();
        void Add(UIElement child)=>panel.Children.Add(child);
        void Section(string title)
        {
            if(panel.Children.Count!=0)Add(Sky.Rule());
            Add(Sky.Label(title,13,"Ink",true).Space(0,8,0,8));
        }
        void Option(string label,bool value,Action<bool> change,string? description=null)=>Add(Sky.Option(label,value,on=>{change(on);P.Save();},description));
        void Text(string t)=>Add(Sky.Hint(t,12).Space(0,3,0,9));
        switch(index)
        {
            case 0:
                Add(CaptureChoices.Countdown(P,248).Space(0,7,0,14));
                var preview=Sky.Segments(["流畅","原画"],P.SmoothPreview?0:1,i=>P.SmoothPreview=i==0);
                preview.Width=158;
                Add(Sky.Pair(Sky.Column(Sky.Label("预览画质",13,"Body",true),Sky.Hint("只影响预览，导出画质不变。").Space(0,2)),preview,50));
                Option("录完直接进入剪辑台",P.OpenEditor,on=>P.OpenEditor=on);
                Option("时间线吸附",P.Snap,on=>P.Snap=on,"拖动时吸附到播放头和片段边缘");
                Option("悬停扫视",P.Skim,on=>P.Skim=on,"鼠标经过片段时临时预览对应画面。");
                break;
            case 1:
                Text("下次开始录制时使用这些设置");
                Section("声音与镜头");
                Option("录制系统声音",P.SystemSound,on=>P.SystemSound=on,"电脑播放的声音");
                var microphone=new ComboBox{ItemsSource=host.Microphones,Width=190,Height=30,ToolTip="麦克风"};
                microphone.SelectedItem=host.Microphones.FirstOrDefault(d=>d.Id==P.MicId);
                microphone.SelectionChanged+=(_,_)=>{if(microphone.SelectedItem is DeviceChoice device){P.MicId=device.Id;P.Save();}};
                Add(Sky.Pair(Sky.Label("录制麦克风",13,"Body",true),Sky.Row(microphone.Space(0,0,10),
                    Sky.Toggle(P.Mic,x=>{P.Mic=x;P.Save();},"录制麦克风")),40));
                var shape=new ComboBox{ItemsSource=new[]{"圆形","圆角方形","画面比例"},SelectedIndex=(int)P.BubbleShape,
                    IsEnabled=P.ShowCameraBubble,Width=105,Height=30,ToolTip="悬浮窗形状"};
                shape.SelectionChanged+=(_,_)=>{P.BubbleShape=(CameraShape)shape.SelectedIndex;P.Save();host.Island.UpdateCameraMonitor();};
                var visible=Sky.Toggle(P.ShowCameraBubble,on=>{
                    P.ShowCameraBubble=shape.IsEnabled=on;P.Save();host.Island.UpdateCameraMonitor();
                },"摄像头悬浮窗");
                Add(Sky.Pair(Sky.Column(Sky.Label("摄像头悬浮窗"),Sky.Hint("录制时在屏幕上显示自己。")),
                    Sky.Row(shape.Space(0,0,10),visible),48));
                Section("录制选项");
                Add(CaptureChoices.FrameRate(P));
                Add(CaptureChoices.Countdown(P));
                Option("记录键盘提示",P.Keys,on=>P.Keys=on,"仅记录支持的快捷键和输入节奏，跳过密码框，不保存输入的文字。");
                Option("录完直接进入剪辑台",P.OpenEditor,on=>P.OpenEditor=on);
                Section("桌面与指针");
                Option("显示鼠标与点击",P.ShowPointer,on=>P.ShowPointer=on,"保留指针轨迹时可在剪辑台更改显示方式。");
                Option("隐藏桌面图标",P.HideDesktop,on=>P.HideDesktop=on,"仅替换录制画面中露出的桌面。半透明窗口可能透出图标。");
                Option("隐藏任务栏",P.HideTaskbar,on=>P.HideTaskbar=on,"用壁纸覆盖录制画面中的任务栏。");
                Option("保留指针轨迹",P.CollectPointer,on=>P.CollectPointer=on,"关闭后不生成自动运镜。");
                Section("文件与画质");
                var folder=Sky.LinkRow("保存位置",new DirectoryInfo(host.Folder).Name,"folder",()=>{host.ChooseFolder(this);Page(1);});
                folder.ToolTip=host.Folder;Add(folder);
                CaptureChoices.Encoding(panel,P);
                Section("相机");
                Option("镜像",P.Mirror,on=>P.Mirror=on);
                Option("美颜",P.Beauty,on=>P.Beauty=on);
                Option("自动打开提词器",P.Teleprompter,on=>P.Teleprompter=on);
                break;
            case 2:
                Section("时间线");
                Option("时间线吸附",P.Snap,on=>P.Snap=on);
                Option("悬停扫视",P.Skim,on=>P.Skim=on);
                Section("声音");
                Option("声音响度自适应",host.Document?.Sound.Adaptive??P.Adaptive,host.SetAdaptive,"自动提升偏轻的录音并保护混音峰值，编辑试听与导出一致。");
                var listen=Sky.Button("试听",()=>ExportTone.Play(),"Tool","play",13);
                listen.IsEnabled=P.ExportChime;listen.Height=28;
                Add(Sky.Pair(Sky.Label("导出完成时播放提示音",13,"Body",true),Sky.Row(listen.Space(0,0,9),
                    Sky.Toggle(P.ExportChime,on=>{P.ExportChime=listen.IsEnabled=on;P.Save();if(!on)ExportTone.Stop();},"导出完成提示音")),40));
                Section("导出");
                Add(Sky.LinkRow("导出到",string.IsNullOrEmpty(P.ExportFolder)?"项目所在目录":Path.GetFileName(P.ExportFolder),"folder",()=>
                {
                    var choose=new OpenFolderDialog{Title="选择默认导出位置",InitialDirectory=host.ExportDirectory};
                    if(choose.ShowDialog(this)==true){P.ExportFolder=choose.FolderName;Page(2);}
                }));
                if(!string.IsNullOrEmpty(P.ExportFolder))
                    Add(Sky.Button("恢复为项目所在目录",()=>{P.ExportFolder="";Page(2);},"Tool"));
                Section("导出缓存");
                Option("后台预渲染",P.PrepareExport,host.ChangePreparation,"关闭项目后保留，删除项目时清理");
                Add(CacheSettings());
                Section("新项目的导出设置");
                var heights=new[]{0,1080,1440,2160};
                var qualities=new[]{23,18,14};
                Add(CaptureChoices.Choice("分辨率",["原始","1080p","1440p","4K"],Array.IndexOf(heights,P.DefaultExport.MaxHeight),i=>P.DefaultExport=P.DefaultExport with{MaxHeight=heights[i]},276));
                Add(CaptureChoices.Choice("帧率",["跟随素材","30 fps","60 fps"],P.DefaultExport.FrameRate/30,i=>P.DefaultExport=P.DefaultExport with{FrameRate=i*30},276));
                Add(CaptureChoices.Choice("编码",["H.264","HEVC"],P.DefaultExport.Format==FormatKind.Hevc?1:0,i=>P.DefaultExport=P.DefaultExport with{Format=i==1?FormatKind.Hevc:FormatKind.H264},276));
                Add(CaptureChoices.Choice("画质",["体积优先","高质量","极致"],Array.IndexOf(qualities,P.DefaultExport.Quality),i=>P.DefaultExport=P.DefaultExport with{Quality=qualities[i]},276));
                break;
            case 3:
                ShortcutPage();
                break;
            case 4:
                Section("外观");Option("深色外观",P.Dark,on=>{if(P.Dark!=on)host.ChangeTheme();});
                Option("减少动态效果",P.ReduceMotion,on=>{P.ReduceMotion=on;Sky.Reduce=on;});
                Section("文件位置");
                var recordings=Sky.LinkRow("项目保存在",new DirectoryInfo(host.Folder).Name,"folder",()=>{host.ChooseFolder(this);Page(4);});
                recordings.ToolTip=host.Folder;Add(recordings);
                Section("素材库");
                var library=Sky.LinkRow("保存位置",new DirectoryInfo(host.LibraryPath).Name,"folder",()=>{host.ChooseLibrary(this);Page(4);});
                library.ToolTip=host.LibraryPath;Add(library);
                Text("收藏时会保留副本。更换位置后可切回原文件夹，已保存的文件会留在原处。");
                Section("录制与剪辑组件");
                Add(Sky.LinkRow("FFmpeg 和 ffprobe",MediaTools.Available?"已找到":"准备组件","film",()=>
                {
                    new MediaSetup(false){Owner=this}.ShowDialog();
                    Page(4);
                }));
                Section("最近项目");
                Text("清空最近项目列表会保留所有原片和工程文件。");
                Add(Sky.Button("清空最近项目列表",()=>{P.Recents.Clear();P.Save();Page(4);},"Soft","clock"));
                break;
            case 5:
                Section("连接剪辑助手");
                Add(host.ConnectionPanel(this,true,()=>Page(5)));
                Section("本地字幕与口播分析");
                Text("使用电脑上的 Whisper 模型识别口播。请核对自动识别与英文翻译中的人名、数字和专业术语。");
                Add(Sky.LinkRow("字幕模型",string.IsNullOrEmpty(P.SpeechModel)?"自动查找":Path.GetFileName(P.SpeechModel),"folder",()=>
                {
                    var file=new OpenFileDialog{Title="选择本地 Whisper 模型",Filter="Whisper ggml|*.bin"};
                    if(file.ShowDialog(this)==true){P.SpeechModel=file.FileName;Page(5);}
                }));
                Add(Sky.Button("恢复自动查找",()=>{P.SpeechModel="";Page(5);},"Tool"));
                break;
            case 6:
                Section("录制前的准备");
                Text("录制屏幕、区域和窗口时，请先确认选框。Windows 可能会在正在捕获的窗口周围显示边框。");
                Add(Sky.LinkRow("麦克风","打开设置","microphone",()=>OpenPermission("microphone")));
                Add(Sky.LinkRow("摄像头","打开设置","camera",()=>OpenPermission("webcam")));
                Add(Sky.LinkRow("声音设备","打开设置","speaker",()=>OpenPermission("sound")));
                Text("确认允许桌面应用访问所需设备。录制控制条可以单独关闭每一路输入。");
                break;
            case 7:
                Add(Sky.Row(new Symbol("dog",86),Sky.Column(Sky.Label("DogSC",24,"Ink",true),Sky.Hint("Windows · 0.4.3 移植版",12))));
                Text("基于 laogou717/dogsc 的独立 Windows 移植。原项目使用 MIT 许可。");
                Add(Sky.LinkRow("首次使用引导","重新开始","replay",()=>{P.SeenRecorder=P.SeenEditor=false;P.EditorStep=0;Replay=true;Close();}));
                Add(Sky.LinkRow("原项目与第三方许可","","info",()=>host.ShowAbout(this)));
                Add(Sky.LinkRow("项目主页","GitHub","external",()=>Process.Start(new ProcessStartInfo("https://github.com/DX-Protst/dogsc/tree/windows-prototype/Windows"){UseShellExecute=true})));
                break;
        }
        scroll.ScrollToTop();Sky.Reveal(panel);
    }
    private void OpenPermission(string key)
    {
        try{Process.Start(new ProcessStartInfo("ms-settings:"+(key=="sound"?key:"privacy-"+key)){UseShellExecute=true});}
        catch(Exception ex){MessageBox.Show(this,ex.Message,"DogSC");}
    }
}
