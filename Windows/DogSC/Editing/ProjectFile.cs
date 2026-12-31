using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace DogSC.Windows;

/// <summary>Portable JSON manifest: unique source assets plus edits in source time. Raw media stays untouched.</summary>
internal static partial class ProjectFile
{
    public const string Extension = ".dogscwin";
    public const string Picker = "DogSC Windows 工程|*.dogscwin";
    private const int MaxBytes = 64 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }, MaxDepth = 16
    };
    private sealed record Media(string Video, ClickPoint[] Clicks, string? SystemAudio, string? Microphone,
        string? Camera, double CameraOffset,InputTrack? Input=null);
    private sealed record Segment(int Media, Cut Edit);
    private sealed record RecordingInfo(Guid Id,int Media,string Label,bool Imported,Guid? OriginalId);
    private sealed record Manifest(int Version, Media[] Sources, Segment[] Clips, Layout View, Mix Sound,
        Element[]? Items=null,TrackState? Tracks=null,LibraryAsset[]? Library=null,string? Name=null,ExportOptions? Output=null,
        SourceMark[]? Bookmarks=null,MediaFolder[]? Folders=null,RecordingInfo[]? Recordings=null,ShotMemory? LastEffects=null,
        Dictionary<string,byte[]>? TitleImages=null);

    public static Task SaveAsync(Movie movie, string path, CancellationToken ct = default, bool replace = true)
    {
        path = Path.GetFullPath(path);
        if (!string.Equals(Path.GetExtension(path), Extension, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("工程扩展名应为 .dogscwin。");
        if (movie.Files.Contains(path, StringComparer.OrdinalIgnoreCase))
            throw new IOException("工程不能覆盖素材。");
        string folder = Path.GetDirectoryName(path)!;
        string? Relative(string? file) => file == null ? null : Soundtrack.Reference(file)??SolidFrame.Reference(file)??Path.GetRelativePath(folder,file);
        ValidateComposition(movie);
        Cut RelativeCut(Cut cut)=>cut with
        {
            VideoSound=cut.VideoSound?.Paths(p=>Relative(p)!),
            Style=cut.Style is {} style?style with {Decor=style.Decor with {Picture=Relative(style.Decor.Picture)}}:null,
            Motion=cut.Motion is {} item?item with {File=Relative(item.File),AttachedSound=Relative(item.AttachedSound)}:null
        };
        var recordings=movie.RecordingSources();
        var sources=movie.Scenes.Select(s=>s.Source).Concat(recordings.Select(s=>s.Source)).Distinct().ToArray();
        if(sources.Length>Movie.MaxScenes)throw new InvalidOperationException("工程里的素材超过 2000 项。");
        var titles=new Dictionary<string,byte[]>();
        Element PortableItem(Element item)
        {
            if(item.Kind==ElementKind.Title&&item.Title.Fitted&&item.Title.Plate is {} plate)
                titles.TryAdd(plate.Id,plate.Bytes);
            else if(item.Title.ArtworkId!=null)item=item with{Title=item.Title.Editable};
            return item with {File=Relative(item.File),AttachedSound=Relative(item.AttachedSound),VideoSound=item.VideoSound?.Paths(p=>Relative(p)!)};
        }
        var manifest = new Manifest(1, sources.Select(source => new Media(Relative(source.Video.Path)!,
                source.Clicks, Relative(source.SystemAudio), Relative(source.Microphone), Relative(source.Camera),
                source.CameraOffset,source.Input)).ToArray(),
            movie.Scenes.Select(s => new Segment(Array.IndexOf(sources,s.Source),RelativeCut(s.Edit with {Markers=[]}))).ToArray(),
            movie.View with { Overlay = Relative(movie.View.Overlay),Decor=movie.View.Decor with {Picture=Relative(movie.View.Decor.Picture)} },
            movie.Sound with { ExtraAudio = Relative(movie.Sound.ExtraAudio) },
            movie.Items.Select(PortableItem).ToArray(),movie.Tracks with{Locked=[]},
            movie.Library.Select(a=>a with {Path=Relative(a.Path)!}).ToArray(),movie.Name,movie.Output,movie.AllBookmarks(),movie.Folders,
            recordings.Select(r=>new RecordingInfo(r.Id,Array.IndexOf(sources,r.Source),r.Label,r.Imported,r.OriginalId)).ToArray(),
            movie.LastEffects,titles.Count>0?titles:null);
        return WriteAtomicAsync(path, async stream =>
        {
            await JsonSerializer.SerializeAsync(stream,manifest,Json,ct).ConfigureAwait(false);
            if (stream.Length > MaxBytes) throw new InvalidDataException("工程超过 64 MiB，无法保存。");
        }, replace, ct);
    }

    public static async Task WriteAtomicAsync(string path, Func<FileStream, Task> write, bool replace, CancellationToken token)
    {
        string tmp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, $".writing-{Guid.NewGuid():N}");
        try
        {
            await using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                65536, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await write(stream).ConfigureAwait(false);
                await stream.FlushAsync(token).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            File.Move(tmp, path, replace);
        }
        finally { TakeFiles.TryDelete(tmp); }
    }

    public static async Task<Movie> OpenAsync(string path, MediaTools tools, CancellationToken token = default,
        Func<string,string?>? relink = null,bool recordingsOnly=false)
    {
        string parent = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Manifest data;
        await using (var input = File.OpenRead(path))
        {
            if (input.Length > MaxBytes) throw new InvalidDataException("工程超过 64 MiB。");
            data = await JsonSerializer.DeserializeAsync<Manifest>(input,Json,token)
                ?? throw new InvalidDataException("空工程。");
        }
        if (data.Version != 1 || data.View == null || data.Sound == null || data.Sources == null ||
            data.Clips == null || data.Clips.Length is < 1 or > Movie.MaxScenes ||
            data.Sources.Length is < 1 or > Movie.MaxScenes)
            throw new InvalidDataException("工程格式无效或版本不受支持。");
        if(recordingsOnly)
        {
            // A missing sticker, background or music bed must not prevent importing the recording.
            var entries=data.Recordings??[];
            if(entries.Any(r=>r==null||r.Media<0||r.Media>=data.Sources.Length||r.Id==Guid.Empty||
                r.Label==null||r.Label.Length>1024)||entries.Length>Movie.MaxScenes)
                throw new InvalidDataException("录制素材信息无效。");
            if(entries.Length==0)
            {
                var candidates=data.Clips.Where(s=>s?.Edit!=null&&s.Media>=0&&s.Media<data.Sources.Length&&
                    s.Edit.Motion==null&&s.Edit.FreezeAt==null&&data.Sources[s.Media]?.Video is {} path&&!Clip.Picture(path))
                    .DistinctBy(s=>s.Media).ToArray();
                var withInput=candidates.Where(s=>data.Sources[s.Media] is { } source&&
                    (source.Clicks?.Length>0||source.Input!=null||source.Microphone!=null||source.Camera!=null||source.SystemAudio!=null)).ToArray();
                entries=(withInput.Length!=0?withInput:candidates.Take(1)).Select(s=>new RecordingInfo(
                    s.Edit.BookmarkSource,s.Media,Path.GetFileNameWithoutExtension(data.Sources[s.Media].Video),false,null)).ToArray();
            }
            if(entries.Length==0)throw new InvalidOperationException("所选工程中没有录制。");
            var sources=entries.Select(s=>data.Sources[s.Media]).ToArray();
            var paths=sources.Select(s=>s?.Video).OfType<string>().ToHashSet(MediaIndex.Paths);
            var marks=data.Bookmarks??data.Clips.Where(s=>s?.Edit?.Markers!=null).SelectMany(s=>
                s.Edit.Markers.Select(m=>new SourceMark(s.Edit.BookmarkSource,m))).DistinctBy(m=>m.Mark.Id).ToArray();
            data=data with
            {
                View=new(),Sound=new(),Clips=[],Items=[],Tracks=null,Sources=sources,Bookmarks=marks,Folders=[],
                Recordings=entries.Select((r,i)=>r with{Media=i}).ToArray(),
                Library=(data.Library??[]).Where(a=>a!=null&&paths.Contains(a.Path)).Select(a=>a with{Folder=null}).ToArray()
            };
        }
        ValidateOptions(data.View, data.Sound);
        var missing = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        string? Resolve(string? item, bool audio = false,bool html=false)
        {
            if (item == null) return null;
            if(audio&&Soundtrack.Resolve(item) is {} bundled)return bundled;
            if(!audio&&!html&&SolidFrame.Resolve(item) is {} frame)return frame;
            if (item.Length is < 1 or > 32767 || item.Contains('\0') ||
                item.StartsWith('\\') || item.StartsWith('/') || item.Contains("://", StringComparison.Ordinal))
                throw new InvalidDataException("工程应引用本机素材。");
            string file = Path.GetFullPath(item, parent);
            ValidateMedia(file, audio,html);
            if (!File.Exists(file))
            {
                if (missing.TryGetValue(file,out var previous)) return previous;
                var replacement = relink?.Invoke(file);
                if (replacement == null || !File.Exists(replacement))
                    throw new FileNotFoundException($"工程素材缺失。请恢复到原位置或重新关联。\n{file}");
                ValidateMedia(replacement,audio,html);
                missing.Add(file,replacement);
                file = replacement;
            }
            return file;
        }
        string AudioFile(string path)
        {
            string value=Resolve(path,Clip.Audio(path))!;
            if(Clip.Picture(value))throw new InvalidDataException("图片不能作为视频的声音轨道。");
            return value;
        }
        var assets = new List<Footage>();
        foreach (var src in data.Sources)
        {
            token.ThrowIfCancellationRequested();
            if (src == null || src.Video == null || src.Clicks == null || src.Clicks.Length > 100000 ||
                !double.IsFinite(src.CameraOffset) || Math.Abs(src.CameraOffset) > 120)
                throw new InvalidDataException("素材参数无效。");
            var clip = await tools.ProbeAsync(Resolve(src.Video)!);
            var clicks = src.Clicks.Where(c => ValidClick(c) && c.Time < clip.Duration).ToArray();
            assets.Add(new(clip, clicks, Resolve(src.SystemAudio, true), Resolve(src.Microphone,true),
                Resolve(src.Camera),src.CameraOffset,src.Input));
        }
        var scenes = new List<Scene>();
        foreach (var segment in data.Clips)
        {
            if (segment?.Edit == null || segment.Media < 0 || segment.Media >= assets.Count)
                throw new InvalidDataException("片段缺少素材。");
            var media = assets[segment.Media];
            var cut = segment.Edit with{VideoSound=segment.Edit.VideoSound?.Paths(AudioFile)};
            if(cut.Motion is {} motion)
            {
                if(motion.Kind!=ElementKind.Html||!SolidFrame.IsBlack(media.Video.Path))
                    throw new InvalidDataException("主轨动效引用无效。");
                cut=cut with{Motion=motion with {File=Resolve(motion.File,false,true),AttachedSound=Resolve(motion.AttachedSound,true)}};
            }
            if(cut.Markers?.Any(m=>m.Id==Guid.Empty)==true)
                cut=cut with{Markers=cut.Markers.Select(m=>m.Id==Guid.Empty?m with{Id=Guid.NewGuid()}:m).ToArray()};
            if(cut.Style is {} style)
            {
                ValidateOptions(style.Apply(data.View),data.Sound);
                cut=cut with {Style=style with {Decor=style.Decor with {Picture=Resolve(style.Decor.Picture)}}};
            }
            if (cut.In < 0 || cut.FreezeAt<0 || cut.FreezeAt>media.Video.Duration+.001 ||
                cut.Out > (cut.FreezeAt!=null||media.Video.IsPicture?86400:media.Video.Duration) + .001 || cut.Out - cut.In < .0001 ||
                cut.Speed is < .25 or > 4 || cut.Volume is < 0 or > 2 ||
                cut.HintBlocks ==null || cut.HintBlocks.Any(h=>!Enum.IsDefined(h.Kind)||h.End<=h.Start||h.Start<0||h.End>media.Video.Duration+.005)||
                cut.Added == null || cut.Markers == null || cut.Captions == null ||
                cut.Added.Any(c => !ValidClick(c)) || cut.Markers.Any(m => !SourceMark.Valid(m) || !cut.Contains(m.Time)) ||
                cut.Captions.Any(s => string.IsNullOrWhiteSpace(s.Text) || s.Text.Length > 8192 ||
                    s.Start < cut.In-.001 || s.End > cut.Out+.001 || s.End <= s.Start))
                throw new InvalidDataException("片段参数或时长无效，请检查素材是否已更换。");
            scenes.Add(new(media,cut));
        }
        if(data.Bookmarks is { } annotations&&(annotations.Length>100000||
            annotations.Any(e=>e.Source==Guid.Empty||!SourceMark.Valid(e.Mark))||
            annotations.DistinctBy(b=>b.Mark.Id).Count()!=annotations.Length))
            throw new InvalidDataException("录制标记参数无效。");
        if(data.Items?.Any(e=>e==null)==true||data.Library?.Any(a=>a?.Path==null)==true)
            throw new InvalidDataException("无效的叠加素材。");
        var slots=data.Recordings??[];
        if(slots.Length>Movie.MaxScenes||slots.Any(r=>r==null||r.Media<0||r.Media>=assets.Count||r.Id==Guid.Empty||
            r.Label==null||r.Label.Length>1024)||slots.DistinctBy(r=>r.Id).Count()!=slots.Length)
            throw new InvalidDataException("录制素材信息无效。");
        var movie=new Movie(scenes.ToArray(),data.View with {Overlay = Resolve(data.View.Overlay),
                Decor=data.View.Decor with {Picture=Resolve(data.View.Decor.Picture)}},
            data.Sound with {ExtraAudio = Resolve(data.Sound.ExtraAudio, true)})
        {
            Items=(data.Items??[]).Select(e=>e with
                {File=e.Origin!=null&&e.File!=null?AudioFile(e.File):Resolve(e.File,e.AudioOnly,e.Kind==ElementKind.Html),
                    AttachedSound=Resolve(e.AttachedSound,true),VideoSound=e.VideoSound?.Paths(AudioFile)}).ToArray(),
            Library=(data.Library??[]).Select(a=>a with {Path=Resolve(a.Path,Clip.Audio(a.Path),Clip.Html(a.Path))!}).ToArray(),
            Tracks=data.Tracks==null?new([],[]):data.Tracks with{Locked=[]},Name=data.Name??"",Output=data.Output is {Valid:true}?data.Output:null,
            Bookmarks=data.Bookmarks??[],Folders=data.Folders??[],LastEffects=data.LastEffects??new(),
            Sources=slots.Select(s=>new RecordingSlot(s.Id,assets[s.Media],s.Label,s.Imported,s.OriginalId)).ToArray()
        };
        if(recordingsOnly)movie=movie with{Scenes=movie.Sources.Select(s=>s.Materialize()).ToArray()};
        if(!recordingsOnly)
        {
            var plates=new Dictionary<(string Id,TitleStyle Style),TitleStyle>();
            for(int i=0;i<movie.Items.Length;i++)
            {
                var item=movie.Items[i];
                if(item is not {Kind:ElementKind.Title,Title.ArtworkId:{} id})continue;
                if(!plates.TryGetValue((id,item.Title),out var restored))
                {
                    if(id.Length!=64||data.TitleImages==null||!data.TitleImages.TryGetValue(id,out var png)||png==null)
                        throw new InvalidDataException("工程缺少标题图片。");
                    restored=TitlePlate.Restore(item.Title,png);
                    plates[(id,item.Title)]=restored;
                }
                movie.Items[i]=item with{Title=restored};
            }
        }
        ValidateComposition(movie);
        foreach(var template in movie.Scenes.Select(s=>s.Edit.Motion).OfType<Element>()
            .Concat(movie.Items.Where(e=>e.Kind==ElementKind.Html)).Select(e=>e.File!)
            .Distinct(StringComparer.OrdinalIgnoreCase))
            await MotionDocument.ReadAsync(template,token);
        return movie;
    }

    private static bool ValidClick(ClickPoint c) => c.Time >= 0 && c.X is >= 0 and <= 1 && c.Y is >= 0 and <= 1;

    public static void ValidateMedia(string file, bool audio,bool html=false)
    {
        var extension = Path.GetExtension(file).ToLowerInvariant();
        bool supported = html?Clip.Html(file):audio ? Clip.Audio(file)
            : Clip.Picture(file)|| extension is ".mp4" or ".mov" or ".m4v" or ".mkv" or ".webm" or ".avi";
        if (!supported || !Path.IsPathFullyQualified(file) || file.StartsWith('\\') ||
            file.StartsWith('/') || file.AsSpan(2).IndexOf(':') >= 0)
            throw new InvalidDataException("仅支持本机视频或音频素材。");
    }

    public static void ValidateOptions(Layout view, Mix sound)
    {
        ValidateLook(view);
        var pointer=view.Pointer;
        var hints=view.Hints;
        if(pointer==null||hints==null || pointer.Size is <.25 or >6 || pointer.Idle is <.2 or >8 ||
            pointer.Swing is <0 or >4 || pointer.ClickOpacity is <.05 or >1 || pointer.ClickScale is <.4 or >3 ||
            pointer.Blur is <0 or >1 || !Enum.IsDefined(pointer.Style) || !Enum.IsDefined(pointer.Motion) ||
            !Enum.IsDefined(pointer.Effect) || !Regex.IsMatch(pointer.Tint??"",@"\A[0-9a-fA-F]{6}\z") ||
            hints.Size is <.5 or >1.6 || hints.Background is <0 or >1 || hints.Opacity is <0 or >1)
            throw new InvalidDataException("光标或按键设置无效。");
        if (view.Zoom is < 1 or > 4 || view.CameraWidth is < .1 or > .8 || !Enum.IsDefined(view.CameraCorner) ||
            view.CaptionSize is < .015 or > .16 || view.Inset is < 0 or > .25 ||
            !Regex.IsMatch(view.Background ?? "", @"\A[0-9a-fA-F]{6}\z") ||
            !Regex.IsMatch(view.CaptionColor ?? "", @"\A[0-9a-fA-F]{6}\z") ||
            sound.Fx==null||!sound.Fx.Valid||sound.SystemVolume is < 0 or > 2 || sound.MicVolume is < 0 or > 2 ||
            sound.ExtraVolume is < 0 or > 2 || sound.ExtraStart is < 0 or > 86400 || Math.Abs(sound.MicDelay) > 5)
            throw new InvalidDataException("工程画面或声音设置无效。");
    }
}
