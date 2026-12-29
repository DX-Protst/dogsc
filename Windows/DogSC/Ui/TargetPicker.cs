using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using Forms=System.Windows.Forms;
using RectI=System.Drawing.Rectangle;
using Pixel=System.Drawing.Point;
using Grip=DogSC.Windows.AreaSelector.Grip;

namespace DogSC.Windows;

/// One selector across the virtual desktop. Hover, lock and confirm are separate operations.
internal sealed class TargetPicker : Window
{
    private readonly SourceMode mode;
    private readonly RectI desktop=Forms.SystemInformation.VirtualScreen;
    private readonly Canvas canvas=new(){Background=new SolidColorBrush(Color.FromArgb(1,0,0,0)),ClipToBounds=true};
    private readonly System.Windows.Shapes.Path shade=new(){Fill=new SolidColorBrush(Color.FromArgb(108,9,13,20)),IsHitTestVisible=false};
    private readonly Border frame=new(){BorderBrush=Brushes.White,BorderThickness=new Thickness(2),IsHitTestVisible=false};
    private readonly Canvas grips=new(){IsHitTestVisible=false};
    private readonly Border controls=new(){CornerRadius=new CornerRadius(14),Padding=new Thickness(9),Effect=Sky.Shadow()};
    private readonly TextBlock title=Sky.Label("",12,"Ink",true);
    private readonly TextBlock hint=Sky.Label("",11,"Muted");
    private readonly TextBox width=Dimension("宽度"),height=Dimension("高度");
    private readonly ComboBox proportions=new(){Width=95,Height=29,ItemsSource=new[]{"自由","16 : 9","正方形","9 : 16","4 : 3","锁定比例"}};
    private readonly Button accept,lockButton;
    private readonly StackPanel dimensions;
    private readonly IReadOnlyList<(string Title,CaptureTarget Target)> choices;
    private readonly List<RectI> displays;
    private RectI box,display,before,oldDisplay;
    private Pixel press;
    private int index=-1;
    private bool locked,dragging;
    private double ratio;
    private Grip grip;
    public CaptureTarget? Selection{get;private set;}
    public TargetPicker(SourceMode mode)
    {
        this.mode=mode;
        displays=Forms.Screen.AllScreens.OrderByDescending(s=>s.Primary).Select(s=>s.Bounds).ToList();
        choices=mode==SourceMode.Window?CaptureTarget.VisibleWindows():[];
        if(mode==SourceMode.Window && choices.Count==0)throw new InvalidOperationException("没有可以录制的可见窗口。");
        Title="DogSC · 选择录制范围";
        WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;AllowsTransparency=true;
        Background=Brushes.Transparent;Topmost=true;ShowInTaskbar=false;WindowStartupLocation=WindowStartupLocation.Manual;
        FontFamily=new FontFamily("Segoe UI Variable, Microsoft YaHei UI");FontSize=13;this.Tone("Ink");
        Content=canvas;
        canvas.Children.Add(shade);canvas.Children.Add(frame);canvas.Children.Add(grips);canvas.Children.Add(controls);
        controls.Paint("Tools");
        var cancel=Sky.Icon("close","取消    Esc",()=>DialogResult=false);
        accept=Sky.Button("开始录制",Confirm,"Primary","record");
        accept.Height=32;
        lockButton=Sky.Icon("link","锁定或解除宽高比",()=>proportions.SelectedIndex=ratio==0?5:0,16,27);
        dimensions=Sky.Row(width,Sky.Label("×",13,"Muted").Space(5,0,5),height,lockButton.Space(3,0,5),proportions);
        proportions.SelectedIndex=0;
        proportions.SelectionChanged+=(_,_)=>SetRatio(proportions.SelectedIndex);
        var label=Sky.Column(title,hint.Space(0,2));
        label.VerticalAlignment=VerticalAlignment.Center;
        label.MaxWidth=294;
        var bar=Sky.Row(cancel,label.Space(5,0,10),dimensions.Space(0,0,13),accept);
        controls.Child=bar;
        controls.MouseMove+=(_,e)=>{if(!dragging)e.Handled=true;};
        controls.MouseLeftButtonDown+=(_,e)=>e.Handled=true;
        foreach(var entry in new[]{width,height})
        {
            entry.GotKeyboardFocus+=(_,_)=>entry.SelectAll();
            entry.KeyDown+=(_,e)=>
            {
                if(e.Key==Key.Enter)
                {
                    if(int.TryParse(width.Text,out int w)&&int.TryParse(height.Text,out int h))
                    {
                        box=AreaSelector.Fit(box,display,w,h,ratio,entry==height);
                        Focus();Refresh();
                    }
                    else entry.SelectAll();
                    e.Handled=true;
                }
            };
        }
        Loaded+=(_,_)=>
        {
            SetWindowPos(new WindowInteropHelper(this).Handle,-1,desktop.X,desktop.Y,desktop.Width,desktop.Height,0);
            Activate();Focus();
            display=Forms.Screen.FromPoint(Forms.Cursor.Position).Bounds;
            Hover(Forms.Cursor.Position);Refresh();
        };
        SizeChanged+=(_,_)=>{if(IsLoaded)Refresh();};
        MouseLeftButtonDown+=Down;MouseMove+=MovePointer;MouseLeftButtonUp+=Up;
        MouseRightButtonDown+=(_,_)=>CancelStep();
        PreviewKeyDown+=KeyAction;
    }

    private static TextBox Dimension(string label)=>new(){Width=57,MinHeight=28,Padding=new Thickness(4,3,4,3),MaxLength=5,
        TextAlignment=TextAlignment.Center,ToolTip=label+"（像素），回车应用"};
    private bool Valid=>box.Width>=(mode==SourceMode.Area?64:32)&&box.Height>=(mode==SourceMode.Area?64:32);
    private static Pixel Physical()=>Forms.Cursor.Position;
    private Point Local(int x,int y)=>canvas.PointFromScreen(new Point(x,y));
    private Rect ToLocal(RectI r)=>new(Local(r.Left,r.Top),Local(r.Right,r.Bottom));
    private void Hover(Pixel point)
    {
        if(locked || dragging)return;
        display=Forms.Screen.FromPoint(point).Bounds;
        if(mode==SourceMode.Area)return;
        if(mode==SourceMode.Display)index=displays.IndexOf(display);
        else
        {
            index=-1;
            for(int i=0;i<choices.Count;i++)
                if(choices[i].Target.CurrentBounds().Contains(point)){index=i;break;}
        }
        Choose(index);
    }
    private void Choose(int at)
    {
        index=at;
        box=index<0?default:mode==SourceMode.Window?choices[index].Target.CurrentBounds():displays[index];
        if(box.IsEmpty)return;
        box.Width&=~1;box.Height&=~1;
        display=Forms.Screen.FromRectangle(box).Bounds;
    }
    private void Down(object sender,MouseButtonEventArgs e)
    {
        if(controls.IsMouseOver)return;
        Focus();
        press=Physical();
        if(mode!=SourceMode.Area)
        {
            if(locked && box.Contains(press)){Confirm();return;}
            locked=false;Hover(press);locked=Valid;Refresh();return;
        }
        before=box;oldDisplay=display;
        grip=(Keyboard.Modifiers&ModifierKeys.Alt)!=0?Grip.New:Hit(press);
        if(grip==Grip.New)display=Forms.Screen.FromPoint(press).Bounds;
        dragging=true;
        canvas.CaptureMouse();
        Refresh();
    }
    private Grip Hit(Pixel p)=>AreaSelector.Hit(box,p,(int)Math.Ceiling(7*VisualTreeHelper.GetDpi(canvas).DpiScaleX));
    private void MovePointer(object sender,MouseEventArgs e)
    {
        var end=Physical();
        if(dragging)
        {
            box=AreaSelector.Drag(display,before,press,end,grip,ratio);
            Refresh();return;
        }
        if(mode!=SourceMode.Area){if(!locked){Hover(end);Refresh();}return;}
        canvas.Cursor=Hit(end) switch
        {
            Grip.Left or Grip.Right=>Cursors.SizeWE,Grip.Top or Grip.Bottom=>Cursors.SizeNS,
            Grip.Move=>Cursors.SizeAll,
            (Grip.Top|Grip.Left) or (Grip.Bottom|Grip.Right)=>Cursors.SizeNWSE,
            (Grip.Top|Grip.Right) or (Grip.Bottom|Grip.Left)=>Cursors.SizeNESW,
            _=>Cursors.Cross
        };
        controls.Cursor=Cursors.Arrow;
    }
    private void Up(object sender,MouseButtonEventArgs e)
    {
        if(!dragging)return;
        box=AreaSelector.Drag(display,before,press,Physical(),grip,ratio);
        if(!Valid){box=before;display=oldDisplay;}
        dragging=false;locked=Valid;canvas.ReleaseMouseCapture();Refresh();
    }
    private void CancelStep()
    {
        if(Keyboard.FocusedElement is TextBox){Focus();Refresh();return;}
        if(dragging)
        {
            dragging=false;canvas.ReleaseMouseCapture();box=before;display=oldDisplay;locked=Valid;Refresh();return;
        }
        DialogResult=false;
    }
    private void SetRatio(int selected)
    {
        if(selected<0)return;
        ratio=selected<5?AreaSelector.Ratios[selected]:Valid?box.Width/(double)box.Height:0;
        if(Valid&&ratio>0)box=AreaSelector.Fit(box,display,box.Width,box.Height,ratio);
        lockButton.Tone(ratio==0?"Mark":"Accent");
        Refresh();
    }
    private void KeyAction(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.Escape){CancelStep();e.Handled=true;return;}
        if(Keyboard.FocusedElement is TextBox || proportions.IsDropDownOpen)return;
        int direction=e.Key is Key.Left or Key.Up?-1:1;
        int n=e.Key>=Key.D1&&e.Key<=Key.D9?(int)e.Key-(int)Key.D1:-1;
        if(e.Key==Key.Enter&&!dragging)Confirm();
        else if(mode==SourceMode.Area)
        {
            int step=Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)?10:1;
            if(n is >=0 and <5)proportions.SelectedIndex=n;
            else if(e.Key==Key.R){box=default;locked=false;}
            else if(e.Key is Key.Left or Key.Right)box=AreaSelector.Move(box,display,direction*step,0);
            else if(e.Key is Key.Up or Key.Down)box=AreaSelector.Move(box,display,0,direction*step);
            else return;
            Refresh();
        }
        else
        {
            int count=mode==SourceMode.Window?choices.Count:displays.Count;
            if(e.Key==Key.Tab&&Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))direction=-1;
            if(n>=0&&n<count)Choose(n);
            else if(e.Key is Key.Tab or Key.Left or Key.Right or Key.Up or Key.Down)Choose((Math.Max(-1,index)+count+direction)%count);
            else return;
            locked=Valid;Refresh();
        }
        e.Handled=true;
    }
    private void Confirm()
    {
        if(!Valid)return;
        if(mode==SourceMode.Window)
        {
            var candidate=choices[index].Target;
            if(candidate.CurrentBounds().IsEmpty){box=default;locked=false;Refresh();return;}
            Selection=candidate with{Bounds=candidate.CurrentBounds()};
        }
        else Selection=new(box);
        DialogResult=true;
    }
    private void Refresh()
    {
        if(!IsLoaded || display.IsEmpty)return;
        var full=new RectangleGeometry(new Rect(canvas.RenderSize));
        var rect=box.IsEmpty?Rect.Empty:ToLocal(box);
        shade.Data=rect.IsEmpty?full:new CombinedGeometry(GeometryCombineMode.Exclude,full,new RectangleGeometry(rect));
        frame.Visibility=rect.IsEmpty?Visibility.Collapsed:Visibility.Visible;
        grips.Children.Clear();
        if(!rect.IsEmpty)
        {
            Canvas.SetLeft(frame,rect.Left);Canvas.SetTop(frame,rect.Top);
            frame.Width=rect.Width;frame.Height=rect.Height;
            frame.BorderBrush=locked||dragging?Sky.Ink("Accent"):Brushes.White;
            if(mode==SourceMode.Area)
            {
                for(int x=0;x<=2;x++)for(int y=0;y<=2;y++)
                {
                    if(x==1&&y==1)continue;
                    var dot=new Border{Width=x==1?23:9,Height=y==1?23:9,CornerRadius=new CornerRadius(4.5),Background=Brushes.White,BorderThickness=new Thickness(1.5),BorderBrush=Sky.Ink("Accent")};
                    Canvas.SetLeft(dot,rect.Left+rect.Width*x/2-dot.Width/2);
                    Canvas.SetTop(dot,rect.Top+rect.Height*y/2-dot.Height/2);
                    grips.Children.Add(dot);
                }
            }
        }
        string dimensionsText=$"{box.Width} × {box.Height} px";
        title.Text=mode switch
        {
            SourceMode.Area=>Valid?"录制区域":"拖动框选录制区域",
            SourceMode.Window=>index>=0?choices[index].Title:"选择要录制的窗口",
            _=>"屏幕 "+(index+1)
        };
        hint.Text=mode==SourceMode.Area?(dragging?dimensionsText:Valid?"方向键微调   R 重画":"至少 64 × 64 像素    1–5 选择比例    Esc 取消"):
            Valid?dimensionsText+(locked?"   回车确认":"   单击锁定"):"Tab 切换    Esc 取消";
        dimensions.Visibility=mode==SourceMode.Area&&Valid?Visibility.Visible:Visibility.Collapsed;
        if(Keyboard.FocusedElement is not TextBox){width.Text=box.Width.ToString();height.Text=box.Height.ToString();}
        accept.IsEnabled=Valid;
        controls.Visibility=dragging&&!Valid?Visibility.Collapsed:Visibility.Visible;
        controls.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        var screen=ToLocal(display);
        var w=controls.DesiredSize.Width;var h=controls.DesiredSize.Height;
        double mid=rect.IsEmpty?screen.Left+screen.Width/2:rect.Left+rect.Width/2;
        double top=rect.IsEmpty?screen.Top+screen.Height*.7:rect.Bottom+14;
        if(top+h>screen.Bottom-12)top=rect.Top-h-14;
        if(top<screen.Top+12)top=screen.Bottom-h-30;
        Canvas.SetLeft(controls,Math.Clamp(mid-w/2,screen.Left+8,Math.Max(screen.Left+8,screen.Right-w-8)));
        Canvas.SetTop(controls,top);
    }
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int w,int h,uint flags);
}
