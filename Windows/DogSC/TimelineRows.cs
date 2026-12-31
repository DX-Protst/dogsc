using System.Windows;
using System.Windows.Media;

namespace DogSC.Windows;

public sealed partial class TimelineView
{
    private HashSet<int>? presetPreview;
    internal void PreviewChoice(int[]? indices)
    {
        presetPreview=indices?.ToHashSet();InvalidateVisual();
    }
    private bool Highlighted(Pick pick)=>presetPreview!=null?pick.Kind==SelectKind.Scene&&presetPreview.Contains(pick.Index):
        lasso.HasValue?highlighted.Contains(pick):selection==pick||group.Contains(pick);
    private void DrawRow(DrawingContext g,Row row,double y)
    {
        double padding=row.Lane==Lane.Picture?5:4;
        double top=y+padding,h=row.Height-2*padding;
        var parts=row.Parts;
        if(row.Folded)
        {
            foreach(var p in parts)
            {
                double left=Math.Max(Left,X(p.Start)),right=Math.Min(ActualWidth,X(p.End));
                if(right<=left)continue;
                g.DrawRoundedRectangle(B(Highlighted(p.Pick)?"Accent":"Rail"),null,new(left,y+10,right-left,4),2,2);
            }
            return;
        }
        bool compact=row.Lane==Lane.Picture&&!WaveMode&&drag!=Drag.Trim&&!insertion.HasValue;
        var handles=new List<Segment>();
        for(int i=0;i<parts.Count;i++)
        {
            var p=parts[i];
            if(drag==Drag.Trim&&proposal!=null)
            {
                if(p.Pick==originPart?.Pick)continue;
                p=DraftNeighbor(p);
            }
            if(p.End<ViewStart||p.Start>ViewStart+ViewDuration)continue;
            if(compact&&(p.End-p.Start)*Pps<24)
            {
                int j=i;
                while(j+1<parts.Count&&(parts[j+1].End-parts[j+1].Start)*Pps<24)j++;
                if(j-i>=3)
                {
                    DrawStrip(g,parts,i,j,top,h);
                    for(int k=i;k<=j;k++)if(Highlighted(parts[k].Pick))handles.Add(parts[k]);
                    i=j;continue;
                }
            }
            DrawSegment(g,row,p,top,h);
            if(Highlighted(p.Pick))handles.Add(p);
        }
        foreach(var part in handles)DrawHandles(g,part,top,h);
    }
    private void DrawStrip(DrawingContext g,List<Segment> parts,int from,int to,double y,double height)
    {
        double x=Math.Max(Left,X(parts[from].Start)),end=Math.Min(ActualWidth,X(parts[to].End));
        if(end<=x||film==null)return;
        var band=new Rect(x,y,Math.Max(1,end-x-1),height);
        g.PushClip(new RectangleGeometry(band,6,6));
        g.DrawRectangle(B("Hot"),null,band);
        double tile=height*1.55;
        for(double p=x;p<end;p+=tile)
        {
            var loc=film.Locate(Time(Math.Min(end-.1,p+tile*.4)));
            var scene=film.Scenes[loc.Index];
            var poster=Poster(scene.Source.Video.Path,scene.Edit.FreezeAt??loc.Source);
            if(poster!=null)
            {
                var w=height*poster.Width/Math.Max(1,poster.Height);
                g.DrawImage(poster,new(p,y,w+.35,height));tile=w;
            }
        }
        for(int i=from+1;i<=to;i++)
        {
            double cut=X(parts[i].Start);
            g.DrawRectangle(Badge,null,new(cut-1,y,2,11));
            g.DrawRectangle(Brushes.White,null,new(cut-.5,y,1,8));
        }
        g.Pop();
    }
    private void DrawHandles(DrawingContext g,Segment part,double y,double height)
    {
        double x=X(part.Start),end=X(part.End)-1.5;
        double w=Math.Max(1.8,end-x);
        if(part.Pick.Kind==SelectKind.Caption&&w>=30)
        {
            foreach(double cx in new[]{x+4,end-4})
                g.DrawRoundedRectangle(B("Inverse"),null,new(cx-.9,y+height/2-6,1.8,12),.9,.9);
            return;
        }
        if(w>4&&height>5)g.DrawRoundedRectangle(null,new Pen(Brushes.White,.7),new(x+1.6,y+1.6,w-3.2,height-3.2),4.5,4.5);
        g.DrawRoundedRectangle(null,new Pen(B("Accent"),2),new(x,y,w,height),6,6);
        foreach(double left in w<36?new[]{x-5,end+1}:new[]{x,end-5})
        {
            g.DrawRoundedRectangle(B("Accent"),null,new(left,y,5,height),2,2);
            for(int i=-1;i<=1;i++)g.DrawEllipse(Brushes.White,null,new(left+2.5,y+height/2+i*3),.65,.65);
        }
    }
    private void DrawSpanBars(DrawingContext g)
    {
        foreach(var row in rows)
            foreach(var p in row.Parts)
                if(Highlighted(p.Pick)&&p.End>=ViewStart&&p.Start<=ViewStart+ViewDuration)
                    g.DrawRoundedRectangle(B("Accent"),null,new(X(p.Start),Ruler-2,Math.Max(1,(p.End-p.Start)*Pps),2),1,1);
    }
    private void SceneTag(DrawingContext g,Segment part,Cut cut,Rect bounds)
    {
        double w=bounds.Width,x=bounds.X+9,y=bounds.Y+7;
        double secs=part.End-part.Start;
        string duration=secs<.1?$"{secs:0.00}s":$"{secs:0.#}s";
        bool freeze=cut.FreezeAt!=null;
        if(freeze&&w>18)
        {
            g.DrawRoundedRectangle(Badge,null,new(x-4,y-2,19,18),4,4);
            Symbol.Draw(g,"freezeFrame",Brushes.White,new Rect(x-2,y,14,14));
            x+=21;w-=21;
        }
        if(w>36)
        {
            double labelWidth=duration.Length*6.7+3;
            if(w>labelWidth+60)
            {
                if(w>160&&!freeze)
                {
                    string icon=cut.Motion!=null?"code":film!.Scenes[part.Pick.Index].Source.Video.IsPicture?"image":"film";
                    g.DrawRoundedRectangle(Badge,null,new(x-4,y-2,20,18),4,4);
                    Symbol.Draw(g,icon,Brushes.White,new Rect(x-1,y,14,14));
                    x+=22;w-=22;
                }
                Text(g,part.Label,x+1,y,max:w-32-labelWidth,badge:true);
            }
            Text(g,duration,Math.Max(x,bounds.Right-labelWidth-7),y,max:Math.Min(w-14,labelWidth+3),badge:true);
            if(cut.Speed!=1)Text(g,$"{cut.Speed:0.##}×",bounds.X+10,bounds.Bottom-22,max:bounds.Width-16,badge:true);
        }
    }
}
