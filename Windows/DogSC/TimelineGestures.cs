using System.Windows;
using System.Windows.Input;

namespace DogSC.Windows;

public sealed partial class TimelineView
{
    private enum Drag { None,Seek,Range,Pan,Overview,Trim,Create,Scroll,RulerPress,Marquee,Marker }
    private Drag drag;
    private Point press;
    private double initial,originalView,originalVertical;
    private double? hover,insertion;
    private Row? originRow;
    private Segment? originPart;
    private SpanTime? proposal;
    private TrimMode mode;
    private bool changed;
    private ModifierKeys moveMods;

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
        Collapsed.Remove(lane);Folded.Remove(lane);Forced.Add(lane);
        BuildTracks();
        var row=rows.FirstOrDefault(r=>r.Lane==lane);
        if(row!=null)vertical=Math.Clamp(RowY(row)+vertical-Ruler-10,0,MaxVertical);
    }
    private Segment? ItemAt(Row? row,double x)
    {
        if(row==null)return null;
        if(row.Lane==Lane.Picture&&row.Parts.FirstOrDefault(p=>Math.Abs(X(p.End)-x)<=1.2) is {} before)return before;
        return row.Parts.LastOrDefault(p=>x>=X(p.Start)-.4&&x<=X(p.End)+.4);
    }
    protected override void OnManipulationStarting(ManipulationStartingEventArgs e)
    {
        e.ManipulationContainer=this;
        e.Mode=ManipulationModes.Scale|ManipulationModes.TranslateX|ManipulationModes.TranslateY;e.Handled=true;
    }
    protected override void OnManipulationDelta(ManipulationDeltaEventArgs e)
    {
        if(film==null)return;
        var d=e.DeltaManipulation;
        if(d.Scale.X>0&&Math.Abs(d.Scale.X-1)>.001)SetZoom(Zoom*d.Scale.X,Time(e.ManipulationOrigin.X));
        if(Math.Abs(d.Translation.X)>.1)ScrollTo(ViewStart-d.Translation.X/Pps);
        vertical=Math.Clamp(vertical-d.Translation.Y,0,MaxVertical);
        InvalidateVisual();e.Handled=true;
    }
    private TrimMode Handle(Segment part,double x,ModifierKeys modifiers=ModifierKeys.None)
    {
        double pad=Math.Min(7,Math.Max(2,(part.End-part.Start)*Pps*.27));
        if(Math.Abs(x-X(part.Start))<=pad)return TrimMode.Left;
        if(Math.Abs(x-X(part.End))<=pad)return modifiers.HasFlag(ModifierKeys.Control)?TrimMode.Rate:TrimMode.Right;
        return TrimMode.Move;
    }
    private double Snap(double t)
    {
        if(!Magnet||(moveMods&(ModifierKeys.Alt|ModifierKeys.Control))!=0||film==null)return t;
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
        foreach(var mark in markItems){Try(mark.Time);Try(mark.End);}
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
        if(film==null||markName?.IsMouseOver==true)return;
        Focus();e.Handled=true;
        BeginPress(e.GetPosition(this),e.ClickCount,Keyboard.Modifiers);
        if(drag!=Drag.None)CaptureMouse();
    }
    internal double PixelAt(double time)=>X(time);
    internal void BeginPress(Point point,int count=1,ModifierKeys modifiers=ModifierKeys.None)
    {
        if(film==null)return;
        if(drag!=Drag.None)CancelDrag();
        press=point;pressMods=moveMods=modifiers;
        originRow=RowAt(press);originPart=ItemAt(originRow,press.X);
        originalView=ViewStart;originalVertical=vertical;originalDuration=ViewDuration;
        if(seam>0&&seamTip.Contains(press)){Merge?.Invoke(seam);seam=-1;return;}
        seam=-1;transfer=Transfer.None;outwardHandle=null;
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
                if(!headers){LaneMenu?.Invoke();return;}
                if(press.X<12&&originRow.Lane!=Lane.Picture)Fold(originRow.Lane);
                else if(press.X<57)RowMenu?.Invoke(originRow.Lane,originRow.Layer);
                else if(press.X<80)LockRequested?.Invoke(originRow.Lane);
                else if(originRow.Audio)RowMenu?.Invoke(originRow.Lane,originRow.Layer);
                else if(originRow.Lane==Lane.Picture)FlipWave?.Invoke();
                else {Collapsed.Add(originRow.Lane);BuildTracks();}
            }
            return;
        }
        if(press.Y>=Bottom)
        {
            if(count==2){SetZoom(1,position);return;}
            StartBar();
        }
        else if(press.X>ActualWidth-8&&MaxVertical>0)drag=Drag.Scroll;
        else if(press.Y<Ruler)
        {
            if(press.Y<MarkHeight&&TryMarker(press,count))return;
            if(count==2){BookmarkRequested?.Invoke(initial);return;}
            if(Math.Abs(press.X-X(position))<=6)drag=Drag.Seek;
            else if(press.Y<MarkHeight)drag=Drag.Marquee;
            else drag=Drag.RulerPress;
        }
        else if(originRow?.Folded==true){Fold(originRow.Lane);return;}
        else if(Tool==TimelineTool.Hand)drag=Drag.Pan;
        else if(originPart!=null&&originRow!=null&&(pressMods&(ModifierKeys.Control|ModifierKeys.Shift))!=0&&
            !(pressMods==ModifierKeys.Control&&Handle(originPart,press.X,pressMods)==TrimMode.Rate))
        {
            SelectMore(originRow,originPart);return;
        }
        else if(pressMods==ModifierKeys.Shift)
        {
            drag=Drag.Range;initial=Snap(initial);SetSelection(new(initial,initial));
        }
        else if(originRow!=null&&film.Tracks.CanEdit(originRow.Lane))
        {
            outwardHandle=Outer(originRow,press.X);
            if(originPart==null&&outwardHandle!=null)originPart=outwardHandle;
            if(originPart!=null)
            {
                mode=Handle(originPart,press.X,pressMods);
                if(mode==TrimMode.Rate&&originPart.Pick.Kind is not (SelectKind.Scene or SelectKind.Element))mode=TrimMode.Right;
                if(Tool==TimelineTool.Blade||pressMods==ModifierKeys.Alt)
                {Split?.Invoke(originPart.Pick,initial);return;}
                if(count==2&&originRow.Lane==Lane.Picture&&mode!=TrimMode.Move)
                {Merge?.Invoke(originPart.Pick.Index+(mode==TrimMode.Right?1:0));return;}
                drag=Drag.Trim;
                Picked?.Invoke(originPart.Pick,Math.Clamp(initial,originPart.Start,Math.Max(originPart.Start,originPart.End-.0001)));
            }
            else if(originRow.Lane is Lane.Zoom or Lane.Tilt or Lane.Effect or Lane.Title or Lane.Caption)
            {
                if(selection.Kind!=SelectKind.None&&count==1){Picked?.Invoke(default,initial);return;}
                if(count==2&&originRow.Lane==Lane.Caption){CaptionRequested?.Invoke(initial);return;}
                drag=Drag.Create;initial=Snap(initial);
            }
            else {drag=Drag.Seek;Picked?.Invoke(default,initial);}
        }
        else {drag=Drag.Seek;ClearSelection();SeekRequested?.Invoke(initial);}
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if(film==null)return;
        var p=e.GetPosition(this);var row=RowAt(p);
        double time=Time(p.X);
        if(drag==Drag.None)
        {
            if(TrackMarkerHover(p))return;
            UpdateSeam(row,p);
            var part=ItemAt(row,p.X);
            hover=p.X>=Left&&p.Y>=Ruler&&p.Y<Bottom?time:null;
            Hover?.Invoke(hover??-1);
            if(Skim&&hover.HasValue)SkimRequested?.Invoke(time);
            Cursor=p.Y>=Bottom&&OverviewAt(p.X,false) is BarGrip.Left or BarGrip.Right?Cursors.SizeWE:
                (seam>=0&&seamTip.Contains(p))||p.X<Left?Cursors.Hand:Outer(row,p.X)!=null?Cursors.SizeWE:Tool==TimelineTool.Hand?Cursors.ScrollAll:
                Tool==TimelineTool.Blade?Cursors.Cross:part==null?Cursors.IBeam:
                Handle(part,p.X)!=TrimMode.Move?Cursors.SizeWE:Cursors.Arrow;
            InvalidateVisual();return;
        }
        if(!IsMouseCaptured||e.LeftButton!=MouseButtonState.Pressed)return;
        DragTo(p,Keyboard.Modifiers);
    }
    internal void DragTo(Point p,ModifierKeys modifiers=ModifierKeys.None)
    {
        if(film==null||drag==Drag.None)return;
        moveMods=modifiers;
        double time=Time(p.X);
        if((press-p).Length>2)changed=true;
        if(!changed)return;
        if(drag==Drag.RulerPress)
        {
            if((press-p).Length<4)return;
            drag=p.Y-press.Y>Math.Abs(p.X-press.X)?Drag.Marquee:Drag.Seek;
        }
        switch(drag)
        {
            case Drag.Marker:DraftMark(p.X);break;
            case Drag.Marquee:
                lasso=new Rect(press,new Point(Math.Clamp(p.X,Left,ActualWidth),Math.Clamp(p.Y,0,Bottom)));
                highlighted=Marquee(lasso.Value);
                break;
            case Drag.Seek:SeekRequested?.Invoke(Snap(time));break;
            case Drag.Range:
                time=Snap(time);SetSelection(new(Math.Min(initial,time),Math.Max(initial,time)));break;
            case Drag.Pan:
                ScrollTo(originalView-(p.X-press.X)/Pps);
                vertical=Math.Clamp(originalVertical+press.Y-p.Y,0,MaxVertical);break;
            case Drag.Scroll:
                vertical=Math.Clamp(originalVertical+(p.Y-press.Y)*MaxVertical/Math.Max(15,Bottom-Ruler-23),0,MaxVertical);break;
            case Drag.Overview:MoveBar(p.X);break;
            case Drag.Create:
                time=Snap(time);proposal=new(Math.Min(initial,time),Math.Max(initial,time));break;
            case Drag.Trim:DraftClip(p);break;
        }
        InvalidateVisual();
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if(drag==Drag.None)return;
        if(changed)DragTo(e.GetPosition(this),Keyboard.Modifiers);
        e.Handled=true;ReleasePress();
    }
    internal void ReleasePress()
    {
        if(drag==Drag.None)return;
        if(drag==Drag.Marker){CompleteMark();return;}
        var operation=drag;var next=proposal;var part=originPart;var row=originRow;
        var boxed=highlighted;var target=transfer;var layer=dropLayer;
        EndDrag();if(IsMouseCaptured)ReleaseMouseCapture();
        if(operation==Drag.Marquee&&changed)
        {
            Many?.Invoke(boxed,boxed.FirstOrDefault());return;
        }
        if(operation==Drag.RulerPress||operation==Drag.Marquee||operation==Drag.Seek&&!changed)
        {
            if(selection.Kind!=SelectKind.Key&&operation!=Drag.Seek)Picked?.Invoke(default,Snap(initial));
            else SeekRequested?.Invoke(Snap(initial));
            return;
        }
        if(operation==Drag.Create&&row!=null)
        {
            if(next is {Length:>.035} r)Created?.Invoke(row.Lane,r);
            else Picked?.Invoke(default,initial);
        }
        else if(operation==Drag.Trim&&next is {} s&&part!=null)
        {
            if(target==Transfer.Lift)Lifted?.Invoke(part.Pick.Index,s.Start,layer);
            else if(target==Transfer.Lower)Lowered?.Invoke(part.Pick.Index,s.Start);
            else Moved?.Invoke(part.Pick,s,mode);
        }
        else if(operation==Drag.Range)
        {
            if(Range is not {Length:>.01})ClearSelection();
            else SeekRequested?.Invoke(Range.Value.Start);
        }
    }
    private void EndDrag()
    {
        draggedMark=-1;pendingMark=null;outwardHandle=null;slot=-1;transfer=Transfer.None;dropLayer=null;
        lasso=null;highlighted=[];
        proposal=null;originRow=null;originPart=null;drag=Drag.None;InvalidateVisual();
    }
    protected override void OnLostMouseCapture(MouseEventArgs e){if(drag!=Drag.None)EndDrag();}
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        ClearMarkHover();seam=-1;
        hover=null;Hover?.Invoke(-1);if(Skim)SkimRequested?.Invoke(-1);InvalidateVisual();
    }
    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        var p=e.GetPosition(this);
        if(p.X<Left&&RowAt(p) is {} row)RowMenu?.Invoke(row.Lane,row.Layer);
        else if(p.X<Left)LaneMenu?.Invoke();
        else if(p.Y<MarkHeight)MarkMenu?.Invoke(HitMark(p.X).Index,Time(p.X));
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
