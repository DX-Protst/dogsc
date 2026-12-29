using Microsoft.Win32;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DogSC.Windows;

internal sealed class OutputDialog:FloatingCard
{
    internal static readonly string[] Engines=["自动 · 优先硬件","NVIDIA NVENC","AMD AMF","Intel QSV","CPU 软件编码"];
    private static readonly string[] Resolutions=["原始","1080p","1440p","4K"];
    private static readonly int[] Heights=[0,1080,1440,2160];
    private static readonly int[] Quality=[23,18,14];
    private static readonly string[] Labels=["体积优先","高质量","极致"];
    private readonly StackPanel right=new(),footer=Sky.Row(),facts=Sky.Row();
    private readonly Image screen=new(){Stretch=Stretch.Uniform};
    private readonly SeekStrip seek=new(){Height=18};
    private readonly TextBlock heading=Sky.Label("导出",17,"Ink",true),msg=Sky.Label("",12,"Muted");
    private readonly TextBox name=new(){Height=30,MaxLength=120,Padding=new Thickness(7,3,7,3)};
    private readonly CancellationTokenSource life=new();
    private CancellationTokenSource? still;
    private readonly SpanTime span;
    private string directory;
    private bool audio;
    private ExportOptions settings;
    private Delivery? job;
    private ProgressBar? progress;
    private TextBlock? detail;
    private Button? start;
    private readonly Stopwatch watch=new();
    internal Movie Source {get;}
    internal ExportScope? Scope {get;}
    public ExportOptions Options=>audio?settings with {Format=FormatKind.Audio}:settings;
    internal event Action<ExportOptions>? OptionsChanged;
    internal event Action<ExportOptions,string,bool>? Requested;
    private string Extension=>audio?".m4a":".mp4";

    internal static IEnumerable<FrameworkElement> Controls(ExportOptions settings,Action<ExportOptions> changed)
    {
        yield return CaptureChoices.Choice("分辨率",Resolutions,Array.IndexOf(Heights,settings.MaxHeight),i=>changed(settings with{MaxHeight=Heights[i]}),255);
        yield return CaptureChoices.Choice("帧率",["30 fps","60 fps"],settings.FrameRate==60?1:0,i=>changed(settings with{FrameRate=(i+1)*30}),255);
        yield return CaptureChoices.Choice("编码",["H.264","HEVC"],settings.Format==FormatKind.Hevc?1:0,i=>changed(settings with{Format=i==1?FormatKind.Hevc:FormatKind.H264}),255);
        yield return CaptureChoices.Choice("画质",Labels,Array.IndexOf(Quality,settings.Quality),i=>changed(settings with{Quality=Quality[i]}),255);
    }
    public OutputDialog(Movie film,ExportOptions value,ExportScope? scope=null,string? folder=null,string? fileName=null,
        bool sound=false,Delivery? active=null):base(760,546,16)
    {
        Topmost=false;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Title="导出 · DogSC";Source=film;Scope=scope;
        span=scope?.Times(film)??new(0,film.Length);
        audio=sound||value.Format==FormatKind.Audio;
        settings=value with {Format=audio?FormatKind.H264:value.Format,FrameRate=value.FrameRate>0?value.FrameRate:film.Scenes[0].Source.Video.Fps};
        directory=folder??Path.GetDirectoryName(film.Scenes[0].Source.Video.Path)!;
        name.Text=(fileName??Path.GetFileNameWithoutExtension(film.Scenes[0].Source.Video.Path))+
            (scope==null?"":"-"+scope.Value.Label);
        if(File.Exists(Path.Combine(directory,name.Text+Extension)))name.Text+="-成片";
        name.TextChanged+=(_,_)=>Validate();
        var close=Sky.Icon("close","关闭导出面板    Esc",Close,16,26).Paint("Hot");
        var header=Sky.Pair(heading,close,51).Space(21,0,18);
        header.Background=Brushes.Transparent;header.MouseLeftButtonDown+=(_,e)=>Sky.Drag(this,e);
        var stage=new Grid{Width=414,Height=285,ClipToBounds=true,Cursor=Cursors.SizeWE,Children={screen}}.Paint("Well");
        stage.MouseMove+=(_,e)=>Skim(e.GetPosition(stage).X/stage.ActualWidth);
        stage.MouseLeave+=(_,_)=>Skim(0);
        seek.Changed+=Skim;
        var preview=Sky.Column(stage,seek,facts.Space(0,12));
        preview.VerticalAlignment=VerticalAlignment.Center;
        var left=new Border{Child=preview,Width=458,Padding=new Thickness(22,0,22,0)};
        var scroll=new ScrollViewer{Content=right,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Padding=new Thickness(19,7,19,7)};
        var split=new Border{BorderThickness=new Thickness(1,0,0,0),Child=scroll,Width=300};
        split.SetResourceReference(Border.BorderBrushProperty,"Rule");
        var columns=Sky.Row(left,split);
        columns.Height=420;split.Height=420;
        var bottom=Sky.Pair(msg,footer,70).Space(21,0,18);
        msg.MaxWidth=413;
        Face.Child=Sky.Column(header,Sky.Rule(0),columns,Sky.Rule(0),bottom);
        Face.Padding=new Thickness(0);
        if(SystemParameters.WorkArea.Height<Height||SystemParameters.WorkArea.Width<Width)
        {
            var content=(FrameworkElement)Face.Child;
            Face.Child=null;content.Width=758;content.Height=544;
            Face.Child=new Viewbox{Child=content,Stretch=Stretch.Uniform};
            double k=Math.Clamp(Math.Min((SystemParameters.WorkArea.Height-38)/544,(SystemParameters.WorkArea.Width-38)/758),.55,1);
            Height=544*k+36;Width=758*k+36;
        }
        KeyDown+=(_,e)=>
        {
            if(e.Key==Key.Escape){e.Handled=true;Close();}
            if(e.Key==Key.Enter&&start?.IsEnabled==true&&job==null){e.Handled=true;Begin();}
        };
        Closed+=(_,_)=>{Detach();life.Cancel();still?.Cancel();};
        Loaded+=(_,_)=>Skim(0);
        if(active!=null)Connect(active);else Setup();
    }
    private async void Skim(double percent)
    {
        if(life.IsCancellationRequested)return;
        percent=Math.Clamp(percent,0,1);
        seek.Set(percent);
        still?.Cancel();
        using var ticket=still=CancellationTokenSource.CreateLinkedTokenSource(life.Token);
        try
        {
            await Task.Delay(54,ticket.Token);
            var time=Math.Min(span.Start+percent*span.Length,span.End-.001);
            var (w,h)=RenderPlan.Canvas(Source);
            double ratio=Math.Min(828d/w,570d/h);
            int width=RenderPlan.Even(w*ratio),height=RenderPlan.Even(h*ratio);
            var image=await Task.Run(()=>MediaTools.Find().ExactAsync(Source,Source.Locate(Math.Max(0,time)),width,height,ticket.Token),ticket.Token);
            if(!ticket.IsCancellationRequested)
                screen.Source=BitmapSource.Create(width,height,96,96,PixelFormats.Pbgra32,null,image,width*4);
        }
        catch(OperationCanceledException){}
        catch(Exception e){screen.ToolTip=e.Message;}
        finally{if(still==ticket)still=null;}
    }
    private void Facts()
    {
        var plan=RenderPlan.Create(Source,Options,Scope);
        facts.Children.Clear();
        void Info(string label,string value,double width)
        {
            var block=Sky.Column(Sky.Label(label,11,"Muted"),Sky.Label(value,13,"Ink",true).Space(0,4));
            block.Width=width;facts.Children.Add(block);
        }
        var duration=TimeSpan.FromSeconds(plan.Duration);
        Info("时长",duration.ToString(duration.TotalHours>=1?@"hh\:mm\:ss":@"mm\:ss\.ff"),90);
        if(!audio){Info("分辨率",$"{plan.Width} × {plan.Height}",120);Info("帧率",plan.Fps.ToString(),55);}
        Info("编码",audio?"AAC":settings.Format==FormatKind.H264?"H.264":"HEVC",77);
        Info("格式",audio?"M4A":"MP4",64);
    }
    private void Setup()
    {
        Detach();
        heading.Text=Scope==null?"导出":"导出选区";
        right.Children.Clear();footer.Children.Clear();Facts();
        bool enabledAudio=Source.HasAudio&&!Source.Sound.Mute;
        var plan=RenderPlan.Create(Source,Options,Scope);
        string estimated="预计 "+ExportCache.Size(ExportCache.EstimateBytes(plan,Options,enabledAudio));
        void Add(FrameworkElement element)=>right.Children.Add(element);
        DockPanel Label(string title,string note="")=>Sky.Pair(Sky.Label(title,12,"Ink",true),Sky.Label(note,11,"Muted"),27);
        void Select(ExportOptions v){settings=v;Setup();}
        Add(Label("导出"));
        Button Kind(string title,string hint,string icon,bool sound)
        {
            var b=Sky.Button(title,()=>{audio=sound;Setup();},"ButtonBaseStyle");
            b.Width=127;b.Padding=new Thickness(3,0,3,0);b.Height=51;
            b.Content=Sky.Column(Sky.Row(new Symbol(icon,15).Space(0,0,5),Sky.Label(title,13,null,true)),
                Sky.Label(hint,10.5,"Muted").Space(0,3));
            b.HorizontalContentAlignment=HorizontalAlignment.Left;
            b.Padding=new Thickness(10,0,3,0);
            b.Tone(audio==sound?"Accent":"Body").Paint(audio==sound?"Wash":"Well");return b;
        }
        Add(Sky.Row(Kind("视频","画面和混音 · MP4","camera",false),Kind("仅声音","剪辑后的混音 · M4A","waveform",true).Space(6)));
        if(!audio)
        {
            Add(Label("分辨率").Space(0,6));
            Add(Sky.Segments(Resolutions,Array.IndexOf(Heights,settings.MaxHeight),i=>Select(settings with{MaxHeight=Heights[i]})));
            var fps=Sky.Column(Label("帧率",plan.Fps==30?"更小":"更流畅"),
                Sky.Segments(["30","60"],plan.Fps==60?1:0,i=>Select(settings with{FrameRate=i==0?30:60})));
            var codec=Sky.Column(Label("编码",settings.Format==FormatKind.Hevc?"更省空间":"兼容好"),
                Sky.Segments(["H.264","HEVC"],settings.Format==FormatKind.Hevc?1:0,i=>Select(settings with{Format=i==0?FormatKind.H264:FormatKind.Hevc})));
            fps.Width=122;codec.Width=128;
            Add(Sky.Row(fps,codec.Space(10)).Space(0,5));
            Add(Label("画质",estimated).Space(0,5));
            Add(Sky.Segments(Labels,Array.IndexOf(Quality,settings.Quality),i=>Select(settings with{Quality=Quality[i]})));
        }
        else Add(Sky.Hint("将时间线上启用的声音混合为一个 M4A 文件。",12).Space(0,17,0,66));
        Add(Label("文件",audio?estimated:"").Space(0,6));
        // Detach the reusable field from the previous options column.
        if(name.Parent is Panel parent)parent.Children.Remove(name);
        Add(Sky.Pair(name,Sky.Label(Extension,12,"Body").Space(6),31));
        var dir=Sky.Button("选择保存位置",DirectoryPicker,"Bare");
        dir.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        dir.ToolTip=directory;dir.Height=32;
        var path=Sky.Label(directory,11,"Muted");path.MaxWidth=212;
        dir.Content=Sky.Pair(Sky.Row(new Symbol("folder",15,"Muted").Space(0,0,5),path),new Symbol("chevron",13,"Muted"),30);
        Add(dir);
        if(!audio)
        {
            var hardware=StudioKit.Selector("编码器",Engines,(int)settings.Encoder,i=>settings=settings with{Encoder=(EncoderKind)i},166);
            Add(hardware);
        }
        start=Sky.Button("导出",Begin,"Primary","arrowUpRight");start.Width=93;
        footer.Children.Add(Sky.Button("取消",Close,"Tool").Space(0,0,10));footer.Children.Add(start);
        Validate();
    }
    private void DirectoryPicker()
    {
        var dialog=new OpenFolderDialog{Title="选择导出位置",InitialDirectory=directory};
        if(dialog.ShowDialog(this)==true){directory=dialog.FolderName;Setup();}
    }
    private void Validate()
    {
        if(start==null||job!=null)return;
        string? error=audio&&(!Source.HasAudio||Source.Sound.Mute)?"当前剪辑没有可导出的声音":
            string.IsNullOrWhiteSpace(name.Text)||name.Text.IndexOfAny(Path.GetInvalidFileNameChars())>=0||
            name.Text.Trim(' ','.').Length==0?"请使用有效的文件名":!Directory.Exists(directory)?"请先选择保存位置":null;
        start.IsEnabled=error==null;
        msg.Text=error??(Scope==null?"":$"选区    {Scope.Value.Label}    只导出选中的主片段");
        if(error==null&&!audio&&settings.Format==FormatKind.H264)
        {
            var (w,h)=RenderPlan.Canvas(Source,settings.MaxHeight);
            if(Math.Max(w,h)>4096)msg.Text="为兼容 H.264，长边已缩至 4096 像素。选用 HEVC 可保留原尺寸。";
        }
        msg.Tone(error==null?"Muted":"Signal");
    }
    private void Begin()
    {
        Validate();if(start?.IsEnabled!=true||job!=null)return;
        string target=Path.Combine(directory,name.Text.Trim(' ','.')+Extension);
        bool exists=File.Exists(target);
        if(exists&&MessageBox.Show(this,"同名文件已存在。要用本次成片替换它吗？\n"+target,"DogSC",MessageBoxButton.YesNo,
            MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        if(!audio)OptionsChanged?.Invoke(settings);
        Requested?.Invoke(Options,target,exists);
    }
    internal void Connect(Delivery active)
    {
        Detach();job=active;audio=active.Options.Format==FormatKind.Audio;
        start=null;right.Children.Clear();footer.Children.Clear();Facts();
        heading.Text="正在导出";
        progress=new ProgressBar{Height=6,Maximum=1,Minimum=0};
        progress.SetResourceReference(ProgressBar.ForegroundProperty,"Accent");
        detail=Sky.Label("正在准备成片",13,"Muted");
        right.Children.Add(Sky.Label(Path.GetFileName(job.Path),15,"Ink",true).Space(0,115,0,24));
        right.Children.Add(progress);
        right.Children.Add(detail.Space(0,14));
        right.Children.Add(Sky.Hint("收起面板后可继续编辑。成片沿用开始导出时的项目内容。",12).Space(0,18));
        footer.Children.Add(Sky.Button("停止导出",()=>job?.Cancel(),"Tool").Space(0,0,9));
        footer.Children.Add(Sky.Button("在后台继续",Close,"Primary"));
        job.Changed+=UpdateStatus;job.Finished+=Complete;
        watch.Restart();UpdateStatus();
        if(!job.Running)Complete();
    }
    private void UpdateStatus()
    {
        if(job==null||progress==null||detail==null)return;
        progress.Value=job.Status.Fraction;
        detail.Text=job.Status.Message??"准备中";
        msg.Tone("Body");
        double seconds=watch.Elapsed.TotalSeconds;
        msg.Text=$"{job.Status.Fraction:P0}    ·    已用 {seconds:0} 秒"+
            (seconds>3&&progress.Value>.05?$"    ·    预计还需 {seconds*(1-progress.Value)/progress.Value:0} 秒":"");
    }
    private void Detach()
    {
        if(job==null)return;
        job.Changed-=UpdateStatus;job.Finished-=Complete;job=null;
    }
    private void Complete()
    {
        if(job==null)return;
        if(job.Error is OperationCanceledException){Setup();return;}
        right.Children.Clear();footer.Children.Clear();
        string file=job.Path;
        var ok=job.Result!=null;
        heading.Text=ok?"导出完成":"导出失败";
        right.Children.Add(new Symbol(ok?"check":"info",34,ok?"Accent":"Signal").Space(0,74,0,10));
        right.Children.Add(Sky.Label(Path.GetFileName(file),15,"Ink",true).Space(0,6,0,7));
        right.Children.Add(Sky.Hint(job.Error?.Message??file,12).Space(0,0,0,14));
        void Open(bool show)
        {
            try
            {
                if(!File.Exists(file))throw new IOException("导出文件已被移动。");
                Process.Start(show?new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),
                    $"/select,\"{file}\""){UseShellExecute=true}:new ProcessStartInfo(file){UseShellExecute=true});
            }
            catch(Exception ex){msg.Text=ex.Message;}
        }
        if(ok)
        {
            right.Children.Add(StudioKit.Wide("external","打开文件",()=>Open(false)).Space(0,6,0,8));
            right.Children.Add(StudioKit.Wide("folder","在资源管理器中显示",()=>Open(true)));
            msg.Text=job.Result is {} result?$"{result.Duration:0.00} 秒    ·    {result.Encoder}":"";
        }
        else
        {
            msg.Text="请重新检查保存位置和编码设置。";
            right.Children.Add(StudioKit.Wide("duplicate","拷贝错误信息",()=>
            {
                try{Clipboard.SetText(job?.Error?.Message??"");msg.Text="已复制错误信息";}
                catch(Exception ex){msg.Text=ex.Message;}
            }));
        }
        footer.Children.Add(Sky.Button("重新设置",Setup,"Tool").Space(0,0,9));
        footer.Children.Add(Sky.Button("完成",Close,"Primary"));
    }
}
