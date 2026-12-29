using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace DogSC.Windows;

internal partial class RecordingBar : Window
{
    internal event Action? PauseClicked, StopClicked, MarkClicked;
    internal RecordingBar()
    {
        InitializeComponent();
        var area=SystemParameters.WorkArea;
        Left=area.Left+(area.Width-Width)*.5;
        Top=area.Top+15;
    }
    internal bool TryShow()
    {
        nint handle=new WindowInteropHelper(this).EnsureHandle();
        if (!SetWindowDisplayAffinity(handle,0x11)) return false; // WDA_EXCLUDEFROMCAPTURE
        Show();
        return true;
    }
    internal void Display(TimeSpan time,CaptureRun? run,bool paused,bool busy)
    {
        Time.Text=time.ToString(@"hh\:mm\:ss");
        Encoder.Text=busy?"正在整理…":paused?"已暂停":run?.Engine;
        Led.Fill=paused?Brushes.Gold:Brushes.Tomato;
        Sys.Value=Math.Sqrt(run?.SystemLevel??0);
        Mic.Value=Math.Sqrt(run?.MicrophoneLevel??0);
        Marker.IsEnabled=!paused && !busy;
        PauseKey.Content=paused?"继续":"暂停";
        PauseKey.IsEnabled=Finish.IsEnabled=!busy;
    }
    private void PauseAction(object sender,RoutedEventArgs e)=>PauseClicked?.Invoke();
    private void MarkAction(object sender,RoutedEventArgs e)=>MarkClicked?.Invoke();
    private void StopAction(object sender,RoutedEventArgs e)=>StopClicked?.Invoke();
    private void HideBar(object sender,RoutedEventArgs e)=>Hide();
    private void MoveWindow(object sender,MouseButtonEventArgs e)
    {
        if(e.LeftButton==MouseButtonState.Pressed)DragMove();
    }
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(nint hwnd,uint affinity);
}
