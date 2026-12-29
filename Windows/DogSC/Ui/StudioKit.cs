using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace DogSC.Windows;

public sealed class SeekStrip:FrameworkElement
{
    private double ratio;
    internal event Action<double>? Changed;
    public SeekStrip()=>Cursor=Cursors.Hand;
    internal void Set(double value){ratio=Math.Clamp(value,0,1);InvalidateVisual();}
    protected override void OnRender(DrawingContext g)
    {
        double y=ActualHeight/2;
        g.DrawRectangle(Brushes.Transparent,null,new(RenderSize));
        g.DrawRoundedRectangle(Sky.Ink("Rail"),null,new(1,y-1.5,Math.Max(0,ActualWidth-2),3),1.5,1.5);
        double width=Math.Max(0,ActualWidth-2)*ratio;
        g.DrawRoundedRectangle(Sky.Ink("Accent"),null,new(1,y-1.5,width,3),1.5,1.5);
        if(IsMouseOver||IsMouseCaptured)g.DrawEllipse(Sky.Ink("Accent"),null,new(1+width,y),5,5);
    }
    protected override void OnMouseEnter(MouseEventArgs e)=>InvalidateVisual();
    protected override void OnMouseLeave(MouseEventArgs e)=>InvalidateVisual();
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e){CaptureMouse();Send(e);e.Handled=true;}
    protected override void OnMouseMove(MouseEventArgs e){if(IsMouseCaptured)Send(e);}
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e){if(IsMouseCaptured){Send(e);ReleaseMouseCapture();}}
    private void Send(MouseEventArgs e)=>Changed?.Invoke(Math.Clamp(e.GetPosition(this).X/Math.Max(1,ActualWidth),0,1));
}

internal readonly record struct OptionRow(string Title,Action Handler,string Icon="",string Hint="",bool Selected=false,bool Enabled=true);

internal static class StudioKit
{
    public static Border Divider(double gap=8)=>new Border{Width=1,Height=16}.Paint("Rule").Space(gap,0,gap);
    public static Slider Slider(double min,double max,double current,Action<double> changed,double step=0)
    {
        var control=new Slider {Minimum=min,Maximum=max,Value=Math.Clamp(current,min,max),
            Style=(Style)Application.Current.FindResource("StudioSlider")};
        if(step>0){control.TickFrequency=step;control.IsSnapToTickEnabled=true;}
        control.ValueChanged+=(_,_)=>changed(control.Value);
        return control;
    }
    public static Button IconText(string icon,string label,Action action,string? tip=null)
    {
        var button=Sky.Button(label,action,"Bare");
        button.Content=Sky.Row(new Symbol(icon,16,"Muted"),Sky.Label(label,12,"Body",true).Space(6));
        button.Padding=new Thickness(6,0,6,0);
        if(tip!=null)button.ToolTip=tip;
        return button;
    }
    public static Button Wide(string icon,string label,Action action)
    {
        var b=Sky.Button(label,action,"Bare");
        b.Height=34;b.HorizontalContentAlignment=HorizontalAlignment.Left;
        b.Padding=new Thickness(10,0,10,0);
        b.Content=Sky.Row(new Symbol(icon,17,"Body"),Sky.Label(label,13,"Ink",true).Space(9));
        return b;
    }
    public static TextBox Input(string value,Action<string> change,bool multiline=false,int limit=256)
    {
        var box=new TextBox{Text=value,TextWrapping=multiline?TextWrapping.Wrap:TextWrapping.NoWrap,
            AcceptsReturn=multiline,MaxLength=limit,VerticalScrollBarVisibility=multiline?ScrollBarVisibility.Auto:ScrollBarVisibility.Hidden,
            MinHeight=32,Height=multiline?72:32,VerticalContentAlignment=multiline?VerticalAlignment.Top:VerticalAlignment.Center};
        string original=value;
        void Apply()
        {
            if(original==box.Text)return;
            original=box.Text;change(original);
        }
        box.PreviewKeyDown+=(_,e)=>
        {
            if(e.Key==Key.Escape){box.Text=original;Keyboard.ClearFocus();e.Handled=true;}
            else if(e.Key==Key.Enter&&(!multiline||Keyboard.Modifiers==ModifierKeys.Control))
            {e.Handled=true;Apply();Keyboard.ClearFocus();}
        };
        box.LostKeyboardFocus+=(_,_)=>Apply();
        return box;
    }

    public static DockPanel Selector(string title,string[] entries,int current,Action<int> set,int width=164)
    {
        var box=new ComboBox{ItemsSource=entries,SelectedIndex=current,Width=width,Height=29};
        AutomationProperties.SetName(box,title);
        box.SelectionChanged+=(_,_)=>{if(box.IsLoaded&&box.SelectedIndex>=0)set(box.SelectedIndex);};
        return Sky.Pair(Sky.Label(title,13,"Muted",true),box,37);
    }

    /// Precise entry, click/drag, arrow keys and double click to restore the authored default.
    public static DockPanel Adjust(string title,double value,double min,double max,double reset,Action<double> changed,
        string suffix="",int decimals=0,double step=0,int label=68)
    {
        if(step==0)step=Math.Pow(10,-decimals);
        string Format(double n)=>Math.Round(n,decimals).ToString("0"+(decimals>0?"."+new string('#',decimals):""),CultureInfo.CurrentCulture)+suffix;
        var number=new TextBox{Text=Format(value),Width=56,Height=26,MinHeight=26,FontSize=12,TextAlignment=TextAlignment.Center,
            Padding=new Thickness(1),FontWeight=FontWeights.SemiBold,VerticalContentAlignment=VerticalAlignment.Center,
            ToolTip="输入精确数值，或左右拖动。双击滑杆恢复默认值。"};
        AutomationProperties.SetName(number,title);
        var name=Sky.Label(title,13,"Muted",true);name.Width=label;
        var line=new DockPanel{Height=38};
        void Update(double n)
        {
            n=Math.Round(n,decimals);
            number.Text=Format(n);
            changed(n);
        }
        var slider=Slider(min,max,value,Update,step).Space(0,0,9);
        AutomationProperties.SetName(slider,title);
        slider.ToolTip="双击恢复 "+Format(reset);
        slider.PreviewMouseDoubleClick+=(_,e)=>{slider.Value=Math.Clamp(reset,min,max);e.Handled=true;};
        void Commit()
        {
            if(double.TryParse(number.Text.Trim().Replace(suffix.Length==0?"\u0000":suffix,""),out var val)&&double.IsFinite(val))
                slider.Value=Math.Round(Math.Clamp(val,min,max),decimals);
            number.Text=Format(slider.Value);
        }
        Point? origin=null;
        double start=0;
        number.PreviewMouseLeftButtonDown+=(_,e)=>
        {
            if(number.IsKeyboardFocused)return;
            origin=e.GetPosition(number);start=slider.Value;
            number.CaptureMouse();e.Handled=true;
        };
        number.PreviewMouseMove+=(_,e)=>
        {
            if(origin is not {} down||!number.IsMouseCaptured||e.LeftButton!=MouseButtonState.Pressed)return;
            double dx=e.GetPosition(number).X-down.X;
            if(Math.Abs(dx)>2)slider.Value=Math.Clamp(start+Math.Round(dx/2)*step,min,max);
        };
        number.PreviewMouseLeftButtonUp+=(_,e)=>
        {
            if(origin is not {} down)return;
            origin=null;
            number.ReleaseMouseCapture();e.Handled=true;
            if(Math.Abs(down.X-e.GetPosition(number).X)<3){number.Focus();number.SelectAll();}
        };
        number.PreviewKeyDown+=(_,e)=>
        {
            if(e.Key==Key.Enter){Commit();Keyboard.ClearFocus();e.Handled=true;}
            if(e.Key==Key.Escape){number.Text=Format(slider.Value);Keyboard.ClearFocus();e.Handled=true;}
            if(e.Key is Key.Up or Key.Down){slider.Value=Math.Clamp(slider.Value+(e.Key==Key.Up?step:-step),min,max);e.Handled=true;}
        };
        number.LostKeyboardFocus+=(_,_)=>Commit();
        DockPanel.SetDock(number,Dock.Right);
        line.Children.Add(name);line.Children.Add(number);line.Children.Add(slider);
        return line;
    }

    public static Button Swatch(string title,string value,Action<string> set)
    {
        var button=Sky.Button(title,()=>{},"Bare");
        var chip=new Border{Width=20,Height=20,CornerRadius=new(6),BorderThickness=new Thickness(1),BorderBrush=Sky.Ink("Rail"),
            Background=(Brush)new BrushConverter().ConvertFromString("#"+value)!};
        var label=Sky.Label("#"+value,12,"Body",true);
        var field=new Border{CornerRadius=new(8),Width=168,Padding=new Thickness(7,4,7,4),Child=Sky.Row(chip,label.Space(8))}.Paint("Well");
        button.HorizontalContentAlignment=HorizontalAlignment.Stretch;button.Height=38;
        button.Content=Sky.Pair(Sky.Label(title,13,"Muted",true),field);
        button.Click+=(_,_)=>
        {
            using var chooser=new System.Windows.Forms.ColorDialog{FullOpen=true,Color=System.Drawing.ColorTranslator.FromHtml("#"+value)};
            if(chooser.ShowDialog()!=System.Windows.Forms.DialogResult.OK)return;
            var color=chooser.Color;
            value=$"{color.R:X2}{color.G:X2}{color.B:X2}";
            label.Text="#"+value;chip.Background=new SolidColorBrush(Color.FromRgb(color.R,color.G,color.B));
            set(value);
        };
        return button;
    }
    public static UniformGrid Tiles(int columns,IEnumerable<UIElement> children)
    {
        var grid=new UniformGrid{Columns=columns};
        foreach(var e in children)grid.Children.Add(e);
        return grid;
    }
}
