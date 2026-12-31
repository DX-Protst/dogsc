namespace DogSC.Windows;

/// Copy just the files referenced by the Windows manifest. A project with no
/// dependencies on its original directory can be moved by copying the resulting folder.
internal static class MediaCopy
{
    internal static string Unique(string folder,string source)
    {
        string ext=Path.GetExtension(source),name=Path.GetFileNameWithoutExtension(source);
        name=name[..Math.Min(87,name.Length)];
        var path=Path.Combine(folder,name+ext);
        for(int n=2;File.Exists(path)||Directory.Exists(path);n++)path=Path.Combine(folder,$"{name} {n}{ext}");
        return path;
    }
    internal static Task OneAsync(string source,string target,CancellationToken ct)=>
        ProjectFile.WriteAtomicAsync(target,async file=>
        {
            await using var input=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read,131072,
                FileOptions.SequentialScan|FileOptions.Asynchronous);
            await input.CopyToAsync(file,131072,ct).ConfigureAwait(false);
        },false,ct);
    internal static Movie Map(Movie original,Func<string,string> map)
    {
        string? FileOf(string? file)=>file==null?null:map(file);
        Decoration Surface(Decoration decor)=>decor with {Picture=FileOf(decor.Picture)};
        var sources=new Dictionary<Footage,Footage>();
        Footage FootageOf(Footage old)
        {
            if(!sources.TryGetValue(old,out var next))
                sources[old]=next=old with {Video=old.Video with{Path=map(old.Video.Path)},Camera=FileOf(old.Camera),
                    Microphone=FileOf(old.Microphone),SystemAudio=FileOf(old.SystemAudio)};
            return next;
        }
        Scene Remap(Scene scene)
        {
            var next=FootageOf(scene.Source);
            var cut=scene.Edit with{VideoSound=scene.Edit.VideoSound?.Paths(map)};
            if(cut.Style is {} style)cut=cut with{Style=style with{Decor=Surface(style.Decor)}};
            if(cut.Motion is {} motion)cut=cut with{Motion=motion with{File=FileOf(motion.File),AttachedSound=FileOf(motion.AttachedSound)}};
            return new(next,cut);
        }
        return original with
        {
            Scenes=original.Scenes.Select(Remap).ToArray(),
            Sources=original.Sources.Select(slot=>slot with{Source=FootageOf(slot.Source)}).ToArray(),
            View=original.View with{Overlay=FileOf(original.View.Overlay),Decor=Surface(original.View.Decor)},
            Sound=original.Sound with{ExtraAudio=FileOf(original.Sound.ExtraAudio)},
            Library=original.Library.Select(a=>a with{Path=map(a.Path)}).ToArray(),
            Items=original.Items.Select(e=>e with{File=FileOf(e.File),AttachedSound=FileOf(e.AttachedSound),
                VideoSound=e.VideoSound?.Paths(map)}).ToArray()
        };
    }
    internal static async Task<Movie> CollectAsync(Movie original,string root,CancellationToken token,
        IProgress<(int Done,int Total)>? progress=null)
    {
        var map=new Dictionary<string,string>(MediaIndex.Paths);
        var originals=original.Files.Where(p=>!SolidFrame.IsBlack(p)&&Soundtrack.Reference(p)==null).ToArray();
        var copies=new List<string>();
        try
        {
            Directory.CreateDirectory(root);
            foreach(var path in originals)
            {
                token.ThrowIfCancellationRequested();
                string category=Clip.Audio(path)?"音频":Clip.Html(path)?"动效":Clip.Picture(path)?"图片":"视频";
                var folder=Directory.CreateDirectory(Path.Combine(root,category)).FullName;
                string target=Unique(folder,path);
                await OneAsync(path,target,token);
                map[path]=target;copies.Add(target);
                progress?.Report((copies.Count,originals.Length));
            }
            token.ThrowIfCancellationRequested();
            return Map(original,path=>map.GetValueOrDefault(path,path));
        }
        catch
        {
            foreach(string path in copies)TakeFiles.TryDelete(path);
            throw;
        }
    }
}
