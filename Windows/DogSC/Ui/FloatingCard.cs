using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Forms=System.Windows.Forms;

namespace DogSC.Windows;

internal class FloatingCard : Window
{
    internal Border Face {get;}
    protected const int ShadowMargin=17;
    public FloatingCard(double width,double height=double.NaN,int radius=14)
    {
        Title="DogSC";
        WindowStyle=WindowStyle.None;
        AllowsTransparency=true;
        Background=Brushes.Transparent;
        ResizeMode=ResizeMode.NoResize;
        ShowInTaskbar=false;
        Topmost=true;
        FontFamily=Sky.Family;
        FontSize=13;
        this.Tone("Ink");
        SizeToContent=double.IsNaN(height)?SizeToContent.Height:SizeToContent.Manual;
        Width=width+2*ShadowMargin;
        if(!double.IsNaN(height))Height=height+2*ShadowMargin;
        Face=new Border
        {
            Margin=new Thickness(ShadowMargin),CornerRadius=new CornerRadius(radius),
            BorderBrush=new SolidColorBrush(Color.FromArgb(29,75,81,93)),BorderThickness=new Thickness(.65),
            Effect=Sky.Shadow(15,4,.23)
        }.Paint("Tools");
        Content=Face;
    }

    public bool Protect()
    {
        var handle=new WindowInteropHelper(this).EnsureHandle();
        return SetWindowDisplayAffinity(handle,0x11);
    }

    public void PlaceNear(FrameworkElement anchor,bool above=false,int gap=7)
    {
        if(Application.Current is not App && Left< -10000)return;
        var origin=anchor.PointToScreen(new Point(0,0));
        var bottom=anchor.PointToScreen(new Point(anchor.ActualWidth,anchor.ActualHeight));
        var display=Forms.Screen.FromPoint(new((int)origin.X,(int)origin.Y)).WorkingArea;
        var hwnd=new WindowInteropHelper(this).EnsureHandle();
        double scale=VisualTreeHelper.GetDpi(anchor).DpiScaleX;
        double w=Width*scale,h=(double.IsNaN(Height)?ActualHeight:Height)*scale;
        int offset=(int)Math.Round(ShadowMargin*scale);
        double left=(origin.X+bottom.X-w)/2;
        double top=bottom.Y+gap*scale-offset;
        if((above||top+h-offset>display.Bottom-4)&&origin.Y-h+offset-gap*scale>display.Top)
            top=origin.Y-h+offset-gap*scale;
        left=Math.Clamp(left,display.Left+4-offset,Math.Max(display.Left+4-offset,display.Right-w+offset-4));
        top=Math.Clamp(top,display.Top+4-offset,Math.Max(display.Top+4-offset,display.Bottom-h+offset-4));
        SetWindowPos(hwnd,0,(int)Math.Round(left),(int)Math.Round(top),0,0,0x15);
    }

    public void DockTo(FrameworkElement anchor,bool above=false,int gap=7)
    {
        WindowStartupLocation=WindowStartupLocation.Manual;
        Opacity=0;
        if(Application.Current is not App){Left=Top=-20000;ShowActivated=false;}
        Show();
        UpdateLayout();
        PlaceNear(anchor,above,gap);
        Opacity=1;
        Sky.Reveal(Face);
    }

    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(nint hwnd,uint value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint h,nint after,int x,int y,int w,int hgt,uint options);
}

internal sealed class FlyCard : FloatingCard
{
    private readonly StackPanel stack=new();
    private readonly ScrollViewer scroll;
    private readonly FrameworkElement anchor;
    private readonly bool above;
    private bool ready;
    public bool Hold {get;set;}
    internal Thickness ContentInset {set=>stack.Margin=value;}
    public FlyCard(FrameworkElement anchor,double width=312,bool above=false) :base(width)
    {
        this.anchor=anchor;this.above=above;
        Owner=GetWindow(anchor);
        Topmost=Owner?.Topmost==true;
        MaxHeight=Math.Max(280,SystemParameters.WorkArea.Height-70);
        scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Content=stack};
        Face.Child=scroll;
        stack.Margin=new Thickness(19,15,19,16);
        Deactivated+=(_,_)=>Dispatcher.InvokeAsync(()=>
        {
            if(ready && !IsActive && !Hold && IsVisible)Close();
        });
        PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){e.Handled=true;Close();}};
        Closed+=(_,_)=>ready=false;
    }
    public void Page(string title,Action<StackPanel> content,Action? back=null)
    {
        stack.Children.Clear();
        if(title.Length>0)
        {
            var name=Sky.Label(title,14,"Ink",true);
            var top=Sky.Pair(back==null ? name:Sky.Row(Sky.Icon("chevronLeft","返回",back,15,25).Space(-6,0,3),name),Sky.Icon("close","关闭",Close,16,25).Paint("Hot"),28);
            stack.Children.Add(top.Space(0,0,0,8));
        }
        content(stack);
        scroll.ScrollToTop();
        if(IsVisible){UpdateLayout();PlaceNear(anchor,above);Sky.Reveal(stack);}
    }
    public void Present(bool protect=false)
    {
        if(protect&&!Protect())throw new InvalidOperationException("无法从录屏中排除控制窗口。");
        DockTo(anchor,above);ready=true;
    }
}
