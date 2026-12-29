using Microsoft.Win32;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Shell;
using Rectangle=System.Drawing.Rectangle;
using Screen=System.Windows.Forms.Screen;

namespace DogSC.Windows;

public partial class MainWindow
{
    private const int StopKey=1269, PauseKey=1270, MarkKey=1271;
    private nint handle;
    private bool registered, pauseKey, markKey, displayChanged, refreshInProgress;
    private Screen[] screens=[];
    private CaptureTarget? target;
    private CaptureRequest? liveRequest;
    private CaptureRun? run;
    private RecordingBar? bar;
    private WindowState restore;
    private VideoEncoding liveCodec;
    private string folder="", sessionFolder="", sessionProject="", targetName="";
    private readonly List<RecordedTake> sessionTakes=[];
    private TimeSpan beforePause;
    private int partNumber;
    private long nextDiskCheck;
    private string? interruption;

    private void SetupRecorder()
    {
        string parent=Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        if(string.IsNullOrWhiteSpace(parent))parent=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        SetRecordingFolder(Path.Combine(parent,"DogSC"));
        EncoderSelect.ItemsSource=OutputDialog.Engines;
        EncoderSelect.SelectedIndex=0;
        RefreshDisplays();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        handle=new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(handle)?.AddHook(WindowMessage);
    }

    private nint WindowMessage(nint hwnd,int message,nint key,nint data,ref bool handled)
    {
        if(message==0x0312)
        {
            if(registered && key==StopKey)
            {
                handled=true;
                if(phase==Phase.Preparing)operation?.Cancel();
                else if(phase is Phase.Recording or Phase.Paused) Dispatcher.InvokeAsync(()=>StopCapture(this,new()));
            }
            else if(pauseKey && key==PauseKey)
            {
                handled=true;
                Dispatcher.InvokeAsync(()=>PauseCapture(this,new()));
            }
            else if(markKey && key==MarkKey)
            {
                handled=true;
                Dispatcher.InvokeAsync(()=>MarkCapture(this,new()));
            }
        }
        if(message==0x007E)
        {
            displayChanged=true;
            if(phase==Phase.Preparing)operation?.Cancel();
            Dispatcher.InvokeAsync(async ()=>
            {
                if(phase is Phase.Recording or Phase.Paused)
                {
                    interruption="显示器布局发生变化，录制已停止。";
                    await EndCaptureAsync(false);
                }
                if(phase==Phase.Idle && displayChanged)RefreshDisplays();
            });
        }
        return 0;
    }

    internal bool RegisterShortcut()
    {
        registered=registered||RegisterHotKey(handle,StopKey,0x4006,0x78);
        pauseKey=pauseKey||RegisterHotKey(handle,PauseKey,0x4006,0x79);
        markKey=markKey||RegisterHotKey(handle,MarkKey,0x4003,0x4D);
        return registered;
    }

    internal void ReleaseShortcut()
    {
        if(registered)UnregisterHotKey(handle,StopKey);
        if(pauseKey)UnregisterHotKey(handle,PauseKey);
        if(markKey)UnregisterHotKey(handle,MarkKey);
        registered=pauseKey=markKey=false;
    }

    private void RefreshDisplays()
    {
        bool invalidate=displayChanged;
        displayChanged=false;
        screens=Screen.AllScreens.OrderByDescending(s=>s.Primary).ToArray();
        Displays.ItemsSource=screens.Select((s,i)=>$"{(s.Primary?"主屏幕":$"屏幕 {i+1}")}    ·    {s.Bounds.Width} × {s.Bounds.Height}").ToArray();
        Displays.SelectedIndex=0;
        if(invalidate)
        {
            target=null;
            FullMode.IsChecked=WindowMode.IsChecked=AreaMode.IsChecked=CameraMode.IsChecked=false;
            BoundsText.Text="显示器布局已变，请重新选择范围。";
            RecordButton.IsEnabled=false;
        }
    }

    private async void RefreshInputs(object sender,RoutedEventArgs e)
    {
        try {await RefreshDevicesAsync();Notify("已刷新可用输入设备。");}
        catch(Exception ex){Problem(ex);}
    }

    private async Task RefreshDevicesAsync()
    {
        if(refreshInProgress)return;
        refreshInProgress=true;
        RefreshDevices.IsEnabled=false;
        try
        {
            foreach(var (box,system) in new[] {(SystemDevice,true),(MicDevice,false)})
            {
                string? previous=(box.SelectedItem as DeviceChoice)?.Id;
                try
                {
                    var items=AudioDevices.List(system);
                    box.ItemsSource=items;
                    var selected=items.FirstOrDefault(s=>s.Id==previous);
                    box.SelectedItem=selected??items[0];
                    if(selected==null && !string.IsNullOrEmpty(previous))
                    {
                        if(system)SystemCheck.IsChecked=false;else MicCheck.IsChecked=false;
                    }
                    if(items.Count==1 && items[0].Name.StartsWith("默认") && !items[0].Name.Contains('·'))
                    {
                        if(system)SystemCheck.IsChecked=false;else MicCheck.IsChecked=false;
                    }
                }
                catch(Exception ex)
                {
                    if(system) SystemCheck.IsChecked=false;else MicCheck.IsChecked=false;
                    Notify("设备枚举失败。"+ex.Message);
                }
            }
            string? camera=CamDevice.SelectedItem as string;
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            var cameras=await CaptureTarget.CamerasAsync(Tools,timeout.Token);
            CamDevice.ItemsSource=cameras;
            CamDevice.SelectedIndex=cameras.Contains(camera??"")?Array.IndexOf(cameras.ToArray(),camera):0;
            if(camera!=null && !cameras.Contains(camera))CamCheck.IsChecked=false;
            if(target?.IsCamera==true)UpdateTarget();
        }
        catch(OperationCanceledException){Notify("摄像头枚举超时，可稍后刷新。");}
        finally {refreshInProgress=false;RefreshDevices.IsEnabled=true;}
    }

    private void SwitchDisplay(object sender,SelectionChangedEventArgs e)
    {
        if(Displays.SelectedIndex>=0)FullDisplay(sender,e);
    }

    private void FullDisplay(object sender,RoutedEventArgs e)
    {
        if(Displays.SelectedIndex<0)return;
        var bounds=screens[Displays.SelectedIndex].Bounds;
        target=new CaptureTarget(new Rectangle(bounds.X,bounds.Y,bounds.Width&~1,bounds.Height&~1));
        targetName="整个屏幕";
        UpdateTarget();
    }

    private void SelectRegion(object sender,RoutedEventArgs e)
    {
        if(Displays.SelectedIndex<0)return;
        Pause();
        var overlay=new AreaSelector(screens[Displays.SelectedIndex].Bounds){Owner=this};
        if(overlay.ShowDialog()==true){target=new CaptureTarget(overlay.Result);targetName="所选区域";}
        UpdateTarget();
    }

    private void SelectWindow(object sender,RoutedEventArgs e)
    {
        Pause();
        try
        {
            var choice=new WindowPicker{Owner=this};
            if(choice.ShowDialog()==true && choice.Target!=null)
                UseWindow(choice.Target,choice.TargetName??"所选窗口");
        }
        catch(Exception ex){Problem(ex);}
        UpdateTarget();
    }

    internal void UseWindow(CaptureTarget chosen,string name)
    {
        if(!chosen.IsWindow || chosen.CurrentBounds().IsEmpty)
            throw new InvalidOperationException("录制目标窗口已关闭。");
        target=chosen;
        targetName=name;
        UpdateTarget();
    }

    private void CameraOnly(object sender,RoutedEventArgs e)
    {
        target=new(default,Camera:"");
        targetName="仅录摄像头";
        UpdateTarget();
    }

    private void InputChanged(object sender,RoutedEventArgs e) => UpdateTarget();

    private void UpdateTarget()
    {
        bool liveCamera=target?.IsCamera==true, window=target?.IsWindow==true;
        bool area=target!=null && !liveCamera && !window && targetName=="所选区域";
        FullMode.IsChecked=target!=null && !area && !window && !liveCamera;
        AreaMode.IsChecked=area;WindowMode.IsChecked=window;CameraMode.IsChecked=liveCamera;
        Displays.Visibility=Visible(!window&&!liveCamera);
        if(!CamCheck.IsEnabled && !liveCamera)CamCheck.IsChecked=false;
        CamCheck.IsEnabled=TrackClicks.IsEnabled=CursorOn.IsEnabled=!liveCamera;
        if(liveCamera)CamCheck.IsChecked=true;
        if(target==null){RecordButton.IsEnabled=false;return;}
        RecordButton.IsEnabled=true;
        string size=liveCamera ? "相机原生输入" : $"{target.Bounds.Width} × {target.Bounds.Height}";
        BoundsText.Text=window?$"{size}   ·   {targetName}":$"{targetName}    ·    {size}";
        BoundsText.ToolTip=BoundsText.Text;
        WelcomeBadge.Text=$"{size}    ·    {(Rate60.IsChecked==true?60:30)} fps";
    }

    private void ChooseFolder(object sender,RoutedEventArgs e)
    {
        var dialog=new OpenFolderDialog{Title="选择保存录制文件的文件夹"};
        if(Directory.Exists(folder))dialog.InitialDirectory=folder;
        if(dialog.ShowDialog(this)!=true)return;
        SetRecordingFolder(dialog.FolderName);
    }

    internal void SetRecordingFolder(string path)
    {
        folder=Path.GetFullPath(path);
        string videos=Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        FolderName.Text=!string.IsNullOrEmpty(videos) && folder.Equals(Path.Combine(videos,"DogSC"),StringComparison.OrdinalIgnoreCase)
            ? "视频  /  DogSC" : folder;
        FolderName.ToolTip=folder;
    }

    private void ShowFolder(object sender,RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo(folder){UseShellExecute=true});
        }
        catch(Exception ex){Problem(ex);}
    }

    internal CaptureRequest ReadInputs()
    {
        if(target==null || displayChanged)throw new InvalidOperationException("请重新选择录制范围。");
        if(!target.IsWindow && !target.IsCamera && !Screen.AllScreens.Any(s=>s.Bounds.Contains(target.Bounds)))
            throw new InvalidOperationException("屏幕布局已经变化，请重新选择范围。");
        string? camera=CamCheck.IsChecked==true||target.IsCamera
            ? CamDevice.SelectedItem as string??throw new InvalidOperationException("请选择摄像头，可以用右上角刷新按钮重新查找设备。"):null;
        var current=target with {Cursor=CursorOn.IsChecked==true,Camera=target.IsCamera?camera:null};
        if(current.IsWindow)
        {
            current=current with{Bounds=current.CurrentBounds()};
            if(current.Bounds.Width<32||current.Bounds.Height<32)throw new InvalidOperationException("目标窗口不可用，请先还原它。");
        }
        string? Device(CheckBox toggle,ComboBox select) => toggle.IsChecked==true
            ? (select.SelectedItem as DeviceChoice)?.Id??throw new InvalidOperationException("请先选择声音设备。"):null;
        return new(current,Rate60.IsChecked==true?60:30,TrackClicks.IsChecked==true,
            (EncoderKind)Math.Max(0,EncoderSelect.SelectedIndex),Device(SystemCheck,SystemDevice),Device(MicCheck,MicDevice),
            target.IsCamera?null:camera);
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint window,int id,uint mods,uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint window,int id);
}
