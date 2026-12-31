using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DogSC.Windows;

/// Device previews are opened only in response to a user action. Never write standby data to disk.
internal sealed class CameraPreview:Grid
{
    private readonly Image image=new(){Stretch=Stretch.Uniform};
    private readonly TextBlock status=Sky.Label("",12);
    private CancellationTokenSource? cancellation;
    private Task work=Task.CompletedTask;
    private readonly SemaphoreSlim gate=new(1);
    private int version;
    internal CameraTap? Tap {get;private set;}
    internal string Status=>status.Text;
    private (string Camera,double Beauty,int Resolution)? last;
    public CameraPreview(bool transient=true)
    {
        Background=Brushes.Black;
        status.Foreground=Brushes.White;status.TextWrapping=TextWrapping.Wrap;status.Margin=new Thickness(14);
        status.HorizontalAlignment=HorizontalAlignment.Center;
        Children.Add(image);Children.Add(status);
        if(transient)Unloaded+=async (_,_)=>await StopAsync();
    }
    public async Task StopAsync()
    {
        version++;
        last=null;
        cancellation?.Cancel();
        await gate.WaitAsync();
        try{await Finish();}
        finally{gate.Release();}
    }
    private async Task Finish()
    {
        cancellation?.Cancel();
        try{await work;}catch(OperationCanceledException){}
        cancellation?.Dispose();cancellation=null;
        image.Source=null;Tap=null;
    }
    public async void Start(string camera,bool mirror,double beauty,int resolution)
    {
        image.RenderTransformOrigin=new Point(.5,.5);
        image.RenderTransform=new ScaleTransform(mirror?-1:1,1);
        if(last==(camera,beauty,resolution)&&!work.IsCompleted&&cancellation?.IsCancellationRequested==false)return;
        int token=++version;
        await gate.WaitAsync();
        try
        {
            await Finish();
            if(version!=token)return;
            if(string.IsNullOrWhiteSpace(camera)){status.Text="请选择摄像头";return;}
            cancellation=new();
            status.Text="正在打开摄像头…";
            last=(camera,beauty,resolution);
            work=PreviewAsync(camera,beauty,resolution,cancellation.Token);
        }
        finally{gate.Release();}
    }
    private async Task PreviewAsync(string name,double beauty,int resolution,CancellationToken cancel)
    {
        try
        {
            var info=new ProcessStartInfo(MediaTools.Find().FFmpeg){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            string[] dimensions=resolution==0?[]:["-video_size",$"{resolution*16/9}x{resolution}"];
            string[] args=["-nostdin","-v","error","-f","dshow","-rtbufsize","96M",..dimensions,"-i","video="+name,
                ..CameraTap.Output(beauty,768)];
            foreach(var a in args)info.ArgumentList.Add(a);
            using var job=ScreenRecording.CreateRecorderJob();
            using var process=Process.Start(info)??throw new IOException("无法打开摄像头");
            if(!ScreenRecording.AssignProcessToJobObject(job,process.SafeHandle)){process.Kill();throw new IOException("无法管理摄像头进程。");}
            using var registration=cancel.Register(()=>{try{if(!process.HasExited)process.Kill();}catch(InvalidOperationException){}});
            var messages=process.StandardError.ReadToEndAsync();
            var tap=Tap=new CameraTap();
            try
            {
                var frames=tap.DrainAsync(process.StandardOutput.BaseStream,cancel);
                while(!frames.IsCompleted)
                {
                    await Task.WhenAny(frames,Task.Delay(42,cancel));
                    if(cancel.IsCancellationRequested)break;
                    if(tap.Newest() is {} source)
                    {
                        image.Source=source;
                        status.Text="";
                    }
                }
                await frames;
                if(!cancel.IsCancellationRequested)
                {
                    Tap=null;image.Source=null;
                    status.Text="无法取景，请关闭占用设备的程序，或将分辨率改为自动。";
                    status.ToolTip=await messages;
                }
            }
            finally
            {
                try{if(!process.HasExited)process.Kill();await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));}
                catch(InvalidOperationException){ }
            }
        }
        catch(Exception ex){if(!cancel.IsCancellationRequested)status.Text=ex.Message;}
    }
}

internal sealed class InputMeter:ProgressBar,IDisposable
{
    private MMDevice? device;
    private WasapiCapture? capture;
    private readonly DispatcherTimer clock=new(){Interval=TimeSpan.FromMilliseconds(60)};
    public InputMeter()
    {
        Height=5;Minimum=0;Maximum=1;
        SetResourceReference(ForegroundProperty,"Accent");
        SetResourceReference(BackgroundProperty,"Well");
        BorderThickness=new Thickness(0);
        clock.Tick+=(_,_)=>{
            try{Value=Math.Sqrt(device?.AudioMeterInformation.MasterPeakValue??0);}
            catch(Exception){Dispose();}
        };
        Unloaded+=(_,_)=>Dispose();
    }
    public void Start(string id)
    {
        Dispose();
        try
        {
            using var devices=new MMDeviceEnumerator();
            device=id.Length==0?devices.GetDefaultAudioEndpoint(DataFlow.Capture,Role.Multimedia):devices.GetDevice(id);
            capture=new WasapiCapture(device);
            capture.StartRecording();
            clock.Start();
        }
        catch(Exception ex){Dispose();ToolTip="无法监听输入。"+ex.Message;}
    }
    public void Dispose()
    {
        clock.Stop();
        capture?.Dispose();capture=null;
        device?.Dispose();device=null;Value=0;
    }
}

internal sealed class CameraStudio:Window
{
    private readonly MainWindow host;
    private Preferences P=>host.Prefs;
    private readonly CameraPreview camera=new();
    private readonly InputMeter meter=new();
    private readonly ComboBox source=new(){MinWidth=200,MaxWidth=375};
    private readonly ComboBox microphone=new(){MaxWidth=245};
    private readonly ComboBox resolution=new(){Width=118};
    private readonly Button mirror,beauty;
    private MemoWindow? notes;
    private readonly int[] heights=[0,720,1080,2160];
    private bool active;
    public CameraStudio(MainWindow host)
    {
        this.host=host;
        Title="相机 · DogSC"; Width=Math.Min(940,SystemParameters.WorkArea.Width);
        Height=Math.Min(700,SystemParameters.WorkArea.Height);
        MinWidth=650;MinHeight=440;WindowStartupLocation=WindowStartupLocation.CenterScreen;
        this.Paint("Sheet");this.Tone("Ink");FontFamily=Sky.Family;
        var body=new DockPanel();
        Content=body;
        var row=Sky.Pair(Sky.Row(new Symbol("camera",18),Sky.Label("相机",15,"Ink",true).Space(7,0,18),source),
            Sky.Row(resolution,Sky.Button("提词器",ToggleMemo,"Tool","recNote").Space(8)),38).Space(16,10,16,10);
        DockPanel.SetDock(row,Dock.Top);body.Children.Add(row);
        source.ItemsSource=host.Cameras;source.SelectedItem=P.Camera;
        microphone.ItemsSource=host.Microphones;
        microphone.SelectedItem=host.Microphones.FirstOrDefault(d=>d.Id==P.MicId);
        resolution.ItemsSource=new string[]{"自动","720p","1080p","4K"};
        resolution.SelectedIndex=Math.Max(0,Array.IndexOf(heights,P.CameraResolution));
        mirror=Sky.Icon("mirror","镜像",()=>{P.Mirror=!P.Mirror;Preview();},20,38);
        beauty=Sky.Icon("sparkle","美颜",()=>{P.Beauty=!P.Beauty;Preview();},20,38);
        var record=Sky.Icon("record","开始录制",host.RecordCamera,55,62).Tone("Accent");
        var audio=Sky.Toggle(P.Mic,x=>{P.Mic=x;Listen();},"麦克风");
        var left=Sky.Row(new Symbol("microphone",17),audio.Space(6,0,9),Sky.Column(microphone,meter.Space(0,4)));
        var bottom=new Grid{Height=84,Margin=new Thickness(18,0,18,0)};
        left.HorizontalAlignment=HorizontalAlignment.Left;
        bottom.Children.Add(left);
        bottom.Children.Add(record);
        var right=Sky.Row(mirror,beauty,Sky.Button("返回录制条",Close,"Tool"));
        right.HorizontalAlignment=HorizontalAlignment.Right;
        bottom.Children.Add(right);
        DockPanel.SetDock(bottom,Dock.Bottom);body.Children.Add(bottom);body.Children.Add(camera);
        source.SelectionChanged+=(_,_)=>{P.Camera=(string?)source.SelectedItem??"";Preview();};
        microphone.SelectionChanged+=(_,_)=>{P.MicId=(microphone.SelectedItem as DeviceChoice)?.Id??"";Listen();};
        resolution.SelectionChanged+=(_,_)=>{P.CameraResolution=heights[resolution.SelectedIndex];Preview();};
        Loaded+=(_,_)=>{ResumePreview();if(P.Teleprompter)ToggleMemo();};
        Closed+=async (_,_)=>{active=false;P.Save();notes?.Close();meter.Dispose();await camera.StopAsync();};
        KeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Escape)Close();};
    }
    private void Preview()
    {
        if(!active)return;
        mirror.Tone(P.Mirror?"Accent":"Ink");beauty.Tone(P.Beauty?"Accent":"Ink");
        camera.Start(P.Camera,P.Mirror,P.Beauty?P.BeautyStrength:0,P.CameraResolution);
    }
    private void Listen()
    {
        if(!active)return;
        microphone.IsEnabled=P.Mic;
        if(P.Mic)meter.Start(P.MicId);else meter.Dispose();
    }
    private void ToggleMemo()
    {
        if(notes!=null){notes.Close();return;}
        notes=new MemoWindow(P);
        notes.Closed+=(_,_)=>notes=null;
        try{notes.Open();P.Teleprompter=true;}
        catch(Exception ex){notes=null;MessageBox.Show(this,ex.Message);}
    }
    internal async Task ReleaseForRecordingAsync()
    {
        active=false;meter.Dispose();notes?.Close();
        await camera.StopAsync();
        Hide();
    }
    internal void ResumePreview()
    {
        active=true;if(!IsVisible)Show();
        Preview();
        Listen();
    }
}
