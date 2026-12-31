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
    internal readonly Preferences Prefs=Preferences.Load();
    internal List<DeviceChoice> Speakers {get;private set;}=[];
    internal List<DeviceChoice> Microphones {get;private set;}=[];
    internal string[] Cameras {get;private set;}=[];
    internal bool DevicesReady=>!refreshInProgress;
    private RecorderIsland? bar;
    private CaptureTarget? target;
    private CaptureRequest? liveRequest;
    private CaptureRun? run;
    private WindowState restore;
    private VideoEncoding liveCodec;
    private string folder="", sessionFolder="", sessionProject="";
    private readonly List<RecordedTake> sessionTakes=[];
    private TimeSpan beforePause;
    private int partNumber;
    private long nextDiskCheck;
    private string? interruption;

    private void SetupRecorder()
    {
        string parent=Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        if(string.IsNullOrWhiteSpace(parent))parent=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        Sky.Reduce=Prefs.ReduceMotion;
        Sky.SetTheme(Prefs.Dark);
        folder=Prefs.Folder.Length>0 ? Prefs.Folder : Path.Combine(parent,"DogSC");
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
        displayChanged=false;
        target=null;
    }

    internal async Task RefreshDevicesAsync()
    {
        if(refreshInProgress)return;
        refreshInProgress=true;
        try
        {
            try { Speakers=AudioDevices.List(true).ToList(); }
            catch(Exception ex){Notify("播放设备枚举失败。"+ex.Message);}
            try { Microphones=AudioDevices.List(false).ToList(); }
            catch(Exception ex){Notify("录音设备枚举失败。"+ex.Message);}
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            Cameras=(await CaptureTarget.CamerasAsync(Tools,timeout.Token)).ToArray();
            if(string.IsNullOrEmpty(Prefs.Camera))Prefs.Camera=Cameras.FirstOrDefault()??"";
        }
        catch(OperationCanceledException){Notify("摄像头枚举超时，可稍后刷新。");}
        catch(Exception ex){Notify(ex.Message);}
        finally {refreshInProgress=false;}
    }

    internal string Folder=>folder;
    internal void SetRecordingFolder(string path)
    {
        folder=Path.GetFullPath(path);
        Prefs.Folder=folder;Prefs.Save();
    }
    internal void ChooseFolder(Window owner)
    {
        var dialog=new OpenFolderDialog{Title="选择保存录制文件的文件夹"};
        if(Directory.Exists(folder))dialog.InitialDirectory=folder;
        if(dialog.ShowDialog(owner)==true)SetRecordingFolder(dialog.FolderName);
    }
    internal void RevealFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo(path){UseShellExecute=true});
        }
        catch(Exception ex){Problem(ex);}
    }
    private void ShowFolder(object sender,RoutedEventArgs e)=>RevealFolder(folder);

    internal void UseWindow(CaptureTarget chosen,string name)
    {
        if(!chosen.IsWindow || chosen.CurrentBounds().IsEmpty)
            throw new InvalidOperationException("录制目标窗口已关闭。");
        target=chosen;
    }

    internal CaptureRequest ReadInputs()
    {
        if(target==null || displayChanged)throw new InvalidOperationException("请重新选择录制范围。");
        if(!target.IsWindow && !target.IsCamera && !Screen.AllScreens.Any(s=>s.Bounds.Contains(target.Bounds)))
            throw new InvalidOperationException("屏幕布局已经变化，请重新选择范围。");
        bool mobile=Prefs.Mode==SourceMode.Device && target.IsCamera;
        bool solo=target.IsCamera&&!mobile;
        if((solo||Prefs.Cam) && string.IsNullOrWhiteSpace(Prefs.Camera))throw new InvalidOperationException("请在摄像头菜单中选取设备。");
        if(mobile && string.IsNullOrWhiteSpace(Prefs.Mobile))throw new InvalidOperationException("请在设备列表中选择视频源。");
        if(mobile && Prefs.Cam && Prefs.Camera==Prefs.Mobile)throw new InvalidOperationException("设备与画中画不能使用同一路视频输入。");
        if(mobile && Prefs.SystemSound && string.IsNullOrWhiteSpace(Prefs.DeviceAudioId))throw new InvalidOperationException("请在设备声音中选择采集卡的声音输入，或关闭设备声音。");
        var current=target with {Cursor=Prefs.ShowPointer&&!Prefs.CollectPointer,Camera=mobile?Prefs.Mobile:solo?Prefs.Camera:null,
            HideDesktop=Prefs.HideDesktop,HideTaskbar=Prefs.HideTaskbar,
            Keyboard=Prefs.Keys&&!target.IsCamera,CameraHeight=mobile?0:Prefs.CameraResolution, MaxHeight=Prefs.MaxHeight,Quality=Prefs.CaptureQuality(target.IsWindow),
            MirrorCamera=solo&&Prefs.Mirror,Beauty=solo&&Prefs.Beauty?Prefs.BeautyStrength:0};
        if(current.IsWindow)
        {
            current=current with{Bounds=current.CurrentBounds()};
            if(current.Bounds.Width<32||current.Bounds.Height<32)throw new InvalidOperationException("目标窗口不可用，请先还原它。");
        }
        return new(current,Prefs.Fps,Prefs.CollectPointer && !target.IsCamera,Prefs.Encoder,
            !solo && Prefs.SystemSound ? (mobile?Prefs.DeviceAudioId:Prefs.SystemId):null,
            Prefs.Mic?Prefs.MicId:null, !solo&&Prefs.Cam?Prefs.Camera:null, Prefs.Codec, mobile,
            Prefs.SystemSound&&current.IsWindow&&Prefs.ApplicationSound,Prefs.CameraResolution,
            Prefs.Beauty?Prefs.BeautyStrength:0,Prefs.ShowCameraBubble&&(solo||Prefs.Cam));
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint window,int id,uint mods,uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint window,int id);
}
