using System.Security.Cryptography;
using System.Text.Json;

namespace DogSC.Windows;

/// <summary>Local project-scoped files. The .dogscwin document never supplies a cache filename.
/// Changing the renderer invalidates old files, including after a software update.</summary>
internal static class RenderStorage
{
    internal const long GB=1_000_000_000;
    internal static string Root {get;set;}=Path.Combine(Preferences.Root,"RenderCache");
    internal static int LimitGB {get;set;}
    internal static long Limit=>(LimitGB is >=1 and <=65536?LimitGB:32)*GB;
    internal static readonly int[] Presets=[0,1,2,4,8,16,32,64,128,256];
    internal sealed record Stamp(string Path,long Length,long Ticks);
    internal sealed record Stats(long Current,long Other,long Free);
    private static readonly object gate=new();

    internal static string Code<T>(T value)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
    internal static string Home(string file)=>Path.Combine(Root,Code(Path.GetFullPath(file).ToUpperInvariant()));
    internal static bool Present(string? project)=>project!=null&&Directory.Exists(Home(project));
    internal static Stamp[] Sources(Movie film,bool sound)
    {
        var images=film.Scenes.SelectMany(s=>new[]{s.Source.Video.Path,s.Source.Camera,s.Edit.Motion?.File,s.Edit.Style?.Decor.Picture})
            .Concat([film.View.Decor.Picture,film.View.Overlay]).Concat(film.Items.Where(e=>!e.AudioOnly).Select(e=>e.File)).OfType<string>();
        return (sound?film.Files:images).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)
            .Select(name=>new FileInfo(name)).Select(f=>new Stamp(f.FullName,f.Length,f.LastWriteTimeUtc.Ticks)).ToArray();
    }
    internal static string Revision(Movie film,Stamp[] stamps,ExportOptions? output=null)
    {
        bool sound=output!=null;
        var sources=film.Scenes.Select(s=>s.Source).Distinct().ToArray();
        var clips=film.Scenes.Select(s=>new{Index=Array.IndexOf(sources,s.Source),Cut=s.Edit with
            {Markers=[],BookmarkSource=default,PresetId=null,Channels=sound?s.Edit.Channels:new(),VideoSound=sound?s.Edit.VideoSound:null,Volume=sound?s.Edit.Volume:1}});
        var items=film.Items.Where(e=>sound||!e.AudioOnly).Select(e=>sound?e:e with{Sound=false,Muted=false,Audio=new(),VideoSound=null});
        return Code(new{Build=typeof(Movie).Module.ModuleVersionId,stamps,sources,clips,items,film.View,
            Tracks=film.Tracks.Hidden.Where(l=>sound||l is not (Lane.Music or Lane.Audio or Lane.Narration)).Order(),
            Mix=sound?film.Sound:null,output});
    }
    internal static long Free=>new DriveInfo(Path.GetPathRoot(Path.GetFullPath(Root))!).AvailableFreeSpace;
    // Restrict cleanup to files created by the two renderers. Do not follow junctions or
    // symbolic links, even inside the dedicated LocalAppData directory.
    private static FileInfo[] Entries()
    {
        if(!Directory.Exists(Root))return [];
        return new DirectoryInfo(Root).EnumerateFiles("*",new EnumerationOptions{RecurseSubdirectories=true,
                MaxRecursionDepth=2,AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=true})
            .Where(f=>f.Exists&&(f.Extension is ".preview" or ".delivery" or ".profile"||
                f.Extension==".partial"&&f.LastWriteTimeUtc<DateTime.UtcNow.AddDays(-1))).ToArray();
    }
    internal static Stats Usage(string? project)
    {
        var home=project==null?null:Home(project)+Path.DirectorySeparatorChar;
        long current=0,other=0;
        lock(gate)
            foreach(var file in Entries())
                if(home!=null&&file.FullName.StartsWith(home,StringComparison.OrdinalIgnoreCase))current+=file.Length;
                else other+=file.Length;
        return new(current,other,Free);
    }
    internal static void Clear(string? project=null)
    {
        string? home=project==null?null:Home(project)+Path.DirectorySeparatorChar;
        lock(gate)
            foreach(var file in Entries())
                if(home==null||file.FullName.StartsWith(home,StringComparison.OrdinalIgnoreCase))TakeFiles.TryDelete(file.FullName);
    }
    internal static void ClearOthers(string? project)
    {
        string? home=project==null?null:Home(project)+Path.DirectorySeparatorChar;
        lock(gate)
            foreach(var file in Entries())
                if(home==null||!file.FullName.StartsWith(home,StringComparison.OrdinalIgnoreCase))TakeFiles.TryDelete(file.FullName);
    }
    internal static void Reserve(long bytes,string? protect=null)
    {
        lock(gate)
        {
            var files=Entries();
            long need=Math.Max(files.Sum(f=>f.Length)+bytes-Limit,bytes==0?0:bytes+536870912-Free);
            if(need<=0)return;
            foreach(var file in files.OrderBy(f=>f.LastWriteTimeUtc))
            {
                if(protect!=null&&file.FullName.StartsWith(protect+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))continue;
                long cost=file.Length;
                TakeFiles.TryDelete(file.FullName);
                if(!File.Exists(file.FullName))need-=cost;
                if(need<=0)return;
            }
            throw new IOException("预渲染空间不足，请清理缓存或释放磁盘空间。");
        }
    }
}
