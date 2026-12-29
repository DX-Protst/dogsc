using System.Windows;
using System.Windows.Input;

namespace DogSC.Windows;

public sealed partial class TimelineView
{
    private Rect? lasso;
    private Pick[] highlighted=[];
    private readonly HashSet<Pick> group=[];
    private Pick anchorPick;
    private ModifierKeys pressMods;
    internal event Action<Pick[],Pick>? Many;
    internal void MarkMany(IEnumerable<Pick> picks,Pick anchor)
    {
        group.Clear();group.UnionWith(picks);
        anchorPick=anchor;InvalidateVisual();
    }
    private IEnumerable<Pick> Previous()=>group.Count!=0?group:selection.Kind==SelectKind.None?[]:[selection];
    private Pick[] Marquee(Rect area)
    {
        if(film==null)return [];
        var list=new List<Pick>();
        if((pressMods&(ModifierKeys.Shift|ModifierKeys.Control))!=0)list.AddRange(Previous());
        foreach(var r in rows)
        {
            double y=RowY(r);
            if(!film.Tracks.CanEdit(r.Lane)||y+r.Height-4<Math.Max(Ruler,area.Top)||y+4>area.Bottom)continue;
            foreach(var segment in r.Parts)
                if(X(segment.End)>area.Left&&X(segment.Start)<area.Right)list.Add(segment.Pick);
        }
        return list.Distinct().ToArray();
    }
    private void SelectMore(Row row,Segment next)
    {
        var anchor=group.Count>1?anchorPick:selection;
        bool shift=pressMods.HasFlag(ModifierKeys.Shift),add=pressMods.HasFlag(ModifierKeys.Control);
        List<Pick> values=add?Previous().ToList():[];
        var lane=row.Parts.OrderBy(p=>p.Start).Select(p=>p.Pick).ToList();
        int a=lane.IndexOf(anchor),b=lane.IndexOf(next.Pick);
        if(shift&&a>=0&&b>=0)
        {
            values.AddRange(lane.GetRange(Math.Min(a,b),Math.Abs(a-b)+1));
            Many?.Invoke(values.Distinct().ToArray(),anchor);return;
        }
        if(!values.Remove(next.Pick))values.Add(next.Pick);
        Many?.Invoke(values.ToArray(),values.LastOrDefault());
    }
    internal bool CancelDrag()
    {
        if(drag==Drag.None)return false;
        EndDrag();ReleaseMouseCapture();return true;
    }
    private bool TryMarker(Point point,int clicks)
    {
        if(film==null)return false;
        foreach(var (mark,index) in film.Markers().Select((x,i)=>(x.Marker,i)))
        {
            if(Math.Abs(X(mark.Time)-point.X)>9)continue;
            Picked?.Invoke(new(SelectKind.Mark,index),mark.Time);return true;
        }
        return false;
    }
}
