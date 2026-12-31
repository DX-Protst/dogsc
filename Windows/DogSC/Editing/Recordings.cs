namespace DogSC.Windows;

/// A recording can exist in the bin without a placement. Its clock and attached
/// input/audio are retained when the last use is removed from the picture lane.
internal sealed record RecordingSlot(Guid Id,Footage Source,string Label,bool Imported=false,Guid? OriginalId=null)
{
    internal Scene Materialize()
    {
        var scene=Scene.Full(Source);
        return scene with{Edit=scene.Edit with{BookmarkSource=Id}};
    }
}

internal sealed partial record Movie
{
    internal RecordingSlot[] Sources {get;init;}=[];
    internal RecordingSlot[] RecordingSources(bool fallback=false)
    {
        var all=Sources.ToList();
        var ids=Sources.Select(s=>s.Id).ToHashSet();
        foreach(var s in Scenes)
        {
            var f=s.Source;
            if(s.Edit.FreezeAt!=null||f.Video.IsPicture||ids.Contains(s.Edit.BookmarkSource)||
                all.Any(other=>other.Source.Video.Path==f.Video.Path))continue;
            if(f.Input==null&&!f.HasSeparateAudio&&f.Clicks.Length==0&&f.Camera==null)continue;
            all.Add(new(s.Edit.BookmarkSource,f,MediaLabel(f.Video.Path)??Path.GetFileNameWithoutExtension(f.Video.Path)));
            ids.Add(s.Edit.BookmarkSource);
        }
        if(fallback&&all.Count==0&&Scenes.FirstOrDefault(s=>s.Edit.FreezeAt==null&&!s.Source.Video.IsPicture) is {} first)
            all.Add(new(first.Edit.BookmarkSource,first.Source,MediaLabel(first.Source.Video.Path)??Path.GetFileNameWithoutExtension(first.Source.Video.Path)));
        return all.ToArray();
    }
    internal Movie WithRecordingSources()
    {
        if(Sources.Length>0)return this;
        return this with{Sources=Scenes.Where(s=>!s.Source.Video.IsPicture&&s.Edit.FreezeAt==null)
            .DistinctBy(s=>s.Source.Video.Path,MediaIndex.Paths)
            .Select(s=>new RecordingSlot(s.Edit.BookmarkSource,s.Source,Path.GetFileNameWithoutExtension(s.Source.Video.Path))).ToArray()};
    }
    internal Movie ImportRecordings(Movie input,string name,bool includeOthers)
    {
        var sources=RecordingSources().ToList();
        var marks=AllBookmarks().ToList();
        var original=input.RecordingSources(true);
        var selected=original.Where(s=>!s.Imported||includeOthers).ToList();
        if(selected.Count==0&&original.Length>0)selected.Add(original[0]);
        var media=Media;
        foreach(var slot in selected)
        {
            Guid originalId=slot.OriginalId??slot.Id;
            if(sources.Any(s=>s.Id==originalId||s.OriginalId==originalId||MediaIndex.Paths.Equals(s.Source.Video.Path,slot.Source.Video.Path)))continue;
            Guid id=Guid.NewGuid();
            var label=input.MediaLabel(slot.Source.Video.Path)??(selected.Count==1?name:slot.Label);
            sources.Add(new(id,slot.Source,label,true,originalId));
            media=media.Label(new(slot.Source.Video.Path),label);
            marks.AddRange(input.AllBookmarks().Where(m=>m.Source==slot.Id).Select(m=>new SourceMark(id,m.Mark with{Id=Guid.NewGuid()})));
        }
        return this with{Sources=sources.ToArray(),Bookmarks=marks.ToArray(),Library=media.Items};
    }
    internal Movie RecordingCopy(bool includeOthers)
    {
        var sources=RecordingSources(true);
        var selected=sources.Where(s=>includeOthers||!s.Imported).ToArray();
        if(selected.Length==0&&sources.Length>0)selected=[sources[0]];
        if(selected.Length==0)throw new InvalidOperationException("此工程不包含可导入的录制。");
        var ids=selected.Select(s=>s.Id).ToHashSet();
        return new(selected.Select(s=>s.Materialize()).ToArray(),new(),new())
        {
            Name=Name,Bookmarks=AllBookmarks().Where(b=>ids.Contains(b.Source)).ToArray(),
            Sources=selected,Library=selected.Select(s=>new LibraryAsset(s.Source.Video.Path,MediaLabel(s.Source.Video.Path)??""))
                .Where(a=>a.Label.Length!=0).ToArray()
        };
    }
}
