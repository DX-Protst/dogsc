using System.Windows;
using System.Windows.Input;

namespace DogSC.Windows;

public sealed partial class TimelineView
{
    private enum Drag { None,Seek,Range,Pan,Overview,Trim,Create,Scroll }
    private Drag drag;
    private Point press;
    private double initial,originalView,originalVertical;
    private double? hover,insertion;
    private Row? originRow;
    private Segment? originPart;
    private SpanTime? proposal;
    private TrimMode mode;
    private bool changed;

    private double RowY(Row row)
    {
        double top=Ruler-vertical;
        foreach(var item in rows){if(ReferenceEquals(row,item))break;top+=item.Height;}
        return top;
    }
    private Row? RowAt(Point p)
    {
        if(p.Y<Ruler||p.Y>=Bottom)return null;
        double y=Ruler-vertical;
        foreach(var row in rows){y+=row.Height;if(p.Y<y)return row;}
        return null;
    }
    internal Point? CenterOf(Pick target)
    {
        foreach(var row in rows)if(row.Parts.FirstOrDefault(p=>p.Pick==target) is {} part)
            return new(X((part.Start+part.End)*.5),RowY(row)+row.Height*.5);
        return null;
    }
    internal void Reveal(Lane lane)
    {
        Collapsed.Remove(lane);Forced.Add(lane);
        BuildTracks();
        var row=rows.FirstOrDefault(r=>r.Lane==lane);
        if(row!=null)vertical=Math.Clamp(RowY(row)+vertical-Ruler-10,0,MaxVertical);
    }
    private Segment? ItemAt(Row? row,double x)=>row?.Parts.LastOrDefault(p=>x>=X(p.Start)-1&&x<=X(p.End)+1);
    private TrimMode Handle(Segment part,double x)
    {
        double pad=Math.Min(7,Math.Max(2,(part.End-part.Start)*Pps*.27));
        if(Math.Abs(x-X(part.Start))<=pad)return TrimMode.Left;
        if(Math.Abs(x-X(part.End))<=pad)return Keyboard.Modifiers.HasFlag(ModifierKeys.Control)?TrimMode.Rate:TrimMode.Right;
        return TrimMode.Move;
    }
    private double Snap(double t)
    {
        if(!Magnet||Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)||film==null)return t;
        double nearest=t,distance=7/Pps;
        void Try(double point)
        {
            double delta=Math.Abs(point-t);
            if(delta<distance){nearest=point;distance=delta;}
        }
        if(drag!=Drag.Seek)Try(position);
        foreach(var row in rows)foreach(var p in row.Parts)
        {
            if(drag==Drag.Trim&&p.Pick==originPart?.Pick)continue;
            Try(p.Start);Try(p.End);
        }
        foreach(var mark in film.Markers())Try(mark.Marker.Time);
        return nearest;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if(film==null)return;
        if(Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            SetZoom(Zoom*Math.Pow(1.25,e.Delta/120d),Time(e.GetPosition(this).X));
        else if(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)||MaxVertical<1)
            ScrollTo(ViewStart-e.Delta/120d*.1*ViewDuration);
        else {vertical=Math.Clamp(vertical-e.Delta*.39,0,MaxVertical);InvalidateVisual();}
        e.Handled=true;
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if(film==null)return;
        Focus();press=e.GetPosition(this);e.Handled=true;
        originRow=RowAt(press);originPart=ItemAt(originRow,press.X);
        originalView=ViewStart;originalVertical=vertical;
        initial=Time(press.X);changed=false;hover=null;
        if(press.X<Left)
        {
            if(press.Y>=Bottom)SetZoom(1,position);
            else if(press.Y<Ruler)
            {
                if(headers&&press.X>Left-28){headers=false;InvalidateVisual();}
                else if(!headers){headers=true;InvalidateVisual();}
                else LaneMenu?.Invoke();
            }
            else if(originRow!=null)
            {
                if(!headers||press.X<57){LaneMenu?.Invoke();return;}
                if(press.X<80)LockRequested?.Invoke(originRow.Lane);
                else if(originRow.Lane!=Lane.Picture){Collapsed.Add(originRow.Lane);BuildTracks();}
                else LaneMenu?.Invoke();
            }
            return;
        }
        if(press.Y>=Bottom)
        {
            if(e.ClickCount==2){SetZoom(1,position);return;}
            drag=Drag.Overview;
            ScrollTo((press.X-Left-12)/Pixels*length-ViewDuration/2);originalView=ViewStart;
            if(Zoom<=1)SeekRequested?.Invoke(initial);
        }
        else if(press.X>ActualWidth-8&&MaxVertical>0)drag=Drag.Scroll;
        else if(Tool==TimelineTool.Hand)drag=Drag.Pan;
        else if(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            if(originPart?.Pick.Kind==SelectKind.Scene&&selection.Kind==SelectKind.Scene&&
                selection.Index>=0&&selection.Index<film.Scenes.Length)
            {
                var span=new ExportScope(Math.Min(selection.Index,originPart.Pick.Index),
                    Math.Max(selection.Index,originPart.Pick.Index)).Times(film);
                SetSelection(span);SeekRequested?.Invoke(span.Start);return;
            }
            drag=Drag.Range;initial=Snap(initial);SetSelection(new(initial,initial));
        }
        else if(press.Y<Ruler)
        {
            foreach(var (mark,index) in film.Markers().Select((x,i)=>(x.Marker,i)))
                if(Math.Abs(X(mark.Time)-press.X)<6)
                {Picked?.Invoke(new(SelectKind.Mark,index),mark.Time);return;}
            if(e.ClickCount==2){BookmarkRequested?.Invoke(initial);return;}
            drag=Drag.Seek;ClearSelection();SeekRequested?.Invoke(Snap(initial));
        }
        else if(originRow!=null&&film.Tracks.CanEdit(originRow.Lane))
        {
            if(originPart!=null)
            {
                mode=Handle(originPart,press.X);
                if(Tool==TimelineTool.Blade||Keyboard.Modifiers==ModifierKeys.Alt)
                {Split?.Invoke(originPart.Pick,initial);return;}
                if(e.ClickCount==2&&originRow.Lane==Lane.Picture&&mode!=TrimMode.Move)
                {Merge?.Invoke(originPart.Pick.Index+(mode==TrimMode.Right?1:0));return;}
                drag=Drag.Trim;
                Picked?.Invoke(originPart.Pick,Math.Clamp(initial,originPart.Start,Math.Max(originPart.Start,originPart.End-.0001)));
            }
            else if(originRow.Lane is Lane.Zoom or Lane.Tilt or Lane.Effect or Lane.Title or Lane.Caption)
            {
                if(e.ClickCount==2&&originRow.Lane==Lane.Caption){CaptionRequested?.Invoke(initial);return;}
                drag=Drag.Create;initial=Snap(initial);
            }
            else {drag=Drag.Seek;Picked?.Invoke(default,initial);}
        }
        else {drag=Drag.Seek;ClearSelection();SeekRequested?.Invoke(initial);}
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if(film==null)return;
        var p=e.GetPosition(this);var row=RowAt(p);
        double time=Time(p.X);
        if(drag==Drag.None)
        {
            var part=ItemAt(row,p.X);
            hover=p.X>=Left&&p.Y>=Ruler&&p.Y<Bottom?time:null;
            Hover?.Invoke(hover??-1);
            if(Skim&&hover.HasValue)SkimRequested?.Invoke(time);
            Cursor=p.X<Left?Cursors.Hand:Tool==TimelineTool.Hand?Cursors.ScrollAll:
                Tool==TimelineTool.Blade?Cursors.Cross:part==null?Cursors.IBeam:
                Handle(part,p.X)!=TrimMode.Move?Cursors.SizeWE:Cursors.Arrow;
            InvalidateVisual();return;
        }
        if(!IsMouseCaptured||e.LeftButton!=MouseButtonState.Pressed)return;
        if((press-p).Length>2)changed=true;
        if(!changed)return;
        switch(drag)
        {
            case Drag.Seek:SeekRequested?.Invoke(Snap(time));break;
            case Drag.Range:
                time=Snap(time);SetSelection(new(Math.Min(initial,time),Math.Max(initial,time)));break;
            case Drag.Pan:
                ScrollTo(originalView-(p.X-press.X)/Pps);
                vertical=Math.Clamp(originalVertical+press.Y-p.Y,0,MaxVertical);break;
            case Drag.Scroll:
                vertical=Math.Clamp(originalVertical+(p.Y-press.Y)*MaxVertical/Math.Max(15,Bottom-Ruler-23),0,MaxVertical);break;
            case Drag.Overview:
                if(Zoom<=1)SeekRequested?.Invoke(time);
                else ScrollTo(originalView+(p.X-press.X)/Pixels*length);
                break;
            case Drag.Create:
                time=Snap(time);proposal=new(Math.Min(initial,time),Math.Max(initial,time));break;
            case Drag.Trim when originPart!=null:
                double old=originPart.Start,end=originPart.End,len=end-old;
                double delta=(p.X-press.X)/Pps;
                if(mode==TrimMode.Move)
                {
                    double start=Math.Clamp(Snap(old+delta),0,Math.Max(0,length-len));
                    proposal=new(start,start+len);
                }
                else if(mode==TrimMode.Left)proposal=new(Math.Clamp(Snap(old+delta),0,Math.Max(0,end-.016)),end);
                else proposal=new(old,Math.Max(old+.016,Snap(end+delta)));
                break;
        }
        InvalidateVisual();
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if(drag==Drag.None)return;
        var operation=drag;var next=proposal;var part=originPart;var row=originRow;
        EndDrag();ReleaseMouseCapture();e.Handled=true;
        if(operation==Drag.Create&&row!=null)
        {
            if(next is {Length:>.035} r)Created?.Invoke(row.Lane,r);
            else Picked?.Invoke(default,initial);
        }
        else if(operation==Drag.Trim&&next is {} s&&part!=null)Moved?.Invoke(part.Pick,s,mode);
        else if(operation==Drag.Range)
        {
            if(Range is not {Length:>.01})ClearSelection();
            else SeekRequested?.Invoke(Range.Value.Start);
        }
    }
    private void EndDrag()
    {
        proposal=null;originRow=null;originPart=null;drag=Drag.None;InvalidateVisual();
    }
    protected override void OnLostMouseCapture(MouseEventArgs e){if(drag!=Drag.None)EndDrag();}
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        hover=null;Hover?.Invoke(-1);if(Skim)SkimRequested?.Invoke(-1);InvalidateVisual();
    }
    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        var p=e.GetPosition(this);
        if(p.X<Left)LaneMenu?.Invoke();
        else ContextRequested?.Invoke(ItemAt(RowAt(p),p.X)?.Pick??default,Time(p.X));
        e.Handled=true;
    }
    protected override void OnDragOver(DragEventArgs e)
    {
        if(e.Data.GetDataPresent(typeof(Asset))||e.Data.GetDataPresent(DataFormats.FileDrop)||e.Data.GetDataPresent(typeof(Element)))
        {
            insertion=Snap(Time(e.GetPosition(this).X));
            e.Effects=DragDropEffects.Copy;e.Handled=true;InvalidateVisual();
        }
    }
    protected override void OnDragLeave(DragEventArgs e){insertion=null;InvalidateVisual();}
    internal event Action<Element,double>? ElementDropped;
    protected override void OnDrop(DragEventArgs e)
    {
        var pt=e.GetPosition(this);
        double t=insertion??Time(pt.X);insertion=null;InvalidateVisual();
        var lane=RowAt(pt)?.Lane??Lane.Overlay;
        if(e.Data.GetData(typeof(Asset)) is Asset item)AssetDropped?.Invoke(item,t,lane);
        else if(e.Data.GetData(typeof(Element)) is Element element)ElementDropped?.Invoke(element,t);
        else if(e.Data.GetData(DataFormats.FileDrop) is string[] paths)FilesDropped?.Invoke(paths,t,lane);
        else return;
        e.Handled=true;
    }
}
