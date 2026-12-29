using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace DogSC.Windows;

internal sealed class HomeWindow:FloatingCard
{
    private readonly MainWindow host;
    private readonly Grid root=new();
    private readonly StackPanel menu=new(){VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Left,Width=308,Margin=new Thickness(460,0,0,0)};
    internal readonly Symbol Portrait=new("dog",320);
    private readonly Button theme, camera, replay;
    private bool finished;
    public HomeWindow(MainWindow host):base(874,520,18)
    {
        this.host=host;
        Title="DogSC";
        ShowInTaskbar=true;
        Topmost=false;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        var scale=Math.Min(1,Math.Min((SystemParameters.WorkArea.Width-14)/874,(SystemParameters.WorkArea.Height-14)/520));
        Width=874*scale+ShadowMargin*2;Height=520*scale+ShadowMargin*2;
        root.Width=874;root.Height=520;
        Face.Child=new Viewbox{Stretch=Stretch.Uniform,Child=root};
        Face.Paint("Sheet");
        Face.MouseLeftButtonDown+=(_,e)=>Sky.Drag(this,e);

        var halo=new RadialGradientBrush(Color.FromArgb(29,9,83,173),Colors.Transparent);
        var picture=new Grid{Width=416,Height=416,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(24,-10,0,0),Background=halo};
        Portrait.Effect=Sky.Shadow(26,10,.17);
        Portrait.RenderTransformOrigin=new Point(.5,.5);
        var tilt=new TransformGroup();
        var skew=new SkewTransform();
        var shift=new TranslateTransform();
        tilt.Children.Add(skew);tilt.Children.Add(shift);
        Portrait.RenderTransform=tilt;
        picture.Children.Add(Portrait);
        void Tilt(double x,double y,bool near)
        {
            if(!Sky.Motion)return;
            void Move(Animatable target,DependencyProperty prop,double end)=>target.BeginAnimation(prop,
                new DoubleAnimation(end,TimeSpan.FromMilliseconds(near?130:315)){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}});
            Move(skew,SkewTransform.AngleXProperty,x*2);Move(skew,SkewTransform.AngleYProperty,-y*2);
            Move(shift,TranslateTransform.XProperty,x*4);Move(shift,TranslateTransform.YProperty,y*4-(near?4:0));
        }
        picture.MouseMove+=(_,e)=>{var p=e.GetPosition(picture);Tilt((p.X-208)/160,(p.Y-208)/160,true);};
        picture.MouseLeave+=(_,_)=>Tilt(0,0,false);
        root.Children.Add(picture);
        root.Children.Add(menu);
        replay=Sky.Button("重播开场",()=>new Introduction(this).Show(),"Tool","replay",16);
        theme=Sky.Icon("sun","切换外观",host.ChangeTheme,17);
        var sample=Sky.Button("示例项目",host.OpenExample,"Tool","film",16);
        var top=Sky.Pair(Sky.Row(replay,sample.Space(3)),Sky.Row(theme,Sky.Icon("sliders","体验设置",()=>host.Settings(this)).Space(4,0,12),
            Sky.Icon("minus","最小化",()=>WindowState=WindowState.Minimized,15),Sky.Icon("close","关闭",host.Quit,16)),30);
        replay.HorizontalAlignment=HorizontalAlignment.Left;
        top.VerticalAlignment=VerticalAlignment.Top;
        root.Children.Add(top.Space(20,16,16));
        var permission=Sky.Row(new Symbol("shield",14,"Muted"),Sky.Label("仅在启用时请求麦克风和摄像头权限。",11.5,"Muted").Space(6));
        camera=Sky.Button("单独录制摄像头",host.OpenCamera,"Tool","camera",15);
        var footer=Sky.Pair(permission,camera);
        footer.VerticalAlignment=VerticalAlignment.Bottom;
        root.Children.Add(footer.Space(26,0,20,15));
        PreviewKeyDown+=(_,e)=>
        {
            if(e.Key==Key.Enter)host.ShowRecorder();
            else if (Keyboard.Modifiers==ModifierKeys.Control && e.Key==Key.O)host.PickFromShell();
            else if (Keyboard.Modifiers==ModifierKeys.Control && e.Key==Key.OemComma)host.Settings(this);
            else return;
            e.Handled=true;
        };
        AllowDrop=true;
        Drop+=(_,e)=>{if(e.Data.GetData(DataFormats.FileDrop) is string[] {Length:>0} files)host.OpenFromShell(files[0]);};
        Closing+=(_,e)=>{if(!finished){e.Cancel=true;Dispatcher.InvokeAsync(host.Quit);}};
        RefreshPage();
    }

    internal void RefreshPage()
    {
        menu.Children.Clear();
        theme.Content=new Symbol(Sky.Dark?"moon":"sun");
        var title=Sky.Label("DogSC",48,"Ink",true);
        title.FontFamily=new FontFamily("Segoe UI Variable Display, Segoe UI");
        title.FontWeight=FontWeights.Bold;
        menu.Children.Add(title);
        string? last=host.LatestProject;
        menu.Children.Add(Sky.Label(last==null?"录下屏幕，或打开已有的项目。":"录下屏幕，或继续上次的剪辑。",14,"Muted").Space(0,9,0,31));
        Button Choice(string title,string icon,string detail,Action run,bool primary=false)
        {
            var b=Sky.Button(title,run,primary?"Primary":"ButtonBaseStyle");
            b.Height=47;
            b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            var name=Sky.Row(new Symbol(icon,18).Space(0,0,9),Sky.Label(title,14,null,true));
            var note=Sky.Label(detail,12,primary?"Inverse":"Muted");note.MaxWidth=155;
            b.Content=Sky.Pair(name,note);
            return b;
        }
        menu.Children.Add(Choice("打开录制条","record","↵",host.ShowRecorder,true));
        if(host.HasDrafts)
        {
            var drafts=Sky.Button("恢复未保存的剪辑",()=>{},"Soft","clock");
            drafts.Click+=(_,_)=>host.RecoveryMenu(drafts);
            menu.Children.Add(drafts.Space(0,9));
        }
        if(last!=null)
        {
            menu.Children.Add(Choice("继续剪辑","editorLayout",System.IO.Path.GetFileNameWithoutExtension(last),host.ResumeOrOpen).Space(0,10));
            var open=Sky.Button("打开其他项目…",host.PickFromShell,"Tool","folder");
            open.HorizontalAlignment=HorizontalAlignment.Left;
            var recent=Sky.Button("最近项目",()=>{},"Tool","clock");
            recent.Click+=(_,_)=>OpenRecents(recent);
            recent.Visibility=host.Prefs.Recents.Any(f=>f!=last&&File.Exists(f))?Visibility.Visible:Visibility.Collapsed;
            menu.Children.Add(Sky.Pair(open,recent).Space(-8,6,-7));
        }
        else menu.Children.Add(Choice("打开项目","folder","Ctrl+O",host.PickFromShell).Space(0,10));
        if(host.EditorVisible)
            menu.Children.Add(Sky.Button("返回工作区",()=>{Hide();host.Activate();},"Tool","arrowRight").Space(0,8));
    }
    private void OpenRecents(Button b)
    {
        var card=new FlyCard(b,282);
        card.Page("最近项目",p=>
        {
            foreach(string file in host.Prefs.Recents.Where(File.Exists).Take(12))
            {
                var choice=Sky.Button(System.IO.Path.GetFileNameWithoutExtension(file),()=>{card.Close();host.OpenFromShell(file);},"Bare");
                choice.HorizontalContentAlignment=HorizontalAlignment.Left;choice.ToolTip=file;
                p.Children.Add(choice);
            }
        });
        card.Present();
    }
    internal void Opening(bool on)
    {
        menu.IsEnabled=camera.IsEnabled=replay.IsEnabled=!on;
        Mouse.OverrideCursor=on?Cursors.Wait:null;
    }
    internal void Finish(){finished=true;Close();}
}

/// A skippable, 3.58 s handoff to the real portrait. Based on SoftLightFilm.arrange.
internal sealed class Introduction : Window
{
    private readonly HomeWindow home;
    private readonly Grid canvas=new(){Background=Brushes.Transparent,ClipToBounds=true};
    private bool done;
    public Introduction(HomeWindow owner)
    {
        home=owner;Owner=owner;
        WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;AllowsTransparency=true;
        ShowInTaskbar=false;Topmost=true;Background=Brushes.Transparent;
        WindowStartupLocation=WindowStartupLocation.Manual;
        var dpi=VisualTreeHelper.GetDpi(owner);
        var screen=System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(owner).Handle).Bounds;
        Left=screen.Left/dpi.DpiScaleX;Top=screen.Top/dpi.DpiScaleY;
        Width=screen.Width/dpi.DpiScaleX;Height=screen.Height/dpi.DpiScaleY;
        Content=canvas;
        MouseDown+=(_,_)=>Close();
        KeyDown+=(_,e)=>{if(e.Key is Key.Escape or Key.Enter or Key.Space)Close();};
        Loaded+=(_,_)=>Begin();
        Closed+=(_,_)=>{done=true;home.Portrait.Opacity=1;};
    }
    private async void Begin()
    {
        home.UpdateLayout();
        var goal=canvas.PointFromScreen(home.Portrait.PointToScreen(new(160,160)));
        double side=home.Portrait.TransformToAncestor(home).TransformBounds(new Rect(0,0,320,320)).Width;
        double h=Math.Clamp(Math.Min(Width,Height)*.34,238,420);
        double cx=Width/2,cy=Height/2-h*.12;
        static Color C(string code)=>(Color)ColorConverter.ConvertFromString("#"+code);
        void Frames(IAnimatable target, DependencyProperty key,params (double t,double v)[] pairs)
        {
            var animation=new DoubleAnimationUsingKeyFrames();
            foreach(var (time,v) in pairs)animation.KeyFrames.Add(new SplineDoubleKeyFrame(v,KeyTime.FromTimeSpan(TimeSpan.FromSeconds(time)),new KeySpline(.27,.06,.21,1)));
            target.BeginAnimation(key,animation);
        }
        void Op(UIElement v,params (double,double)[] seq)=>Frames(v,OpacityProperty,seq);
        ScaleTransform Scale(FrameworkElement v,params (double,double)[] seq)
        {
            var t=new ScaleTransform();
            v.RenderTransformOrigin=new Point(.5,.5);v.RenderTransform=t;
            Frames(t,ScaleTransform.ScaleXProperty,seq);Frames(t,ScaleTransform.ScaleYProperty,seq);
            return t;
        }
        var sky=new LinearGradientBrush{StartPoint=new(.35,0),EndPoint=new(.65,1.22)};
        string[] colors=Sky.Dark?["050E20","0D1930","263B56"]:["FFFFFF","E1F0FF","9BCFFF"];
        for(int i=0;i<3;i++)sky.GradientStops.Add(new(C(colors[i]),i*.5));
        var field=new Grid{Background=sky};
        double halo=Math.Min(Height*1.5,Width);
        var bloom=new Ellipse{Width=halo,Height=halo,Fill=new RadialGradientBrush(C(Sky.Dark?"5E3187F5":"F7FFFFFF"),C("00FFFFFF"))};
        field.Children.Add(bloom);
        Scale(bloom,(0,.12),(1.6,1.03),(3.3,1.33));
        Op(field,(0,0),(.24,1),(2.51,1),(3.4,0));
        canvas.Children.Add(field);
        var group=new Grid{Width=h,Height=h,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top};
        canvas.Children.Add(group);
        var translate=new TranslateTransform();
        var transforms=new TransformGroup();
        transforms.Children.Add(Scale(group,(0,1),(2.41,1),(3.4,side/h)));
        transforms.Children.Add(translate);
        group.RenderTransform=transforms;
        double mx=cx-h/2,my=cy-h/2;
        Frames(translate,TranslateTransform.XProperty,(0,mx-h*.05),(.42,mx-h*.05),(1.66,mx),(2.39,mx),(2.93,goal.X+(cx-goal.X)*.39-h/2),(3.43,goal.X-h/2));
        Frames(translate,TranslateTransform.YProperty,(0,my+h*.157),(.42,my+h*.157),(1.66,my),(2.39,my),(2.93,goal.Y-h*.561),(3.43,goal.Y-h/2));
        for(int i=0;i<2;i++)
        {
            var ring=new Ellipse{Width=h*(.90+i*.12),Height=h*(.90+i*.12),Stroke=Sky.Ink("FocusInk"),StrokeThickness=i==0?1.25:.65};
            group.Children.Add(ring);
            Scale(ring,(.24+i*.1,.05),(1.62+i*.1,1.18));
            Op(ring,(.2,0),(.36,.4),(1.55,0));
        }
        string[] leaves=["","263B56","3187F5","9BCFFF"];
        for(int i=3;i>0;i--)
        {
            var leaf=new System.Windows.Shapes.Path{Data=Geometry.Parse(InkPaths.Outer),Fill=new SolidColorBrush(C(leaves[i]))};
            var plate=new Canvas{Width=1000,Height=1000};
            plate.Children.Add(leaf);
            var scaled=new Viewbox{Child=plate};
            group.Children.Add(scaled);
            double t=.43+(3-i)*.076;
            var g=new TransformGroup();
            g.Children.Add(Scale(scaled,(t,.05),(t+.61,1-i*.018),(1.74,.988)));
            var spin=new RotateTransform();
            Frames(spin,RotateTransform.AngleProperty,(t,-43.5),(t+.46,-2.46*i),(1.7,0));
            var drift=new TranslateTransform();
            Frames(drift,TranslateTransform.XProperty,(t,.05*h),(t+.49,-i*.08*h),(1.74,0));
            Frames(drift,TranslateTransform.YProperty,(t,-.037*h),(t+.49,i*.036*h),(1.74,0));
            g.Children.Add(spin);g.Children.Add(drift);scaled.RenderTransform=g;
            Op(scaled,(t,0),(t+.11,.96),(1.48,.96),(1.75,0));
        }
        var dog=new Symbol("dog",h){Effect=Sky.Shadow(30,12,.17)};
        group.Children.Add(dog);
        Op(dog,(.64,0),(.91,1));
        var land=new TransformGroup();
        land.Children.Add(Scale(dog,(.64,.11),(1.38,1.023),(1.83,1)));
        var turn=new RotateTransform();
        Frames(turn,RotateTransform.AngleProperty,(.64,-18.3),(1.31,1.09),(1.82,0));
        land.Children.Add(turn);dog.RenderTransform=land;
        var dot=new Ellipse{Width=h*.053,Height=h*.053,Fill=new SolidColorBrush(C("0D1930")),Margin=new Thickness(h*.10,0,0,h*.074)};
        group.Children.Add(dot);
        Scale(dot,(.1,0),(.34,1.19),(.56,.85),(1.21,1));Op(dot,(.08,0),(.2,1));
        var word=Sky.Label("DogSC",h*.14,"Ink",true);
        word.HorizontalAlignment=HorizontalAlignment.Center;word.FontWeight=FontWeights.Bold;
        var y=new TranslateTransform();word.RenderTransform=y;
        double baseline=h*.425;
        Frames(y,TranslateTransform.YProperty,(1.16,baseline+24),(1.85,baseline),(2.38,baseline),(2.72,baseline-11));
        Op(word,(1.16,0),(1.77,1),(2.36,1),(2.69,0));
        canvas.Children.Add(word);
        home.Portrait.Opacity=0;
        await Task.Delay(3580);
        if(!done)Close();
    }
}
