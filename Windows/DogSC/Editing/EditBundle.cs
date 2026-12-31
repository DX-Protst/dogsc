namespace DogSC.Windows;

/// A timeline clipboard keeps picture slices in display order and unattached objects on the
/// same relative clock. The clipboard is immutable and survives a rejected cut and duplication.
internal sealed record EditBundle(Scene[] Scenes,Element[] Elements,Subtitle[] Captions,HintBlock[] Hints,double Start,double End)
{
    internal static EditBundle Capture(Movie film,IReadOnlyList<Pick> picks)
    {
        var rows=picks.Select(p=>(Target:p,When:MainWindow.TimingOf(film,p))).Where(p=>p.When.HasValue)
            .Select(p=>(p.Target,Span:p.When!.Value)).OrderBy(p=>p.Span.Start).ToArray();
        if(rows.Length==0)throw new InvalidOperationException("请先选中片段。");
        var scenes=rows.Where(p=>p.Target.Kind==SelectKind.Scene).Select(p=>film.Scenes[p.Target.Index]).ToArray();
        var sceneSet=rows.Where(p=>p.Target.Kind==SelectKind.Scene).Select(p=>p.Target.Index).ToHashSet();
        var items=new List<Element>();var captions=new List<Subtitle>();var hints=new List<HintBlock>();
        var cues=film.Subtitles();
        foreach(var (p,span) in rows)
        {
            if(p.Kind==SelectKind.Key&&!sceneSet.Contains(p.Scene))
                hints.Add(film.Scenes[p.Scene].Edit.HintBlocks[p.Index] with{Start=span.Start,End=span.End});
            if(p.Kind==SelectKind.Caption&&!sceneSet.Contains(film.Locate(span.Start).Index))captions.Add(cues[p.Index]);
            if(p.Kind==SelectKind.Automatic&&sceneSet.Contains(p.Scene))continue;
            if(MainWindow.SelectionItem(film,p) is {} item)items.Add(item);
            if(p.Kind==SelectKind.Camera&&!sceneSet.Contains(p.Index))
            {
                var source=film.Scenes[p.Index];
                string? camera=film.View.Overlay??source.Source.Camera;
                if(camera==null)continue;
                double width=film.StyleAt(p.Index).CameraWidth;
                items.Add(new(ElementKind.Video,span.Start,span.End,new(.965-width,.965-width,width,width))
                    {File=camera,SourceIn=film.View.Overlay!=null?span.Start:Math.Max(0,source.Edit.In-source.Source.CameraOffset),
                        Name="摄像头",Sound=false,Speed=source.Edit.Speed,Layer=2});
            }
        }
        return new(scenes,items.ToArray(),captions.ToArray(),hints.ToArray(),rows[0].Span.Start,rows.Max(p=>p.Span.End));
    }
    internal Movie Insert(Movie film,double at)
    {
        at=Math.Clamp(at,0,film.Length);
        var copies=new AudioCopies();
        var target=Scenes.Length>0?film.Insert(at,Scenes.Select(copies.Copy).ToArray()):film;
        double delta=at-Start;
        foreach(var item in Elements)
        {
            var changed=copies.Copy(item).Shift(delta);
            if(changed.Start>=target.Length-.001)continue;
            if(changed.End>target.Length)changed=changed with{End=target.Length};
            if(changed.Lane is Lane.Title or Lane.Overlay)
            {
                while(target.Items.Any(e=>e.Lane==changed.Lane&&e.Layer==changed.Layer&&e.Start<changed.End&&e.End>changed.Start))
                    changed=changed with{Layer=changed.Layer+1};
            }
            target=target.Add(changed);
        }
        if(Captions.Length>0)
        {
            var lines=Captions.Select(c=>c with{Start=c.Start+delta,End=Math.Min(target.Length,c.End+delta)}).Where(c=>c.End>c.Start);
            target=target.WithSubtitles(target.Subtitles().Concat(lines));
        }
        foreach(var h in Hints)
        {
            double start=h.Start+delta,end=h.End+delta;
            if(start>=target.Length-.001)continue;
            var pos=target.Locate(start);
            var cut=target.Scenes[pos.Index].Edit;
            if(cut.FreezeAt!=null)continue;
            var hint=h with{Start=pos.Source,End=cut.ToSource(end-pos.Offset)};
            if(hint.End<=hint.Start)continue;
            target=target.Update(pos.Index,cut with{HintBlocks=cut.HintBlocks.Append(hint).OrderBy(k=>k.Start).ToArray()});
        }
        return target;
    }
}
