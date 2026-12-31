using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;

namespace DogSC.Windows;

internal sealed partial class RemoteMedia
{
    internal static async Task<bool> Intact(LibraryAsset? item,CancellationToken ct)
    {
        if(item?.Remote is not {} info||info.Sha256 is not {Length:64}||!info.Sha256.All(char.IsAsciiHexDigit)||
            info.FileDigest is not {Length:64}||info.UrlId is not {Length:64}||!File.Exists(item.Path))return false;
        try
        {
            await using var stream=new FileStream(item.Path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,true);
            return stream.Length<=64*1024*1024&&
                Convert.ToHexString(await SHA256.HashDataAsync(stream,ct).ConfigureAwait(false))==info.FileDigest;
        }
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){return false;}
    }

    internal sealed record ImportResult(LibraryAsset Local,LibraryAsset Shared,double? Duration,bool Reused);
    internal async Task<ImportResult> Import(MediaRequest request,Movie movie,string folder,FavoriteStore store,
        Func<MediaRequest,bool> allow,Action verify,CancellationToken ct)
    {
        LibraryAsset? InBin(string? hash=null)=>movie.Library.FirstOrDefault(a=>a.Remote is {} source&&
            Clip.Audio(a.Path)==request.Sound&&(source.UrlId==request.Id||hash!=null&&source.Sha256==hash));
        var shared=store.Remote(request.Id,request.Sound);
        if(!await Intact(shared,ct))shared=null;
        var local=InBin(shared?.Remote?.Sha256);
        if(!await Intact(local,ct))local=null;
        double? seconds=null;
        bool reused=shared!=null||local!=null;
        verify();
        if(shared==null&&local==null)
        {
            if(!allow(request))throw new InvalidOperationException("已取消导入网络素材。");
            var scratch=Directory.CreateTempSubdirectory("dogsc-asset-");
            try
            {
                var file=await Task.Run(()=>Fetch(request,scratch.FullName,ct),ct);
                verify();
                seconds=file.Duration;
                var seen=store.Remote(request.Id,request.Sound,file.Source.Sha256);
                reused=await Intact(seen,ct);
                shared=await store.StoreRemote(new(file.Path,request.Name,Remote:file.Source),ct);
                local=InBin(file.Source.Sha256);
                if(!await Intact(local,ct))local=null;
            }
            finally{MediaTools.ClearScratch(scratch);}
        }
        verify();
        shared??=await store.StoreRemote(local!,ct);
        if(local==null)
        {
            Directory.CreateDirectory(folder);
            string path=Path.Combine(folder,"DogSC-"+shared.Remote!.FileDigest[..20]+Path.GetExtension(shared.Path));
            var item=shared with{Path=path};
            if(!await Intact(item,ct))
            {
                path=MediaCopy.Unique(folder,path);
                await MediaCopy.OneAsync(shared.Path,path,ct);
                item=item with{Path=path};
            }
            local=item;
        }
        if(request.Sound)seconds??=await MediaTools.Find().AudioDurationAsync(local.Path,ct);
        verify();
        return new(local,shared,seconds,reused);
    }
}

internal sealed partial class AssistantSession
{
    internal RemoteMedia Downloads {get;init;}=new();
    internal Func<MediaRequest,bool>? ConfirmImport {get;init;}
    private async Task<AgentChange> DownloadAsset(Movie film,string name,JsonElement args,CancellationToken ct)
    {
        var request=MediaRequest.From(args,name=="sound_download");
        string? project=host.ActiveProjectPath;
        string folder=project==null?Path.Combine(workspace,"媒体"):
            Path.Combine(Path.GetDirectoryName(project)!,Path.GetFileNameWithoutExtension(project)+".media","网络素材");
        void Check()
        {
            Verify(film,ct);
            if(host.ActiveProjectPath!=project)throw Stale();
        }
        bool Allow(MediaRequest item)
        {
            if(ConfirmImport!=null)return ConfirmImport(item);
            string type=item.Sound?"CC0 音效":"图片";
            return MessageBox.Show(host,$"允许助手下载这项{type}并放入素材箱？\n\n{item.Name}\n{item.Url.AbsoluteUri}\n\n来源页\n{item.Page.AbsoluteUri}"+
                (item.Sound?"\n\n请核对来源页对该音效的 CC0 授权。":""),
                "导入网络素材 · DogSC",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
        }
        var result=await Downloads.Import(request,film,folder,host.Archive,Allow,Check,ct);
        var local=result.Local;
        var next=film.Library.Any(e=>MediaIndex.Paths.Equals(e.Path,local.Path))?film:film with{Library=[..film.Library,local]};
        string path=Handle(local.Path),shared=Handle(result.Shared.Path);
        if(!CreatedFiles.Any(f=>f.Path==local.Path))CreatedFiles.Add(new(local.Path,local.Label));
        return new(next,result.Reused?"已复用素材 "+local.Label:"已导入 "+local.Label,[],
            Details:new{path,projectPath=path,sharedPath=shared,assetId=path,sourceURL=local.Remote!.SourceURL,
            licenseURL=local.Remote.LicenseURL,result.Duration,result.Reused,sha256=local.Remote.Sha256});
    }
}
