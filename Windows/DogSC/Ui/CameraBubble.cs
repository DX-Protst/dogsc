using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace DogSC.Windows;

internal enum CameraShape { Circle, RoundedSquare, SourceAspect }

/// Kept independent from the movie's PiP mask. Moving this monitor never moves the recorded camera.
internal sealed class CameraBubble:Window
{
    private const double Edge=12;
    private readonly Grid aperture=new(){Background=new SolidColorBrush(Color.FromRgb(26,27,30))};
    private readonly ImageBrush shot=new(){Stretch=Stretch.UniformToFill,AlignmentX=AlignmentX.Center,AlignmentY=AlignmentY.Center};
    private readonly TextBlock state=Sky.Label("",13,"Inverse",true);
    private readonly TextBlock device=Sky.Label("",12,"Inverse");
    private readonly DispatcherTimer pulse=new(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(42)};
    private CameraShape shape;
    private double aspect;
    private Func<CameraTap?>? source;
    private Func<string>? status;
    private bool positioned;
    internal Size Aperture=>new(aperture.Width,aperture.Height);
    internal double Radius {get;private set;}
    internal CameraBubble()
    {
        Title="摄像头悬浮窗 · DogSC";
        WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;
        WindowStartupLocation=WindowStartupLocation.Manual;
        AllowsTransparency=true;Background=Brushes.Transparent;
        Topmost=true;ShowActivated=false;ShowInTaskbar=false;
        FontFamily=Sky.Family;
        var surround=new Border{Margin=new Thickness(Edge),Effect=Sky.Shadow(11,3,.30),Child=aperture};
        Content=surround;
        aperture.Children.Add(new Border{Background=shot});
        state.Foreground=device.Foreground=Brushes.White;
        state.TextAlignment=device.TextAlignment=TextAlignment.Center;
        state.TextWrapping=TextWrapping.Wrap;
        device.TextTrimming=TextTrimming.CharacterEllipsis;device.Opacity=.7;
        var message=Sky.Column(state,device.Space(0,6));
        message.Margin=new Thickness(22,0,22,0);
        message.VerticalAlignment=VerticalAlignment.Center;
        aperture.Children.Add(message);
        MouseLeftButtonDown+=(_,e)=>Sky.Drag(this,e);
        pulse.Tick+=(_,_)=>Refresh();
        Closed+=(_,_)=>{pulse.Stop();source=null;status=null;shot.ImageSource=null;};
        SizeTo(CameraShape.Circle,16d/9);
    }

    internal void SizeTo(CameraShape next,double ratio)
    {
        ratio=Math.Clamp(ratio,.1,10);
        if(shape==next&&Math.Abs(aspect-ratio)<.0001)return;
        shape=next;aspect=ratio;
        double w=240,h=240;
        if(next==CameraShape.SourceAspect){w=288*Math.Min(1,ratio);h=288/Math.Max(1,ratio);}
        Radius=next switch {CameraShape.Circle=>120,CameraShape.RoundedSquare=>42,_=>Math.Min(28,Math.Min(w,h)*.16)};
        if(positioned){Left+=(Width-w-2*Edge)/2;Top+=(Height-h-2*Edge)/2;}
        Width=w+2*Edge;Height=h+2*Edge;
        aperture.Width=w;aperture.Height=h;
        aperture.Clip=new RectangleGeometry(new Rect(0,0,w,h),Radius,Radius);
    }
    internal void Prepare(CameraShape next,bool mirror,string name,Func<CameraTap?> read,Func<string>? current=null)
    {
        status=current;source=read;
        shot.RelativeTransform=new ScaleTransform(mirror?-1:1,1,.5,.5);
        SizeTo(next,aspect);
        device.Text=name;
        Refresh();
    }
    internal bool Display(RecorderIsland bar)
    {
        if(!IsVisible)
        {
            var h=new WindowInteropHelper(this).EnsureHandle();
            if(!SetWindowDisplayAffinity(h,0x11))return false;
            if(!positioned)
            {
                var bounds=Forms.Screen.FromHandle(new WindowInteropHelper(bar).Handle).WorkingArea;
                double dpi=VisualTreeHelper.GetDpi(bar).DpiScaleX;
                SetWindowPos(h,0,(int)(bounds.Right-(Width+24)*dpi),(int)(bounds.Top+(bounds.Height-Height*dpi)/2),0,0,0x15);
                positioned=true;
            }
            Show();
        }
        pulse.Start();
        return true;
    }
    private void Refresh()
    {
        BitmapSource? frame=source?.Invoke()?.Newest();
        if(frame!=null)SizeTo(shape,frame.PixelWidth/(double)frame.PixelHeight);
        shot.ImageSource=frame;
        var text=status?.Invoke();
        state.Text=frame!=null?"":string.IsNullOrEmpty(text)?"正在连接摄像头…":text;
        device.Visibility=frame!=null?Visibility.Collapsed:Visibility.Visible;
    }

    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(nint hwnd,uint value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int w,int h,uint flags);
}

internal sealed partial class RecorderIsland
{
    private readonly CameraPreview waitingCamera=new(false){Height=160};
    private CameraBubble? bubble;
    private bool cameraRequested,cameraMenu;
    private CameraTap? liveFeed;

    private void CloseCameraMonitor(){bubble?.Close();bubble=null;}
    private void Monitor(Func<CameraTap?> feed,Func<string>? status=null)
    {
        if(!P.ShowCameraBubble||!IsVisible){CloseCameraMonitor();return;}
        bubble??=new CameraBubble();
        bubble.Prepare(P.BubbleShape,P.Mirror,P.Camera,feed,status);
        if(!bubble.Display(this))CloseCameraMonitor();
    }
    internal void UpdateCameraMonitor()
    {
        if(state!=0)
        {
            if(liveFeed!=null)Monitor(()=>liveFeed);
            return;
        }
        // Merely cycling through the sources does not open hardware. Clicking the camera control
        // arms standby preview for this session only. Never access a camera in automated UI checks.
        if(Application.Current is App&&cameraRequested&&IsVisible&&P.Cam&&P.Mode!=SourceMode.Camera&&
           (P.ShowCameraBubble||cameraMenu)&&!string.IsNullOrWhiteSpace(P.Camera))
        {
            waitingCamera.Start(P.Camera,P.Mirror,P.Beauty?P.BeautyStrength:0,P.CameraResolution);
            Monitor(()=>waitingCamera.Tap,()=>waitingCamera.Status);
        }
        else _=ReleaseMonitor();
    }
    internal void Watch(CameraTap? feed)
    {
        liveFeed=feed;
        if(feed==null){CloseCameraMonitor();return;}
        Monitor(()=>feed);
    }
    internal Task ReleaseMonitor()
    {
        liveFeed=null;
        CloseCameraMonitor();
        return waitingCamera.StopAsync();
    }
}
