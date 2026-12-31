namespace DogSC.Windows;

internal sealed partial record Movie
{
    internal double? MissingAt(int index)
    {
        if(index<=0||index>=Scenes.Length||!Tracks.CanEdit(Lane.Picture))return null;
        var a=Scenes[index-1];var b=Scenes[index];var c=a.Edit;var d=b.Edit;
        if(a.Source!=b.Source||c.BookmarkSource!=d.BookmarkSource||c.Out>d.In+.00001||
            c.Speed!=d.Speed||c.Style!=d.Style||c.Volume!=d.Volume||c.VideoSound!=d.VideoSound||c.Channels!=d.Channels||c.FreezeAt!=d.FreezeAt||
            c.SuppressClicks!=d.SuppressClicks||c.DisableAutomatic!=d.DisableAutomatic||c.Motion!=d.Motion)return null;
        return Math.Max(0,(d.In-c.Out)/c.Speed);
    }
    internal Movie JoinAt(int index)
    {
        if(MissingAt(index) is not double gap)throw new InvalidOperationException("只能合并原素材、顺序、速度和外观一致的相邻分段。");
        var a=Scenes[index-1];var c=a.Edit;var d=Scenes[index].Edit;
        IEnumerable<HintBlock> hints=c.HintBlocks;
        if(gap>0&&a.Source.Input!=null)
            hints=hints.Concat(a.Source.Input.Groups(a.Source.Video.Duration).Where(h=>h.End>c.Out&&h.Start<d.In)
                .Select(h=>h with {Start=Math.Max(h.Start,c.Out),End=Math.Min(h.End,d.In)}));
        var edit=c with {Out=d.Out,Markers=[..c.Markers,..d.Markers],Captions=[..c.Captions,..d.Captions],
            Added=[..c.Added,..d.Added],HintBlocks=[..hints,..d.HintBlocks]};
        return WithScenes([..Scenes[..(index-1)],a with{Edit=edit},..Scenes[(index+1)..]]) with
            {Items=gap>0?InsertItems(Items,Start(index),gap).ToArray():Items};
    }

    // Test the moving edge against the original neighbour's midpoint.
    // A short adjacent clip must not disappear behind a large lifted clip.
    internal int ReorderIndex(int index,double draftStart)
    {
        var start=Start(index);var length=Scenes[index].Length;
        int to=index;
        if(draftStart>start)
        {
            for(double edge=start+length;to+1<Scenes.Length;)
            {
                double next=Scenes[to+1].Length;
                if(draftStart+length<edge+next*.5)break;
                edge+=next;to++;
            }
        }
        else
        {
            for(double edge=start;to>0;)
            {
                double previous=Scenes[to-1].Length;
                if(draftStart>edge-previous*.5)break;
                edge-=previous;to--;
            }
        }
        return to;
    }
}
