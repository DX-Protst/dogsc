using System.Text.Json;

namespace DogSC.Windows;

/// Local folder IDs never imply a disk path. The same organizer works on Windows
/// project metadata and on the separate cross-project favorites catalog.
internal sealed record MediaFolder(Guid Id,string Name);
internal sealed record MediaIndex(MediaFolder[] Folders,LibraryAsset[] Items)
{
    internal static readonly MediaIndex Empty=new([],[]);
    internal static readonly StringComparer Paths=StringComparer.OrdinalIgnoreCase;
    internal void Validate()
    {
        if(Folders==null||Items==null||Folders.Length>10000||Items.Length>10000||
            Folders.Any(f=>f==null||f.Id==Guid.Empty||string.IsNullOrWhiteSpace(f.Name)||f.Name.Length>160))
            throw new InvalidDataException("素材文件夹无效。");
        var ids=Folders.Select(f=>f.Id).ToHashSet();
        if(ids.Count!=Folders.Length||Items.Any(a=>a==null||string.IsNullOrWhiteSpace(a.Path)||
            a.Label==null||a.Label.Length>1024||a.Folder is {} id&&!ids.Contains(id)))
            throw new InvalidDataException("素材信息或所属文件夹有误。");
        foreach(var asset in Items)asset.Remote?.Validate(asset.Path);
    }
    internal MediaIndex AddGroup(out Guid id,string? label=null)
    {
        id=Guid.NewGuid();
        string name=string.IsNullOrWhiteSpace(label)?"未命名文件夹":label.Trim();
        string baseName=name;
        for(int n=2;Folders.Any(f=>f.Name==name);n++)name=baseName+" "+n;
        return this with {Folders=[new(id,name),..Folders]};
    }
    internal MediaIndex Rename(Guid id,string name)
    {
        if(string.IsNullOrWhiteSpace(name)||name.Trim().Length>160)return this;
        return this with{Folders=Folders.Select(f=>f.Id==id?f with{Name=name.Trim()}:f).ToArray()};
    }
    internal MediaIndex Dissolve(Guid id)=>new(Folders.Where(f=>f.Id!=id).ToArray(),
        Items.Select(a=>a.Folder==id?a with{Folder=null}:a).ToArray());
    internal MediaIndex File(IEnumerable<LibraryAsset> files,Guid? destination)
    {
        if(destination!=null&&!Folders.Any(f=>f.Id==destination))throw new InvalidOperationException("目标文件夹不存在。");
        var contents=Items.DistinctBy(x=>x.Path,Paths).ToDictionary(a=>a.Path,Paths);
        foreach(var file in files)contents[file.Path]=contents.GetValueOrDefault(file.Path,file) with{Folder=destination};
        return this with{Items=contents.Values.ToArray()};
    }
    internal MediaIndex Label(LibraryAsset file,string title)
    {
        title=title.Trim();
        if(title.Length is 0 or >256)return this;
        var old=Array.FindIndex(Items,a=>Paths.Equals(file.Path,a.Path));
        if(old<0)return this with{Items=[..Items,file with{Label=title}]};
        var entries=Items.ToArray();
        entries[old]=entries[old] with{Label=title};
        return this with{Items=entries};
    }
    internal MediaIndex Remove(IEnumerable<string> paths)
    {
        var gone=paths.ToHashSet(Paths);
        return this with{Items=Items.Where(a=>!gone.Contains(a.Path)).ToArray()};
    }
    internal MediaIndex Merge(MediaIndex secondary)
    {
        var map=secondary.Folders.ToDictionary(f=>f.Id,_=>Guid.NewGuid());
        var groups=secondary.Folders.Select(f=>f with{Id=map[f.Id]});
        var members=secondary.Items.Select(a=>a.Folder is {} id?a with{Folder=map[id]}:a);
        return new([..Folders,..groups],Items.Concat(members).DistinctBy(a=>a.Path,Paths).ToArray());
    }
}

internal sealed class FavoriteStore
{
    private sealed record Saved(MediaFolder[] Folders,Entry[] Files);
    private sealed record Entry(string Relative,string Origin,string Name,Guid? Group,bool Starred,MediaSourceInfo? Remote=null);
    private readonly string root,index;
    private Saved catalog=new([],[]);
    private readonly SemaphoreSlim gate=new(1);
    internal MediaIndex Media {get;private set;}=MediaIndex.Empty;
    internal string DirectoryName=>root;
    private static bool Equal(string a,string b)=>MediaIndex.Paths.Equals(a,b);
    private string Expand(string relative)
    {
        if(string.IsNullOrEmpty(relative)||Path.IsPathRooted(relative)||relative.Contains(':'))
            throw new InvalidDataException("素材库条目必须位于素材库文件夹中。");
        string path=Path.GetFullPath(relative,root);
        if(!path.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("素材库路径越界。");
        ProjectFile.ValidateMedia(path,Clip.Audio(path),Clip.Html(path));
        return path;
    }
    internal FavoriteStore(string directory)
    {
        root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        if(root.StartsWith('\\')||root.Length<=3)throw new InvalidOperationException("请选择本地文件夹作为素材库。");
        index=Path.Combine(root,"DogSC.library.json");
        Read();
    }
    private void Read()
    {
        if(!File.Exists(index))return;
        if(new FileInfo(index).Length>16*1024*1024)throw new InvalidDataException("素材库索引过大。");
        var saved=JsonSerializer.Deserialize<Saved>(File.ReadAllText(index));
        if(saved?.Files==null||saved.Folders==null||saved.Files.Length>30000||
            saved.Files.Any(e=>e==null||e.Origin==null||string.IsNullOrEmpty(e.Relative)||e.Name==null))
            throw new InvalidDataException("素材库索引损坏。请重新选择素材库文件夹。");
        Publish(saved);
    }
    private MediaIndex ToMedia(Saved data)
    {
        var items=data.Files.Where(e=>e.Starred).Select(e=>new LibraryAsset(Expand(e.Relative),e.Name,Folder:e.Group,Remote:e.Remote)).ToArray();
        var value=new MediaIndex(data.Folders,items);
        value.Validate();
        return value;
    }
    private void Publish(Saved data)
    {
        var next=ToMedia(data);
        foreach(var e in data.Files)
        {
            var path=Expand(e.Relative);
            if(!e.Starred)e.Remote?.Validate(path);
        }
        catalog=data;Media=next;
    }
    private async Task CommitAsync(Saved proposed,CancellationToken ct)
    {
        _=ToMedia(proposed);
        await ProjectFile.WriteAtomicAsync(index,(stream)=>JsonSerializer.SerializeAsync(stream,proposed,cancellationToken:ct),true,ct);
        Publish(proposed);
    }
    private FileStream Lock()
    {
        Directory.CreateDirectory(root);
        var file=File.Open(Path.Combine(root,".DogSC.library.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        try{Read();return file;}
        catch{file.Dispose();throw;}
    }
    private Entry? Find(string path)=>Array.Find(catalog.Files,e=>Equal(e.Origin,path)||Equal(Expand(e.Relative),path));
    internal bool Contains(string file)=>Find(file) is {Starred:true} stored&&File.Exists(Expand(stored.Relative));
    internal string? Origin(string file)=>Find(file)?.Origin;
    internal async Task<string> KeepAsync(string file,string name,Guid? group,CancellationToken ct)
    {
        var original=Path.GetFullPath(file);
        ProjectFile.ValidateMedia(original,Clip.Audio(original),Clip.Html(original));
        await gate.WaitAsync(ct);
        string? added=null;
        try
        {
            using var lease=Lock();
            var found=Find(original);
            if(found is {Starred:true}&&File.Exists(Expand(found.Relative)))return Expand(found.Relative);
            string copy;
            if(found!=null&&File.Exists(Expand(found.Relative)))copy=Expand(found.Relative);
            else if(original.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))copy=original;
            else
            {
                string category=Clip.Audio(original)?"音频":Clip.Html(original)?"动效":Clip.Picture(original)?"图片":"视频";
                var parent=Directory.CreateDirectory(Path.Combine(root,category)).FullName;
                copy=MediaCopy.Unique(parent,original);
                await MediaCopy.OneAsync(original,copy,ct);added=copy;
            }
            var replacement=new Entry(Path.GetRelativePath(root,copy),found?.Origin??original,name,group,true,found?.Remote);
            await CommitAsync(catalog with{Files=[replacement,..catalog.Files.Where(e=>e!=found)]},ct);
            return copy;
        }
        catch{if(added!=null)TakeFiles.TryDelete(added);throw;}
        finally{gate.Release();}
    }
    internal LibraryAsset? Remote(string id,bool sound,string? hash=null)
    {
        var found=catalog.Files.FirstOrDefault(e=>e.Remote is {} source&&(source.UrlId==id||hash!=null&&source.Sha256==hash)&&
            sound==Clip.Audio(e.Relative)&&File.Exists(Expand(e.Relative)));
        return found==null?null:new(Expand(found.Relative),found.Name,Remote:found.Remote);
    }
    internal async Task<LibraryAsset> StoreRemote(LibraryAsset input,CancellationToken ct)
    {
        var info=input.Remote??throw new InvalidDataException("素材缺少来源。");
        info.Validate(input.Path);
        await gate.WaitAsync(ct);
        string? added=null;
        try
        {
            using var lease=Lock();
            bool sound=Clip.Audio(input.Path);
            var prior=Remote(info.UrlId,sound,info.Sha256);
            if(prior!=null&&await RemoteMedia.Intact(prior,ct))return prior;
            string folder=Directory.CreateDirectory(Path.Combine(root,sound?"音频":"图片")).FullName;
            string copy=MediaCopy.Unique(folder,"DogSC-"+info.Sha256[..12]+Path.GetExtension(input.Path));
            await MediaCopy.OneAsync(input.Path,copy,ct);
            added=copy;
            var entry=new Entry(Path.GetRelativePath(root,copy),copy,input.Label,null,false,info);
            await CommitAsync(catalog with{Files=[entry,..catalog.Files]},ct);
            return input with{Path=copy};
        }
        catch{if(added!=null)TakeFiles.TryDelete(added);throw;}
        finally{gate.Release();}
    }
    // Unstarring retains copies because another project may already depend on one.
    internal async Task EditAsync(Func<MediaIndex,MediaIndex> change,CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            using var lease=Lock();
            var proposed=change(Media);
            proposed.Validate();
            var items=proposed.Items.ToDictionary(e=>e.Path,MediaIndex.Paths);
            var entries=catalog.Files.Select(e=>items.TryGetValue(Expand(e.Relative),out var updated)?
                e with{Group=updated.Folder,Name=updated.Label,Starred=true}:e with{Starred=false,Group=null}).ToArray();
            await CommitAsync(new(proposed.Folders,entries),ct);
        }
        finally{gate.Release();}
    }
}
