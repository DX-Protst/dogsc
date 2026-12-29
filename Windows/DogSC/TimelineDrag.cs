using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace DogSC.Windows;

public sealed partial class TimelineView
{
    private enum BarGrip { Pan,Left,Right,Seek }
    private enum Transfer { None,Lift,Lower }
    private BarGrip barGrip;
    private Transfer transfer;
    private Point pointer;
    private int? dropLayer;
    private double originalDuration;
    private Segment? outwardHandle;
    private int seam=-1,slot=-1;
    private Rect seamTip;
    private string seamLabel="";
    internal event Action<int,double,int?>? Lifted;
    internal event Action<int,double>? Lowered;

    internal void SetVisible(double start,double end)
    {
        double visible=Math.Clamp(end-start,Math.Min(.5,length),length);
        Zoom=Math.Clamp(length/visible,1,MaximumZoom);
        ScrollTo(start);
    }
    private double OverviewTime(double x)=>Math.Clamp((x-Left-12)/Pixels*length,0,length);
    private BarGrip OverviewAt(double x,bool alt)
    {
        if(alt)return BarGrip.Seek;
        var a=Left+12+ViewStart/length*Pixels;
        var b=a+Pixels/Zoom;
        if(Math.Abs(x-a)<6&&Math.Abs(x-a)<Math.Abs(x-b))return BarGrip.Left;
        if(Math.Abs(x-b)<6)return BarGrip.Right;
        return Zoom<=1?BarGrip.Seek:BarGrip.Pan;
    }
    private void StartBar()
    {
        barGrip=OverviewAt(press.X,pressMods.HasFlag(ModifierKeys.Alt));
        drag=Drag.Overview;
        double t=OverviewTime(press.X);
        if(barGrip==BarGrip.Seek)SeekRequested?.Invoke(t);
        if(barGrip==BarGrip.Pan&&(t<ViewStart||t>ViewStart+ViewDuration))
        {ScrollTo(t-ViewDuration/2);originalView=ViewStart;}
    }
    private void MoveBar(double x)
    {
        double delta=(x-press.X)/Pixels*length;
        var right=originalView+originalDuration;
        switch(barGrip)
        {
            case BarGrip.Left:SetVisible(Math.Clamp(originalView+delta,0,Math.Max(0,right-.5)),right);break;
            case BarGrip.Right:SetVisible(originalView,Math.Min(length,right+delta));break;
            case BarGrip.Seek:SeekRequested?.Invoke(OverviewTime(x));break;
            default:ScrollTo(originalView+delta);break;
        }
    }

    private Segment? Outer(Row? row,double x)
    {
        if(row==null||!film!.Tracks.CanEdit(row.Lane))return null;
        foreach(var p in row.Parts)
        {
            if(!Highlighted(p.Pick)||(p.End-p.Start)*Pps>=36)continue;
            double a=X(p.Start),b=X(p.End);
            if(x>=a-6&&x<a||x>=b&&x<=b+6)return p;
        }
        return null;
    }
    private void UpdateSeam(Row? row,Point p)
    {
        if(seam>=0&&seamTip.Contains(p)&&film?.MissingAt(seam)!=null)return;
        seam=-1;
        if(row?.Lane!=Lane.Picture||Tool!=TimelineTool.Select||film==null)return;
        double min=7;
        foreach(var part in row.Parts.Skip(1))
        {
            double dist=Math.Abs(p.X-X(part.Start));
            if(dist>min||film.MissingAt(part.Pick.Index) is not double gap)continue;
            seam=part.Pick.Index;min=dist;
            seamLabel=gap>.0001?$"恢复 {gap:0.##} 秒":"合并切口";
            double width=gap>.0001?106:84;
            double x=Math.Clamp(X(part.Start)-width/2,Left+4,Math.Max(Left+4,ActualWidth-width-5));
            double y=Math.Clamp(RowY(row)+row.Height*.5-12,Ruler,Math.Max(Ruler,Bottom-24));
            seamTip=new(x,y,width,24);
        }
    }
    private void DrawSeam(DrawingContext g)
    {
        if(seam<=0||drag!=Drag.None)return;
        g.DrawRoundedRectangle(B("Raised"),new Pen(B("Rail"),1),seamTip,8,8);
        Icon(g,"converge",seamTip.Left+15,seamTip.Top+12,14,"Accent");
        Text(g,seamLabel,seamTip.Left+27,seamTip.Top+5,"Ink",11,seamTip.Width-30);
    }
    private double SnapEdge(double time,double min,double max,double width=0,bool rate=false)
    {
        max=Math.Max(min,max);time=Math.Clamp(time,min,max);
        if(!Magnet||moveMods.HasFlag(ModifierKeys.Alt)||(!rate&&moveMods.HasFlag(ModifierKeys.Control)))return time;
        double best=time,dist=7/Pps;
        void Try(double p)
        {
            if(p<min||p>max||Math.Abs(p-time)>=dist)return;
            dist=Math.Abs(p-time);best=p;
        }
        void Target(double p){Try(p);if(width>0)Try(p-width);}
        Target(position);Target(0);Target(length);
        foreach(var row in rows)
            foreach(var s in row.Parts)
                if(s.Pick!=originPart?.Pick){Target(s.Start);Target(s.End);}
        foreach(var mark in markItems){Target(mark.Time);Target(mark.End);}
        return best;
    }
    private void DraftClip(Point p)
    {
        if(originPart==null||originRow==null||film==null)return;
        if(outwardHandle!=null)
        {
            originPart=outwardHandle;
            mode=press.X<X(originPart.Start)?TrimMode.Left:pressMods.HasFlag(ModifierKeys.Control)?TrimMode.Rate:TrimMode.Right;
            Picked?.Invoke(originPart.Pick,mode==TrimMode.Left?originPart.Start:originPart.End-.000001);
            outwardHandle=null;
        }
        pointer=p;
        var part=originPart;
        double a=part.Start,b=part.End,len=b-a;
        double delta=(p.X-press.X)/Pps+ViewStart-originalView;
        bool primary=part.Pick.Kind==SelectKind.Scene;
        var scene=primary?film.Scenes[part.Pick.Index]:null;
        double min=scene==null?.016:1d/scene.Source.Video.Fps;
        if(mode==TrimMode.Move)
        {
            double distance=p.Y-press.Y;
            bool lift=primary&&film.Scenes.Length>1&&film.Tracks.CanEdit(Lane.Overlay)&&
                (transfer==Transfer.Lift?p.Y<RowY(originRow):p.Y<RowY(originRow)-6&&
                (distance< -24||distance< -14&&-distance>Math.Abs(press.X-p.X)*.75));
            bool lower=originRow.Lane==Lane.Overlay&&RowAt(p)?.Lane==Lane.Picture&&film.Tracks.CanEdit(Lane.Picture);
            transfer=lift?Transfer.Lift:lower?Transfer.Lower:Transfer.None;
            dropLayer=lift&&RowAt(p) is {Lane:Lane.Overlay or Lane.Title} top?top.Layer:null;
            double last=lift?length-2*len:lower?length:length-len;
            double start=SnapEdge(a+delta,0,Math.Max(0,last),lower?0:len);
            proposal=new(start,start+len);
            slot=primary&&!lift?film.ReorderIndex(part.Pick.Index,start):-1;
            return;
        }
        if(mode==TrimMode.Left)
        {
            double left=scene!=null?a-scene.Edit.In/scene.Edit.Speed:part.Element is {File:not null,Kind:not ElementKind.Image} item?
                Math.Max(0,a-item.SourceIn/item.Speed):0;
            if(part.Pick.Kind==SelectKind.Key)left=film.Start(part.Pick.Scene);
            proposal=new(SnapEdge(a+delta,left,b-min),b);
        }
        else
        {
            double last=length;
            if(mode==TrimMode.Rate)
            {
                double duration=len*(scene?.Edit.Speed??part.Element?.Speed??1);
                min=Math.Max(min,duration/4);
                last=Math.Min(primary?double.MaxValue:length,a+duration*4);
            }
            else if(scene!=null)
            {
                double limit=scene.Edit.FreezeAt!=null||scene.Source.Video.IsPicture?86400:scene.Source.Video.Duration;
                last=a+(limit-scene.Edit.In)/scene.Edit.Speed;
            }
            else if(part.Pick.Kind==SelectKind.Key)last=film.Start(part.Pick.Scene)+film.Scenes[part.Pick.Scene].Length;
            else if(part.Element is {File:{} file,Audio.Loop:false} item&&waveDuration.TryGetValue(file,out double duration))
                last=Math.Min(last,a+(duration-item.SourceIn)/item.Speed);
            proposal=new(a,SnapEdge(b+delta,a+min,last,rate:mode==TrimMode.Rate));
        }
    }
    private static Segment Translate(Segment s,double delta)=>s with{Start=s.Start+delta,End=s.End+delta};
    private Segment DraftNeighbor(Segment p)
    {
        if(proposal is not {} next||originPart is not {} part||p.Pick.Kind!=SelectKind.Scene||part.Pick.Kind!=SelectKind.Scene)return p;
        int mine=part.Pick.Index,i=p.Pick.Index;
        if(mode==TrimMode.Left&&i<mine)return Translate(p,next.Start-part.Start);
        if(mode is TrimMode.Right or TrimMode.Rate&&i>mine)return Translate(p,next.End-part.End);
        if(mode!=TrimMode.Move)return p;
        if(i>mine&&(transfer==Transfer.Lift||i<=slot))return Translate(p,part.Start-part.End);
        if(i<mine&&i>=slot&&slot>=0)return Translate(p,part.End-part.Start);
        return p;
    }
    private void DrawTrim(DrawingContext g)
    {
        if(drag!=Drag.Trim||originRow==null||originPart is not {} original||proposal is not {} span||film==null)return;
        var row=originRow;
        double pad=row.Lane==Lane.Picture?5:4,h=row.Height-pad*2;
        double top=RowY(row)+pad;
        double left=X(span.Start),right=X(span.End);
        if(mode==TrimMode.Move)
        {
            double target=span.Start;
            if(slot>=0)target=slot<=original.Pick.Index?film.Start(slot):film.Start(slot)+film.Scenes[slot].Length-span.Length;
            double dest=X(target);
            if(transfer!=Transfer.None)top=Math.Clamp(pointer.Y-h/2,Ruler,Math.Max(Ruler,Bottom-h));
            else if(Sky.Motion)top-=5;
            Line(g,dest,Math.Max(Ruler,top-4),dest,Math.Min(Bottom,top+h+4),"Accent",2.5);
            g.DrawRoundedRectangle(Wash,null,new(left+2,top+4,Math.Max(1,right-left),h),7,7);
        }
        else Line(g,mode==TrimMode.Left?left:right,Ruler,mode==TrimMode.Left?left:right,Bottom,"Accent",1.5);
        var preview=original with {Start=span.Start,End=span.End,SampleShift=mode==TrimMode.Left?span.Start-original.Start:0};
        DrawSegment(g,row,preview,top,h);
        DrawHandles(g,preview,top,h);
        string tip=transfer switch
        {
            Transfer.Lift=>"移到画面叠加",Transfer.Lower=>"移到主轨",
            _=>mode switch
            {
                TrimMode.Move=>TimeSpan.FromSeconds(Math.Max(0,span.Start)).ToString(@"mm\:ss\.ff"),
                TrimMode.Rate=>$"{(original.End-original.Start)*(row.Lane==Lane.Picture?film.Scenes[original.Pick.Index].Edit.Speed:original.Element?.Speed??1)/span.Length:0.##}×",
                _=>$"{span.Length:0.00}s   {span.Length-original.End+original.Start:+0.00;-0.00;0}s"
            }
        };
        Text(g,tip,Math.Clamp(pointer.X+12,Left+6,Math.Max(Left+6,ActualWidth-131)),Math.Max(Ruler+2,top-22),"Ink",11,129,true,true);
    }
}
