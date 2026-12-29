using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace DogSC.Windows;

/// <summary>Proportional filmstrip with a shared ruler for media, pointer events, audio and subtitles.</summary>
public sealed class TimelineView : FrameworkElement
{
    private const double Left = 61;
    private static readonly Typeface Face = new("Microsoft YaHei UI");
    private static readonly Typeface Mono = new("Consolas");
    private static readonly Brush Blue = ColorBrush(0x285ACE), Dim = ColorBrush(0x697C98), Ink = ColorBrush(0x183765);
    private static readonly Brush WhiteBlue = ColorBrush(0xE9F1FF), Line = ColorBrush(0xE4E9F2), Track = ColorBrush(0xF2F5F9);
    private static readonly Brush Sky = ColorBrush(0xACC9FF), Teal = ColorBrush(0x228F88), Mint = ColorBrush(0xD7F3EF);
    private static readonly Brush Purple = ColorBrush(0x7356B1), Lilac = ColorBrush(0xE9E1FF), Gold = ColorBrush(0xDF8625);
    private static readonly Brush RangeFill = new SolidColorBrush(Color.FromArgb(58,51,110,245));
    private readonly Dictionary<string,float[]> samples = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(double Start,double End,Scene Scene, ClickPoint[] Points)> cells = [];
    private double length, position, anchor;
    private int active;
    private bool draggingRange;
    private double Pixels => Math.Max(1,ActualWidth-Left-12);
    private double Pps => Pixels/Math.Max(.00001,ViewDuration);
    internal double Zoom {get;private set;} = 1;
    internal double ViewStart {get;private set;}
    internal double ViewDuration => length / Zoom;
    internal SpanTime? Range {get;private set;}
    internal event Action<double>? SeekRequested;
    internal event Action? RangeChanged;
    internal event Action? ScrollChanged;
    internal event Action<double>? BookmarkRequested;
    internal event Action<double>? CaptionRequested;

    public TimelineView()
    {
        Cursor = Cursors.IBeam;
        SnapsToDevicePixels = true;
        Focusable = true;
    }

    private static SolidColorBrush ColorBrush(uint rgb)
    {
        var brush = new SolidColorBrush(Color.FromRgb((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb));
        brush.Freeze();
        return brush;
    }

    internal void Update(Movie movie, bool reset)
    {
        cells.Clear();
        length = 0;
        foreach (var scene in movie.Scenes)
        {
            cells.Add((length,length+scene.Length,scene,scene.Clicks()));
            length += scene.Length;
        }
        if (reset) { Zoom=1; ViewStart=0; samples.Clear(); }
        Zoom = Math.Min(Zoom,Math.Max(1,length/.75));
        ViewStart = Math.Clamp(ViewStart,0,Math.Max(0,length-ViewDuration));
        ClearSelection();
        ScrollChanged?.Invoke();
        InvalidateVisual();
    }

    internal void SetWave(string path, float[] levels)
    {
        samples[path] = levels;
        InvalidateVisual();
    }

    internal void SetHead(double time, int index, bool follow)
    {
        position = Math.Clamp(time,0,length);
        active = index;
        if (follow && (position < ViewStart || position > ViewStart+ViewDuration))
            ScrollTo(position-ViewDuration*.12);
        InvalidateVisual();
    }

    internal void ScrollTo(double start)
    {
        double next = Math.Clamp(start,0,Math.Max(0,length-ViewDuration));
        if (Math.Abs(next-ViewStart)<1e-9) return;
        ViewStart = next;
        ScrollChanged?.Invoke();
        InvalidateVisual();
    }

    internal void SetZoom(double value,double focus)
    {
        double ratio = Math.Clamp((focus-ViewStart)/Math.Max(.001,ViewDuration),0,1);
        Zoom = Math.Clamp(value,1,Math.Max(1,length/.75));
        ViewStart = Math.Clamp(focus-ViewDuration*ratio,0,Math.Max(0,length-ViewDuration));
        ScrollChanged?.Invoke();
        InvalidateVisual();
    }

    internal void ClearSelection()
    {
        Range = null;
        RangeChanged?.Invoke();
        InvalidateVisual();
    }

    internal void SetSelection(SpanTime selection)
    {
        Range = selection;
        RangeChanged?.Invoke();
        InvalidateVisual();
    }

    private double X(double time) => Left+(time-ViewStart)*Pps;
    private double T(Point p) => Math.Clamp(ViewStart+(p.X-Left)/Pps,0,length);

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var p = e.GetPosition(this);
        if (p.X < Left || length <= 0) return;
        Focus();
        ClearSelection();
        anchor = T(p);
        draggingRange = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        if (e.ClickCount == 2 && !draggingRange)
        {
            if (p.Y > 122) CaptionRequested?.Invoke(anchor);
            else BookmarkRequested?.Invoke(anchor);
            return;
        }
        CaptureMouse();
        SeekRequested?.Invoke(anchor);
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!IsMouseCaptured) return;
        double at = T(e.GetPosition(this));
        if (draggingRange) SetSelection(new(Math.Min(anchor,at),Math.Max(anchor,at)));
        else SeekRequested?.Invoke(at);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (draggingRange && Range is { Length: < .017 }) ClearSelection();
        base.OnMouseLeftButtonUp(e);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            SetZoom(Zoom*(e.Delta>0?1.4:1/1.4),T(e.GetPosition(this)));
        else ScrollTo(ViewStart - Math.Sign(e.Delta)*ViewDuration*.18);
        e.Handled=true;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        dc.DrawRectangle(Brushes.White,null,new Rect(RenderSize));
        if (length <= 0) return;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        void Label(string text,double x,double y,Brush color,double maxWidth=80,bool mono=false,double font=11)
        {
            if (maxWidth < 10 || x>ActualWidth) return;
            var formatted = new FormattedText(text,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,
                mono?Mono:Face,font,color,dpi){MaxTextWidth=Math.Min(2000,maxWidth), MaxLineCount=1, Trimming=TextTrimming.CharacterEllipsis};
            dc.DrawText(formatted,new Point(x,y));
        }
        void Box(double a,double b,double y,double h,Brush fill,Pen? edge=null)
        {
            double x = Math.Max(Left-3,a), right=Math.Min(Left+Pixels+3,b);
            if (right<=x) return;
            dc.DrawRoundedRectangle(fill,edge,new Rect(x,y,right-x,h),4,4);
        }
        dc.DrawLine(new Pen(Line,1),new Point(0,0),new Point(ActualWidth,0));
        Label("画面",16,40,Dim);
        Label("点击",16,76,Dim);
        Label("音频",16,101,Dim);
        Label("字幕",16,129,Dim);
        dc.PushClip(new RectangleGeometry(new Rect(Left-3,0,Pixels+7,ActualHeight)));
        foreach (var area in new[]{(28,39),(71,22),(97,23),(124,24)})
            Box(Left,Left+Pixels,area.Item1,area.Item2,Track);
        double tick = new[] {.05,.1,.2,.5,1,2,5,10,15,30,60,120,300,600,1800,3600,7200,14400,36000,86400}
            .FirstOrDefault(t=>t*Pps>68,86400);
        for (double t=Math.Floor(ViewStart/tick)*tick; t<=ViewStart+ViewDuration+.001; t+=tick)
        {
            var sec=TimeSpan.FromSeconds(Math.Max(0,t));
            string stamp = sec.ToString(t>=3600?@"hh\:mm\:ss":tick>=1?@"mm\:ss":@"mm\:ss\.ff");
            if (X(t)+stamp.Length*6.2<ActualWidth-6) Label(stamp,X(t)+2,6,Dim,70,true);
            for(int j=0;j<5;j++)
            {
                double tx = X(t+tick*j/5);
                dc.DrawLine(new Pen(Line,1),new Point(tx,j==0?15:21),new Point(tx,26));
            }
        }
        var waveformPen = new Pen(Teal,1);
        for (int i=0; i<cells.Count; i++)
        {
            var cell = cells[i];
            if (cell.End<ViewStart || cell.Start>ViewStart+ViewDuration) continue;
            double begin=X(cell.Start), end=X(cell.End);
            double x=Math.Max(Left,begin), right=Math.Min(Left+Pixels,end);
            var scene = cell.Scene;
            var cut = scene.Edit;
            bool selected=i==active;
            Box(begin+1,end-1,28,39,selected ? Blue : WhiteBlue,selected ? null : new Pen(Sky,1));
            var name = Path.GetFileNameWithoutExtension(scene.Source.Video.Path);
            Label($"{i+1:00}    {name}",x+8,31,selected?Brushes.White:Ink,right-x-14,false,12);
            Label($"{scene.Length:0.00}s    {cut.Speed:0.##}×",x+8,49,selected?WhiteBlue:Dim,right-x-15,true);
            int last=-20;
            foreach (var p in cell.Points)
            {
                int px=(int)X(cell.Start+p.Time);
                if(px<Left-1 || px-last<4)continue;
                if(px>ActualWidth)break;
                dc.DrawEllipse(Blue,null,new Point(px,82),2.5,2.5);
                last=px;
            }
            if (scene.Source.HasSound)
            {
                Box(begin+1,end-1,97,23,cut.Volume==0?Track:Mint);
                if (samples.TryGetValue(scene.Source.Video.Path,out var data) && data.Length>0)
                {
                    for(double px=x+2;px<right-1;px+=2)
                    {
                        double source=cut.ToSource((px-begin)/Pps);
                        int n=Math.Clamp((int)(source/scene.Source.Video.Duration*data.Length),0,data.Length-1);
                        double a=Math.Clamp(data[n]*cut.Volume*10,.55,10);
                        dc.DrawLine(waveformPen,new Point(px,108.5-a),new Point(px,108.5+a));
                    }
                }
                else dc.DrawLine(waveformPen,new Point(x,108),new Point(right,108));
            }
            foreach(var cue in cut.Captions)
            {
                double a=X(cell.Start+cut.ToLocal(cue.Start)), b=X(cell.Start+cut.ToLocal(cue.End));
                if(b<Left || a>ActualWidth) continue;
                Box(a+1,b-1,124,24,Lilac);
                Label(cue.Text.Split('\n')[0],Math.Max(Left,a)+5,128,Purple,b-Math.Max(Left,a)-9);
            }
            foreach(var mark in cut.Markers)
            {
                var mx=X(cell.Start+cut.ToLocal(mark.Time));
                dc.DrawLine(new Pen(Gold,1.5),new Point(mx,24),new Point(mx,67));
                dc.DrawEllipse(Gold,null,new Point(mx,22),4,4);
            }
        }
        if (Range is { } r)
        {
            dc.DrawRectangle(RangeFill,new Pen(Blue,1),new Rect(X(r.Start),22,r.Length*Pps,128));
        }
        double at=X(position);
        dc.DrawLine(new Pen(Ink,1.7),new Point(at,21),new Point(at,150));
        dc.DrawRoundedRectangle(Ink,null,new Rect(at-4,15,8,11),2,2);
        dc.Pop();
    }
}
