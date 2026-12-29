using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DogSC.Windows;

public sealed partial class TimelineView
{
    private enum MarkGrip { Body,Left,Right,Expand }
    private MarkGrip grip;
    private Marker[] markItems=[];
    private int draggedMark=-1,hotMark=-1,editingMark=-1;
    private SpanTime? pendingMark;
    private TextBox? markName;
    private bool optionDown;
    internal event Action<int,SpanTime>? MarkChanged;
    internal event Action<Guid,string>? MarkRenamed;
    internal event Action<int,double>? MarkMenu;
    internal SpanTime ExpandedMark(double time)
    {
        double start=Math.Min(time,Math.Max(0,length-2));
        return new(start,Math.Min(length,start+2));
    }
    private (int Index,MarkGrip Grip) HitMark(double x)
    {
        int edge=-1,body=-1;
        MarkGrip side=MarkGrip.Body;
        double distance=double.MaxValue;
        for(int i=0;i<markItems.Length;i++)
        {
            var m=markItems[i];
            double a=X(m.Time),b=X(m.End);
            if(b<x-9||a>x+9)continue;
            if(m.Duration==0)
            {
                if(Math.Abs(x-a)<distance){distance=Math.Abs(x-a);edge=i;side=MarkGrip.Body;}
                continue;
            }
            double limit=Math.Min(6,(b-a)/3);
            if(x>=a&&x<=b)body=i;
            if(x<=a+limit&&Math.Abs(x-a)<distance){distance=Math.Abs(x-a);edge=i;side=MarkGrip.Left;}
            if(x>=b-limit&&Math.Abs(x-b)<distance){distance=Math.Abs(x-b);edge=i;side=MarkGrip.Right;}
        }
        return edge>=0?(edge,side):(body,MarkGrip.Body);
    }
    internal int MarkHitAt(double time)=>HitMark(X(time)).Index;
    private bool TryMarker(Point point,int clicks)
    {
        var (index,handle)=HitMark(point.X);
        if(index<0)return false;
        var m=markItems[index];
        Picked?.Invoke(new(SelectKind.Mark,index),m.Time);
        if(clicks==2&&m.Duration>0){BeginMarkName(index);return true;}
        grip=m.Duration==0&&pressMods.HasFlag(ModifierKeys.Alt)?MarkGrip.Expand:handle;
        draggedMark=index;
        drag=Drag.Marker;
        CaptureMouse();
        return true;
    }

    // Check both moving ends against the *original* times. A snapped sub-frame cut or
    // a marker on a retimed recording must survive mouse-up without rounding again.
    internal double SnapMark(int index,double value,double width,bool magnet)
    {
        if(film==null)return value;
        double limit=Math.Max(0,length-width);
        value=Math.Clamp(value,0,limit);
        double best=value,distance=7/Pps;
        bool snapped=false;
        void Check(double t)
        {
            double d=Math.Abs(t-value);
            if(d>=distance||t<0||t>limit)return;
            snapped=true;distance=d;best=t;
        }
        void Target(double point)
        {
            Check(point);
            if(width>0)Check(point-width);
        }
        if(magnet)
        {
            Target(0);Target(length);Target(position);
            foreach(var row in rows)foreach(var p in row.Parts){Target(p.Start);Target(p.End);}
            foreach(var m in markItems)
            {
                if(m.Id==markItems[index].Id)continue;
                Target(m.Time);Target(m.End);
            }
            if(snapped)return best;
        }
        double fps=film.Scenes[film.Locate(value).Index].Source.Video.Fps;
        return Math.Clamp(Math.Round(value*fps)/fps,0,limit);
    }
    private void DraftMark(double x)
    {
        var m=markItems[draggedMark];
        double delta=(x-press.X)/Pps;
        bool magnetic=Magnet&&!Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        double edge=grip==MarkGrip.Right?m.End:m.Time;
        double t=SnapMark(draggedMark,edge+delta,grip==MarkGrip.Body?m.Duration:0,magnetic);
        double fixedEdge=grip==MarkGrip.Left?m.End:m.Time;
        pendingMark=grip==MarkGrip.Body?new(t,t+m.Duration):new(Math.Min(t,fixedEdge),Math.Max(t,fixedEdge));
    }
    private void CompleteMark()
    {
        int i=draggedMark;
        var range=pendingMark;
        if(!changed&&grip==MarkGrip.Expand)range=ExpandedMark(markItems[i].Time);
        EndDrag();ReleaseMouseCapture();
        if(range.HasValue)MarkChanged?.Invoke(i,range.Value);
    }
    private static readonly DependencyProperty SplitWidth=DependencyProperty.Register(
        "MarkSpread",typeof(double),typeof(TimelineView),new FrameworkPropertyMetadata(0d,FrameworkPropertyMetadataOptions.AffectsRender));
    internal void MarkModifier(bool active)
    {
        if(optionDown==active)return;
        optionDown=active;
        Spread(active&&hotMark>=0);
    }
    private void Spread(bool active)
    {
        double old=(double)GetValue(SplitWidth);
        double to=active?4:0;
        BeginAnimation(SplitWidth,null);
        SetValue(SplitWidth,to);
        if(Sky.Motion&&Math.Abs(old-to)>.01)
            BeginAnimation(SplitWidth,new DoubleAnimation(old,to,TimeSpan.FromMilliseconds(160))
                {FillBehavior=FillBehavior.Stop,EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}});
    }
    private void ClearMarkHover()
    {
        if(hotMark<0)return;
        hotMark=-1;ToolTip=null;Spread(false);InvalidateVisual();
    }
    private bool TrackMarkerHover(Point p)
    {
        if(p.Y>=MarkHeight||p.X<Left){ClearMarkHover();return false;}
        var (i,handle)=HitMark(p.X);
        if(i<0){ClearMarkHover();return false;}
        MarkModifier(Keyboard.Modifiers.HasFlag(ModifierKeys.Alt));
        if(i!=hotMark)
        {
            hotMark=i;ToolTip=MainWindow.MarkClock(markItems[i]);Spread(optionDown);
            hover=null;Hover?.Invoke(-1);SkimRequested?.Invoke(-1);
        }
        Cursor=handle==MarkGrip.Body?Cursors.Hand:Cursors.SizeWE;
        InvalidateVisual();return true;
    }

    private Rect Band(int index,Marker m)
    {
        double a=X(m.Time),b=X(m.End);
        if(index==editingMark)
        {
            double limit=Math.Max(1,ActualWidth-Left-22);
            double width=Math.Min(limit,Math.Max(Math.Clamp(40+13*(markName?.Text.Length??0),112,338),b-a));
            double center=(Math.Max(Left,a)+Math.Min(b,ActualWidth))*.5;
            a=Math.Clamp(center-width/2,Left+9,Math.Max(Left+9,ActualWidth-width-9));
            b=a+width;
        }
        else if(index==hotMark&&m.Duration==0&&drag==Drag.None)
        {
            double spread=(double)GetValue(SplitWidth);a-=spread;b+=spread;
        }
        return new(a,2,Math.Max(0,b-a),MarkHeight-4);
    }
    private static StreamGeometry Caps(Rect band)
    {
        var geo=new StreamGeometry();
        using var p=geo.Open();
        if(band.Width<.1)
        {
            double x=band.Left;
            p.BeginFigure(new(x,15),true,true);
            p.LineTo(new(x-4,12),true,true);
            p.LineTo(new(x-4,6),true,true);
            p.QuadraticBezierTo(new(x-4,3),new(x-1,3),true,true);
            p.LineTo(new(x+1,3),true,true);
            p.QuadraticBezierTo(new(x+4,3),new(x+4,6),true,true);
            p.LineTo(new(x+4,12),true,true);
        }
        else for(int side=-1;side<=1;side+=2)
        {
            double x=side<0?band.Left:band.Right,outer=x+side*4;
            p.BeginFigure(new(x,2),true,true);
            p.LineTo(new(x+side,2),true,true);
            p.QuadraticBezierTo(new(outer,2),new(outer,5),true,true);
            p.LineTo(new(outer,13),true,true);p.LineTo(new(x,16),true,true);
        }
        return geo;
    }
    private void DrawMarkers(DrawingContext g)
    {
        void Paint(int i)
        {
            var mark=markItems[i];
            if(i==draggedMark&&pendingMark is {} draft)mark=mark with{Time=draft.Start,Duration=draft.Length};
            var band=Band(i,mark);
            if(band.Right<Left-5||band.Left>ActualWidth+5)return;
            bool selected=selection==new Pick(SelectKind.Mark,i)||i==editingMark;
            var ink=B(selected||i==hotMark?"Accent":"Mark");
            if(band.Width>0)g.DrawRectangle(selected?Wash:B("InsetFill"),null,band);
            var caps=Caps(band);
            g.DrawGeometry(selected?ink:null,selected?null:new Pen(ink,1.2),caps);
            if(i==editingMark||mark.Duration<=0||band.Width<15)return;
            double a=Math.Max(Left,band.Left)+4,b=Math.Min(ActualWidth-9,band.Right)-4;
            var text=new FormattedText(mark.Label,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,
                Normal,11,ink,VisualTreeHelper.GetDpi(this).PixelsPerDip);
            if(text.Width<=b-a)g.DrawText(text,new((a+b-text.Width)/2,(MarkHeight-text.Height)/2));
        }
        for(int i=0;i<markItems.Length;i++)if(i!=editingMark&&i!=draggedMark)Paint(i);
        if(draggedMark>=0&&draggedMark<markItems.Length)Paint(draggedMark);
        if(editingMark>=0)Paint(editingMark);
    }

    // An actual child lets the IME, selection and caret work on the ruler, with no popup
    // or separate dialog. Enlarging the temporary band never changes the movie.
    protected override int VisualChildrenCount=>markName==null?0:1;
    protected override Visual GetVisualChild(int index)=>index==0&&markName!=null?markName:throw new ArgumentOutOfRangeException(nameof(index));
    protected override Size MeasureOverride(Size availableSize)
    {
        markName?.Measure(new Size(Math.Max(1,availableSize.Width),18));
        return default;
    }
    protected override Size ArrangeOverride(Size finalSize)
    {
        if(markName!=null&&editingMark>=0)
        {
            var band=Band(editingMark,markItems[editingMark]);
            markName.Arrange(new Rect(band.Left+2,0,Math.Max(1,band.Width-4),18));
        }
        return finalSize;
    }
    internal TextBox? MarkField=>markName;
    internal void BeginMarkName(int index)
    {
        if(index<0||index>=markItems.Length||markItems[index].Duration<=0)return;
        EndMarkName(false);
        editingMark=index;
        var field=markName=new TextBox{Style=(Style)Application.Current.FindResource("MarkName"),FontFamily=Sky.Family,
            MaxLength=128,Text=markItems[index].Label,FocusVisualStyle=null};
        field.PreviewKeyDown+=(_,e)=>
        {
            if(e.Key is not (Key.Escape or Key.Enter))return;
            e.Handled=true;EndMarkName(e.Key==Key.Enter);Focus();
        };
        field.TextChanged+=(_,_)=>{InvalidateArrange();InvalidateVisual();};
        field.LostKeyboardFocus+=(_,_)=>{if(field==markName)EndMarkName(true);};
        AddVisualChild(field);InvalidateMeasure();InvalidateVisual();
        Dispatcher.InvokeAsync(()=>{if(markName==field){field.Focus();field.SelectAll();}});
    }
    internal void EndMarkName(bool save)
    {
        if(markName==null)return;
        var mark=markItems[editingMark];
        var field=markName;string text=field.Text.Trim();
        markName=null;editingMark=-1;
        RemoveVisualChild(field);InvalidateMeasure();InvalidateVisual();
        if(save&&text.Length>0&&mark.Label!=text)MarkRenamed?.Invoke(mark.Id,text);
    }
}
