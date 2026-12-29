using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace DogSC.Windows;

/// <summary>SkyInk and common dimensions in logical screen pixels. Never recolor the movie.</summary>
internal static class Sky
{
    private static readonly (string Name,int Day,int Night)[] Palette =
    [
        ("Page",0xF2F2F2,0x0A0A0A), ("Sheet",0xFCFCFC,0x141414), ("Tools",0xFFFFFF,0x141414),
        ("Raised",0xFFFFFF,0x222222), ("InsetFill",0xEBEBEB,0x090909),
        ("Ink",0x181C24,0xF4F6F9), ("Body",0x3C424B,0xCFD4DB), ("Muted",0x5B626D,0xAAB2BD),
        ("Mark",0x68717D,0x939DAA), ("Accent",0x155FC5,0x88C3FF), ("Inverse",0xFFFFFF,0x09182F),
        ("Signal",0xB6352C,0xFF9388), ("FocusInk",0x0953AD,0x86C4FF),
        ("Rule",0xE5E5E6,0x303236), ("Wash",0xE8EFF9,0x243448), ("Well",0xF3F3F4,0x242628),
        ("Hot",0xECECED,0x323337), ("Rail",0xD9DADC,0x46484D)
    ];
    internal static readonly FontFamily Family=new(new Uri("pack://application:,,,/DogSC.Windows;component/"),
        "./Fonts/#Alibaba PuHuiTi 3.0, Microsoft YaHei UI, Segoe UI");
    internal static bool Dark {get;private set;}
    internal static bool Reduce {get;set;}
    internal static bool Motion => !Reduce && SystemParameters.ClientAreaAnimation;
    public static Brush Ink(string key) => (Brush)Application.Current.FindResource(key);
    public static void SetTheme(bool night)
    {
        Dark=night;
        foreach (var (key,day,dark) in Palette)
        {
            int c=night?dark:day;
            var color=new SolidColorBrush(Color.FromRgb((byte)(c>>16),(byte)(c>>8),(byte)c));
            color.Freeze();
            Application.Current.Resources[key]=color;
        }
    }
    public static T Tone<T>(this T element,string key) where T:FrameworkElement
    {
        element.SetResourceReference(element is TextBlock ? TextBlock.ForegroundProperty :
            element is Symbol ? Symbol.ForegroundProperty : Control.ForegroundProperty,key);
        return element;
    }
    public static T Paint<T>(this T element,string key) where T:FrameworkElement
    {
        element.SetResourceReference(element is Border ? Border.BackgroundProperty :
            element is Panel ? Panel.BackgroundProperty : Control.BackgroundProperty,key);
        return element;
    }
    public static TextBlock Label(string text,double size=13,string? color=null,bool bold=false)
    {
        var result=new TextBlock{Text=text,FontSize=size,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
        if(color!=null)result.Tone(color);
        result.FontWeight=bold?FontWeights.Medium:FontWeights.Normal;
        return result;
    }
    public static TextBlock Hint(string text,double size=11)
    {
        var t=Label(text,size,"Muted");
        t.TextWrapping=TextWrapping.Wrap;t.LineHeight=size+5;
        return t;
    }
    public static StackPanel Row(params UIElement[] elements)
    {
        var row=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        foreach (var e in elements)row.Children.Add(e);
        return row;
    }
    public static StackPanel Column(params UIElement[] elements)
    {
        var stack=new StackPanel();
        foreach(var e in elements)stack.Children.Add(e);
        return stack;
    }
    public static DockPanel Pair(UIElement start,UIElement end,double height=36)
    {
        var pair=new DockPanel{MinHeight=height};
        DockPanel.SetDock(end,Dock.Right);
        pair.Children.Add(end);pair.Children.Add(start);
        return pair;
    }
    public static T Space<T>(this T item,double left=0,double top=0,double right=0,double bottom=0) where T:FrameworkElement
    {
        item.Margin=new Thickness(left,top,right,bottom);return item;
    }
    public static Border Rule(double pad=9)=>new Border{ Height=1 }.Paint("Rule").Space(0,pad,0,pad);

    public static Button Button(string title,Action handler,string style="Tool",string? icon=null,double size=15)
    {
        var button=new Button{Style=(Style)Application.Current.FindResource(style),
            Content=icon==null ? title:Row(new Symbol(icon,size).Space(0,0,6),Label(title,13,null,true))};
        AutomationProperties.SetName(button,title);
        button.Click+=(_,_)=>handler();
        return button;
    }
    public static Button Icon(string name,string tip,Action handler,double icon=17,double width=30)
    {
        var button=Button(tip,handler,"Bare");
        button.Width=button.Height=width;
        button.Content=new Symbol(name,icon);
        button.ToolTip=tip;
        return button;
    }
    public static CheckBox Toggle(bool selected,Action<bool> changed,string title="")
    {
        var box=new CheckBox{Style=(Style)Application.Current.FindResource("Switch"),IsChecked=selected};
        if(title!="")AutomationProperties.SetName(box,title);
        box.Click+=(_,_)=>changed(box.IsChecked==true);
        return box;
    }
    public static FrameworkElement Option(string title,bool selected,Action<bool> changed,string? hint=null)
    {
        FrameworkElement text=Label(title,13,"Body",true);
        if(hint!=null)text=Column(text,Hint(hint).Space(0,2)).Space(0,6,10,6);
        return Pair(text,Toggle(selected,changed,title),hint==null?36:49);
    }
    public static Border Segments(string[] values,int index,Action<int> changed,double height=32)
    {
        var grid=new UniformGrid{Rows=1};
        var group=Guid.NewGuid().ToString("N");
        for(int i=0;i<values.Length;i++)
        {
            int n=i;
            var option=new RadioButton{Content=values[i],Style=(Style)Application.Current.FindResource("Segment"),
                Height=height-4,GroupName=group,IsChecked=i==index,Padding=new Thickness(5,0,5,0)};
            option.Checked+=(_,_)=>changed(n);
            grid.Children.Add(option);
        }
        return new Border{CornerRadius=new CornerRadius(9),Padding=new Thickness(2),Height=height,Child=grid}.Paint("InsetFill");
    }
    public static Button LinkRow(string title,string value,string icon,Action handler,double height=36)
    {
        var name=Row(new Symbol(icon,16,"Muted").Space(0,0,9),Label(title,13,"Ink",true));
        var text=Label(value,12,"Muted");
        text.MaxWidth=156;
        var tail=Row(text,new Symbol("chevron",12,"Muted").Space(7));
        var button=Button(title,handler,"Bare");
        button.Height=height;
        button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        button.Content=Pair(name,tail,height-2);
        return button;
    }

    public static DropShadowEffect Shadow(double radius=20,double depth=5,double opacity=.16) =>
        new(){BlurRadius=radius,Direction=270,ShadowDepth=depth,Opacity=opacity,Color=Colors.Black};
    public static void Reveal(FrameworkElement target,double from=4,int duration=180)
    {
        if(!Motion)return;
        var translate=new TranslateTransform();
        target.RenderTransform=translate;
        var time=TimeSpan.FromMilliseconds(duration);
        translate.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(from,0,time)
            {EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop});
        target.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(.12,1,time){FillBehavior=FillBehavior.Stop});
    }
    public static void Drag(Window window,MouseButtonEventArgs e)
    {
        if(e.LeftButton!=MouseButtonState.Pressed)return;
        try{window.DragMove();}catch(InvalidOperationException){ }
    }
}
