using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;

namespace DogSC.Windows;

/// <summary>Optional local install. The release, archive size, digests, and extracted paths are
/// fixed here. No code from the downloaded archive is run as part of setup.</summary>
internal static class MediaEnginePackage
{
    // microsoft/winget-pkgs manifests/g/Gyan/FFmpeg/9.0.2/Gyan.FFmpeg.installer.yaml
    internal const string Version="9.0.2";
    private const string Prefix="ffmpeg-"+Version+"-full_build";
    internal const string FileName=Prefix+".zip";
    internal const string Url="https://github.com/GyanD/codexffmpeg/releases/download/"+Version+"/"+FileName;
    internal const string Sha256="759D0A9831C436A0EB331AD36F236C06CB04AAA0005DA46571F0E9D3D9206F6B";
    internal const long ArchiveLength=257736868;
    internal static string Root=>Path.Combine(Preferences.Root,"Tools");
    internal static string Target(string root)=>Path.Combine(root,Prefix+"-"+Sha256[..8]);
    private static readonly (string Name,long Size,string? Digest)[] Parts=[
        ("LICENSE",35147,null),("README.txt",45523,null),
        ("bin/ffmpeg.exe",227823104,"589E50B766D251AFDF181DD664D40BD94407E200B019989FD7468C7D118A28D0"),
        ("bin/ffprobe.exe",227621376,"02264DFA4F56BAAA31E443ECE8AA16D397F6B008200E7FD184D22B9009E75FD3")];

    private static async Task Fetch(string path,IProgress<RenderProgress>? progress,CancellationToken ct)
    {
        using var client=new HttpClient(new HttpClientHandler{UseCookies=false}){Timeout=TimeSpan.FromSeconds(60)};
        client.DefaultRequestHeaders.UserAgent.ParseAdd("DogSC-Windows/0.4.3");
        using var response=await client.GetAsync(Url,HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if(response.Content.Headers.ContentLength is {} length&&length!=ArchiveLength)throw new InvalidDataException("下载的文件大小不符。");
        using var stall=CancellationTokenSource.CreateLinkedTokenSource(ct);
        await using var body=await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var file=File.Open(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        var buffer=new byte[262144];
        long total=0;
        int last=-1;
        while(true)
        {
            stall.CancelAfter(TimeSpan.FromSeconds(45));
            int n=await body.ReadAsync(buffer,stall.Token).ConfigureAwait(false);
            if(n==0)break;
            total+=n;
            if(total>ArchiveLength)throw new InvalidDataException("下载的文件超出预期大小。");
            await file.WriteAsync(buffer.AsMemory(0,n),ct).ConfigureAwait(false);
            int current=(int)(total/1_000_000);
            if(current!=last)
                progress?.Report(new(.76*total/ArchiveLength,$"正在下载    {current} / {ArchiveLength/1_000_000} MB"));
            last=current;
        }
    }

    private static async Task Check(Stream stream,string expected,CancellationToken ct)
    {
        stream.Position=0;
        string actual=Convert.ToHexString(await SHA256.HashDataAsync(stream,ct).ConfigureAwait(false));
        if(actual!=expected)throw new InvalidDataException("文件校验未通过，请使用完整的 "+FileName+"。");
        stream.Position=0;
    }

    internal static async Task PrepareAsync(string? zip,string root,IProgress<RenderProgress>? progress,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        string target=Target(root);
        string scratch=Path.Combine(root,"prepare-"+Guid.NewGuid().ToString("N"));
        string temporary=Path.Combine(scratch,"download.zip");
        string stage=Path.Combine(scratch,"tools");
        Directory.CreateDirectory(stage);
        try
        {
            if(zip==null)
            {
                await Fetch(temporary,progress,ct).ConfigureAwait(false);
                zip=temporary;
            }
            progress?.Report(new(.77,"校验组件包"));
            await using var file=File.Open(zip,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(file.Length!=ArchiveLength)throw new InvalidDataException("请选择完整的 "+FileName+"，无需解压。");
            await Check(file,Sha256,ct).ConfigureAwait(false);
            using var archive=new ZipArchive(file,ZipArchiveMode.Read,true);
            int count=0;
            foreach(var (name,size,hash) in Parts)
            {
                ct.ThrowIfCancellationRequested();
                var entry=archive.GetEntry(Prefix+"/"+name);
                if(entry==null||entry.Length!=size)throw new InvalidDataException("组件包内容不完整。");
                string leaf=Path.GetFileName(name);
                progress?.Report(new(.8+.18*count++/Parts.Length,"正在准备 "+leaf));
                await using var input=entry.Open();
                await using var output=File.Open(Path.Combine(stage,leaf),FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None);
                await input.CopyToAsync(output,131072,ct).ConfigureAwait(false);
                if(hash!=null)await Check(output,hash,ct).ConfigureAwait(false);
            }
            ct.ThrowIfCancellationRequested();
            if(!Directory.Exists(target))Directory.Move(stage,target);
            else
            {
                if(File.GetAttributes(target).HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException("组件目录不是本地普通文件夹。");
                // Repair only the four known entries. Keep user supplied tools and PATH intact.
                foreach(var (name,_,_) in Parts)
                {
                    string leaf=Path.GetFileName(name);
                    File.Move(Path.Combine(stage,leaf),Path.Combine(target,leaf),true);
                }
            }
            progress?.Report(new(1,"已准备好"));
        }
        finally
        {
            TakeFiles.TryDelete(temporary);
            foreach(var (name,_,_) in Parts)TakeFiles.TryDelete(Path.Combine(stage,Path.GetFileName(name)));
            foreach(var dir in new[]{stage,scratch})
                try{if(Directory.Exists(dir))Directory.Delete(dir);}
                catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){}
        }
    }
}
