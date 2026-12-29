namespace DogSC.Windows;

/// Source time is shared by repeated uses of a recording. Duration is always in output seconds.
/// An inserted asset gets a new identity, inherited only by its splits and duplicates.
internal readonly record struct SourceMark(Guid Source,Marker Mark)
{
    internal static bool Valid(Marker mark)=>mark.Id!=Guid.Empty&&mark.Label is {Length:<=256}&&
        mark.Time is >=0 and <=8640000&&mark.Duration is >=0 and <=8640000;
}

internal sealed partial record Movie
{
    internal SourceMark[] Bookmarks {get;init;}=[];
    internal SourceMark[] AllBookmarks()
    {
        // Captures and early Windows documents seed their markers on the original untrimmed cut.
        if(Scenes.All(s=>s.Edit.Markers.Length==0))return Bookmarks;
        return Bookmarks.Concat(Scenes.SelectMany(s=>s.Edit.Markers.Select(m=>new SourceMark(s.Edit.BookmarkSource,m))))
            .DistinctBy(b=>b.Mark.Id).ToArray();
    }
    private Movie SetBookmarks(SourceMark[] values)=>this with
    {
        Bookmarks=values,
        Scenes=Scenes.All(s=>s.Edit.Markers.Length==0)?Scenes:Scenes.Select(s=>s.Edit.Markers.Length==0?s:
            s with {Edit=s.Edit with {Markers=[]}}).ToArray()
    };
    internal Movie AsImported()
    {
        var map=new Dictionary<Guid,Guid>();
        Guid Key(Guid source)
        {
            if(!map.TryGetValue(source,out var id))map[source]=id=Guid.NewGuid();
            return id;
        }
        return this with
        {
            Scenes=Scenes.Select(s=>s with{Edit=s.Edit with{Markers=[],BookmarkSource=Key(s.Edit.BookmarkSource)}}).ToArray(),
            Bookmarks=AllBookmarks().Select(m=>new SourceMark(Key(m.Source),m.Mark with{Id=Guid.NewGuid()})).ToArray()
        };
    }
    public IEnumerable<(Marker Marker,int Index)> Markers()
    {
        var marks=AllBookmarks();
        if(marks.Length==0)yield break;
        var groups=marks.OrderBy(a=>a.Mark.Time).ToLookup(a=>a.Source,a=>a.Mark);
        double offset=0,length=Length;
        for(int i=0;i<Scenes.Length;i++)
        {
            var cut=Scenes[i].Edit;
            foreach(var m in groups[cut.BookmarkSource])
            {
                if(m.Time>=cut.Out)break;
                if(m.Time<cut.In)continue;
                double time=offset+cut.ToLocal(m.Time);
                yield return (m with{Time=time,Duration=Math.Min(m.Duration,Math.Max(0,length-time))},i);
            }
            offset+=cut.Length;
        }
    }
    internal int MarkAt(double time)
    {
        var at=Locate(time);
        double tolerance=.5/Scenes[at.Index].Source.Video.Fps+.000001;
        int i=0;
        foreach(var entry in Markers())
        {
            if(entry.Index==at.Index&&Math.Abs(entry.Marker.Time-time)<=tolerance)return i;
            i++;
        }
        return -1;
    }
    internal Movie PlaceMark(double time,double duration=0,Guid? id=null,string? name=null)
    {
        var marks=AllBookmarks().ToList();
        int current=id is {} existing?marks.FindIndex(m=>m.Mark.Id==existing):-1;
        if(current<0&&id.HasValue)return this;
        var loc=Locate(Math.Clamp(time,0,Math.Max(0,Length-.000001)));
        var cut=Scenes[loc.Index].Edit;
        var source=cut.BookmarkSource;
        double start=Math.Min(cut.Out-.000001,loc.Source);
        string label=current>=0?marks[current].Mark.Label:"";
        if(!string.IsNullOrWhiteSpace(name))label=name.Trim();
        if(label.Length==0)
        {
            int n=marks.Select(m=>m.Mark.Label).Where(s=>s.StartsWith("标记 ",StringComparison.Ordinal)).
                Select(s=>int.TryParse(s.AsSpan(3),out int j)&&j<10000000?j:0).DefaultIfEmpty().Max();
            label=$"标记 {Math.Max(n,marks.Count)+1}";
        }
        var mark=new Marker(start,label[..Math.Min(label.Length,256)],Math.Clamp(duration,0,Math.Max(0,Length-loc.Offset-loc.Local)))
            {Id=id??Guid.NewGuid()};
        if(current<0)marks.Add(new(source,mark));
        else marks[current]=new(source,mark);
        return SetBookmarks(marks.ToArray());
    }
    internal Movie RenameMark(Guid id,string name)
    {
        string label=name.Trim();
        if(label.Length==0)return this;
        return SetBookmarks(AllBookmarks().Select(m=>m.Mark.Id!=id?m:m with
            {Mark=m.Mark with{Label=label[..Math.Min(label.Length,256)]}}).ToArray());
    }
    internal Movie RemoveMarks(params Guid[] selection)
    {
        if(selection.Length==0)return SetBookmarks([]);
        var remove=selection.ToHashSet();
        return SetBookmarks(AllBookmarks().Where(m=>!remove.Contains(m.Mark.Id)).ToArray());
    }
}
