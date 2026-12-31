namespace DogSC.Windows;

/// <summary>Half-open ranges on the editor's 60 Hz clock. A gap between picks must remain a gap.</summary>
internal readonly record struct PreviewBand(int First,int End)
{
    internal const int Rate=60;
    public int Count=>End-First;
    public bool Contains(int frame)=>frame>=First&&frame<End;
    internal static int Boundary(double t)=>(int)Math.Ceiling(Math.Clamp(t,0,86400)*Rate-1e-7);
    public static PreviewBand[] Frames(IEnumerable<SpanTime> bands,double duration)
    {
        int last=Boundary(duration);
        return Merge(bands.Where(s=>double.IsFinite(s.Start)&&double.IsFinite(s.End)&&s.End>0&&s.Start<duration&&s.End>s.Start)
            .Select(s=>new PreviewBand(Math.Min(last-1,Boundary(s.Start)),Math.Min(last,Math.Max(Boundary(s.Start)+1,Boundary(s.End))))));
    }
    internal static PreviewBand[] Merge(IEnumerable<PreviewBand> bands)
    {
        List<PreviewBand> merged=[];
        foreach(var band in bands.Where(s=>s.Count>0).OrderBy(s=>s.First))
        {
            if(merged.Count!=0&&merged[^1].End>=band.First)
                merged[^1]=new(merged[^1].First,Math.Max(band.End,merged[^1].End));
            else merged.Add(band);
        }
        return merged.ToArray();
    }
    internal static PreviewBand[] Minus(IEnumerable<PreviewBand> bands,IEnumerable<PreviewBand> holes)
    {
        var removed=Merge(holes);
        List<PreviewBand> missing=[];
        int h=0;
        foreach(var band in Merge(bands))
        {
            int start=band.First;
            while(h<removed.Length&&removed[h].End<=start)h++;
            for(int i=h;i<removed.Length&&removed[i].First<band.End;i++)
            {
                if(start<removed[i].First)missing.Add(new(start,removed[i].First));
                start=Math.Max(start,removed[i].End);
            }
            if(start<band.End)missing.Add(new(start,band.End));
        }
        return missing.ToArray();
    }

    internal static IEnumerable<(PreviewBand Band,int Scene,double Offset)> Pieces(Movie movie,PreviewBand[] missing)
    {
        int index=0;
        double offset=0;
        foreach(var band in missing)
        {
            for(int first=band.First;first<band.End;)
            {
                while(index+1<movie.Scenes.Length&&Boundary(offset+movie.Scenes[index].Length)<=first)
                    offset+=movie.Scenes[index++].Length;
                var scene=movie.Scenes[index];
                int end=Math.Min(band.End,Math.Min(first+Rate*3,Boundary(offset+scene.Length)));
                if(scene.Edit.Motion!=null||movie.ActiveElements(first/(double)Rate,end/(double)Rate).Any(e=>e.Kind==ElementKind.Html))
                    end=Math.Min(end,first+Rate/2);
                end=Math.Max(first+1,end);
                yield return(new(first,end),index,offset);
                first=end;
            }
        }
    }
}
