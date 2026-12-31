using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace DogSC.Windows;

public sealed partial class TimelineView
{
    private readonly Queue<double> seenFrames=[];
    private DispatcherTimer? indicatorClock;
    private AssistantEvent? inspection;
    private long started,expires;
    private double flyFrom,flyTo,moveTime;
    private static readonly Geometry tipShape=Geometry.Parse("M 0,0 Q -.5,-2 1.5,-1 L 22,12 Q 24,13 22,14 L 13,16 L 9,24 Q 8,26 7,24 Z");
    internal void AssistantActivity(AssistantEvent update)
    {
        if(update.Error!=null){FinishAssistant();return;}
        if(update.Read&&update.Finished&&update.Times.Length==0&&inspection?.Image!=null)return;
        long now=Environment.TickCount64;
        if(update.Image!=null&&update.Times.Length!=0)
        {
            seenFrames.Enqueue(update.Times[0].Start);while(seenFrames.Count>36)seenFrames.Dequeue();
        }
        double target=update.Times.Length==0?position:update.Times[0].Start;
        flyFrom=inspection==null?position:CursorTime(now);
        flyTo=target;moveTime=Math.Clamp(Math.Abs(flyFrom-flyTo)*Pps*.65,160,400);
        inspection=update;started=now;expires=started+(update.Read?2400:1000);
        if(indicatorClock==null)
        {
            indicatorClock=new(){Interval=TimeSpan.FromMilliseconds(33)};
            indicatorClock.Tick+=(_,_)=>{
                if(Environment.TickCount64>expires){indicatorClock.Stop();inspection=null;InvalidateVisual();}
                else if(IsVisible&&!Sky.Reduce&&Environment.TickCount64-started<=920)InvalidateVisual();
            };
        }
        indicatorClock.Start();InvalidateVisual();
    }
    internal void FinishAssistant()
    {
        indicatorClock?.Stop();inspection=null;seenFrames.Clear();InvalidateVisual();
    }
    private static double EaseTravel(double ratio,bool far)
    {
        double a=0,b=1;
        for(int i=0;i<12;i++)
        {
            double t=(a+b)*.5,s=1-t;
            double x=3*s*s*t*(far?.595:.61)+3*s*t*t*(far?.003:.124)+t*t*t;
            if(x<ratio)a=t;else b=t;
        }
        double q=(a+b)*.5;return (3-2*q)*q*q;
    }
    private double CursorTime(long now)
    {
        double u=Sky.Reduce?1:Math.Clamp((now-started)/Math.Max(1,moveTime),0,1);
        return flyFrom+(flyTo-flyFrom)*EaseTravel(u,Math.Abs(flyTo-flyFrom)*Pps>200);
    }
    private void DrawAssistant(DrawingContext g)
    {
        if(drag!=Drag.None||length<=0||ActualWidth<Left+120||Bottom<=Ruler+20)return;
        foreach(var t in seenFrames)
            g.DrawEllipse(B("Accent"),null,new(Left+12+Pixels*t/length,Bottom+17),2,2);
        if(inspection is not {} view)return;
        if(view.Times.Length==0)
        {
            if(view.Read&&view.Title.Contains("时间线"))Line(g,Left+12,Bottom+19,Left+12+Pixels,Bottom+19,"Accent",2);
            return;
        }
        var lane=view.Lane??Lane.Picture;
        long now=Environment.TickCount64;
        double progress=Sky.Reduce?1:Math.Clamp((now-started-moveTime-45)/280,0,1);
        int count=view.Times.Length==1?1:Math.Clamp((int)Math.Ceiling(progress*view.Times.Length),1,view.Times.Length);
        var target=view.Times[count-1];
        double time=count==1?CursorTime(now):target.Start;
        if(view.Times.Length==1&&!view.Read&&!view.Finished)time+=target.Length*EaseTravel(progress,false);
        double x=Math.Clamp(X(time),Left+4,ActualWidth-10),y=Ruler+6;
        var dashed=new Pen(B("Accent"),1.8){DashStyle=view.Read&&view.Image==null?DashStyles.Dash:DashStyles.Solid};
        g.PushClip(new RectangleGeometry(new(Left,Ruler,ActualWidth-Left,Bottom-Ruler)));
        foreach(var row in rows.Where(r=>r.Lane==lane))
        {
            double top=RowY(row);
            if(top+row.Height<=Ruler||top>=Bottom)continue;
            foreach(var span in view.Times.Take(count))
            {
                if(span.End<ViewStart||span.Start>ViewStart+ViewDuration)continue;
                var hit=row.Parts.Where(p=>p.Start<=span.End+.001&&p.End>=span.Start-.001).ToArray();
                if(hit.Length==0&&view.Lane!=null)continue;
                if(span==target)y=Math.Clamp(top+row.Height*.54,Ruler+4,Bottom-5);
                foreach(var part in hit)
                {
                    double start=X(Math.Max(span.Start,part.Start));
                    double end=X(Math.Min(span.End,part.End));
                    if(end-start<1)continue;
                    if(row.Lane==Lane.Caption||view.Finished)Line(g,start,top+row.Height-3,end,top+row.Height-3,"Accent",2.2);
                    else g.DrawRoundedRectangle(null,dashed,new(start+1,top+3,Math.Max(1,end-start-2),Math.Max(3,row.Height-6)),5,5);
                }
            }
        }
        g.Pop();
        double side=x>ActualWidth-150?-1:1;
        string prefix=X(target.Start)<Left?"← ":X(target.Start)>ActualWidth?"→ ":"";
        string title=view.Image!=null?$"查看 {view.Done} 帧":view.Title;
        string tag=prefix+"AI · "+title+(prefix.Length==0?"":" "+TimeSpan.FromSeconds(target.Start).ToString(@"mm\:ss"));
        double width=Math.Min(170,47+title.Length*12+(prefix.Length>0?52:0));
        double tx=Math.Clamp(side<0?x-width-5:x+14,Left+2,Math.Max(Left+2,ActualWidth-width-3));
        double ty=Math.Clamp(y+13,Ruler+2,Bottom-23);
        g.DrawRoundedRectangle(B("Accent"),new Pen(B("Raised"),1),new(tx,ty,width,22),11,11);
        Text(g,tag,tx+9,ty+3,"Inverse",11.5,width-15);
        g.PushTransform(new TranslateTransform(x,Math.Clamp(y,Ruler+3,Bottom-20)));
        double scale=view.Read?.81:!Sky.Reduce&&progress is >0 and <1?.72:.84;
        g.PushTransform(new ScaleTransform(scale*side,scale));
        g.DrawGeometry(B("Accent"),new Pen(B("Raised"),1.8){LineJoin=PenLineJoin.Round},tipShape);
        g.Pop();g.Pop();
    }
}
