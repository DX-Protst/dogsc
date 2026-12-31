using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Shapes;
using static DogSC.Windows.StudioKit;

namespace DogSC.Windows;

public partial class MainWindow
{
    private void StickerControls(Element item)
    {
        var tr=item.Transition;
        Animation[] kinds=[Animation.None,Animation.Fade,Animation.Pop,Animation.SlideLeft];
        bool slide=tr.In is >=Animation.SlideLeft and <=Animation.SlideDown;
        void Row(string name,string[] names,int selected,Action<int> use)
        {
            var selector=Sky.Segments(names,selected,use,29);
            selector.Width=202;
            Append(Sky.Pair(Sky.Label(name,12,"Muted",true),selector,38));
        }
        Row("入场",["无","淡入","弹出","滑入"],slide?3:Array.IndexOf(kinds,tr.In),i=>SetArtworkMotion(kinds[i]));
        if(slide)
            Row("方向",["从左","从上","从右","从下"],(int)tr.In-(int)Animation.SlideLeft,
                i=>SetArtworkMotion((Animation)((int)Animation.SlideLeft+i)));
        Row("退场",["同入场","无","淡出","收缩"],tr.AutoExit?0:1+Array.IndexOf(kinds,tr.Out),i=>
            AdjustElement(e=>e with{Transition=tr with{AutoExit=i==0,Out=i==0?AutomaticExit(tr.In):kinds[i-1]}}));
        Timing[] curves=[Timing.Slow,Timing.Ease,Timing.Quick];
        Row("曲线",["顺滑","利落","柔和"],Array.IndexOf(curves,tr.Curve),
            i=>AdjustElement(e=>e with{Transition=tr with{Curve=curves[i]}}));
        var times=Sky.Row(NumberBox("入场时长","入",tr.Enter,2,.05,"s",x=>
                AdjustElement(e=>e with{Transition=e.Transition with{Enter=x}},"layerIn"),90),
            NumberBox("出场时长","出",tr.Exit,2,.05,"s",x=>
                AdjustElement(e=>e with{Transition=e.Transition with{Exit=x}},"layerOut"),90).Space(8));
        Append(Sky.Pair(Sky.Label("时长",12,"Muted",true),times,38));
    }

    private static FrameworkElement NumberBox(string name,string lead,double value,double max,double step,
        string unit,Action<double> change,double width=68)
    {
        string Format(double number)=>Math.Round(number,3).ToString("0.###",CultureInfo.CurrentCulture)+unit;
        var field=new TextBox{Width=width-16,Height=27,MinHeight=27,VerticalContentAlignment=VerticalAlignment.Center,
            HorizontalContentAlignment=HorizontalAlignment.Center,FontSize=12,Text=Format(value),
            Padding=new Thickness(1),ToolTip="单击输入或水平拖动，方向键微调。"};
        AutomationProperties.SetName(field,name);
        void Put(double next)
        {
            next=Math.Clamp(Math.Round(next/step)*step,0,max);
            field.Text=Format(next);
            if(Math.Abs(next-value)<.00001)return;
            value=next;change(value);
        }
        void Commit()
        {
            if(double.TryParse(field.Text.Replace(unit,""),out var x)&&double.IsFinite(x))Put(x);
            else field.Text=Format(value);
        }
        Point? down=null;double baseline=value;
        field.PreviewMouseLeftButtonDown+=(_,e)=>
        {
            if(field.IsKeyboardFocused)return;
            down=e.GetPosition(field);baseline=value;field.CaptureMouse();e.Handled=true;
        };
        field.PreviewMouseMove+=(_,e)=>
        {
            if(!field.IsMouseCaptured||down is not {} start)return;
            double dx=e.GetPosition(field).X-start.X;
            if(Math.Abs(dx)>2)Put(baseline+Math.Round(dx/2)*step);
        };
        field.PreviewMouseLeftButtonUp+=(_,e)=>
        {
            if(down==null)return;
            down=null;field.ReleaseMouseCapture();e.Handled=true;
            if(Math.Abs(value-baseline)<.00001){field.Focus();field.SelectAll();}
        };
        field.PreviewKeyDown+=(_,e)=>
        {
            if(e.Key==Key.Escape){field.Text=Format(value);Keyboard.ClearFocus();e.Handled=true;}
            else if(e.Key==Key.Enter){Commit();Keyboard.ClearFocus();e.Handled=true;}
            else if(e.Key is Key.Up or Key.Down){Put(value+(e.Key==Key.Up?step:-step));e.Handled=true;}
        };
        field.LostKeyboardFocus+=(_,_)=>Commit();
        return Sky.Row(Sky.Label(lead,11,"Muted",true).Space(0,0,4),field);
    }

    private FrameworkElement PositionPad(string title,double x,double y,Action<double,double,string?> set,double margin=.15)
    {
        var grid=new UniformGrid{Columns=3,Rows=3,Width=51,Height=51};
        var cells=new Ellipse[9];
        string[] descriptions=["左上","上","右上","左","居中","右","左下","下","右下"];
        double Axis(int i)=>i==0?margin:i==2?1-margin:.5;
        void Mark()
        {
            for(int i=0;i<9;i++)
            {
                bool on=Math.Abs(x-Axis(i%3))<.04&&Math.Abs(y-Axis(i/3))<.04;
                cells[i].Width=cells[i].Height=on?6:4;
                cells[i].Fill=Sky.Ink(on?"Accent":"Mark");
            }
        }
        for(int i=0;i<9;i++)
        {
            int a=i;
            var button=Sky.Button(descriptions[i],()=>set(Axis(a%3),Axis(a/3),null),"Bare");
            button.Width=button.Height=16;button.ToolTip=descriptions[i];
            button.Content=cells[i]=new Ellipse();
            grid.Children.Add(button);
        }
        Mark();
        var pad=new Border{Width=56,Height=56,Child=grid,CornerRadius=new(9)}.Paint("Well");
        var fields=Sky.Row(NumberBox("水平位置","X",x*100,100,1,"%",n=>{x=n/100;Mark();set(x,y,"posX");},64),
            NumberBox("垂直位置","Y",y*100,100,1,"%",n=>{y=n/100;Mark();set(x,y,"posY");},64).Space(6));
        return Sky.Pair(Sky.Label(title,12,"Muted",true),Sky.Row(pad.Space(0,0,10),fields),62);
    }
}
