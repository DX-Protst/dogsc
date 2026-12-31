using System.Security.Cryptography;
using System.Text.Json;

namespace DogSC.Windows;

/// <summary>Saved projects can reuse checked exports across restarts. Reuse requires the same
/// project graph, output profile and local file timestamps. We never read a cache chosen by a project.</summary>
internal sealed class ExportCache : IDisposable
{
    private readonly object gate=new();
    private sealed record Snapshot(Movie Movie,ExportOptions Options,RenderStorage.Stamp[] Stamps);
    private sealed record Prepared(string Path,Snapshot Identity,RenderResult Result);
    private sealed record Seal(long Length,string Digest,RenderResult Result);
    private string? project;
    private CancellationTokenSource? worker;
    private Prepared? ready;
    private Task running=Task.CompletedTask;
    private double fraction;
    private bool disposed;
    private Snapshot? current;
    private Snapshot? failed;
    private readonly HashSet<string> files=[];
    private readonly string folder=Path.Combine(Path.GetTempPath(),"DogSC-export-"+Guid.NewGuid().ToString("N"));

    public double Progress {get{lock(gate)return fraction;}}
    public bool Active {get{lock(gate)return worker!=null;}}
    public long Bytes {get{lock(gate)return ready!=null&&File.Exists(ready.Path)?new FileInfo(ready.Path).Length:0;}}
    private static RenderStorage.Stamp[] ReadFiles(Movie film)=>RenderStorage.Sources(film,true);
    internal void Connect(string? file)
    {
        lock(gate)
        {
            if(file==project)return;
            Reset();project=file;
        }
    }
    private static async Task<string> Digest(string file,CancellationToken ct)
    {
        await using var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete,131072,true);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream,ct).ConfigureAwait(false));
    }
    private static async Task<Prepared?> RestoreAsync(string file,Snapshot entry,CancellationToken ct)
    {
        try
        {
            string profile=Path.ChangeExtension(file,".profile");
            if(!File.Exists(file)||!File.Exists(profile)||new FileInfo(profile).Length>4096)return null;
            var seal=JsonSerializer.Deserialize<Seal>(await File.ReadAllTextAsync(profile,ct).ConfigureAwait(false));
            if(seal==null||seal.Length!=new FileInfo(file).Length||await Digest(file,ct).ConfigureAwait(false)!=seal.Digest)return null;
            return new(file,entry,seal.Result);
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException){return null;}
    }
    private static async Task<Prepared> StoreAsync(string file,string prepared,Snapshot entry,RenderResult result,CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var seal=new Seal(new FileInfo(prepared).Length,await Digest(prepared,ct).ConfigureAwait(false),result);
        var stage=file+Guid.NewGuid().ToString("N")+".partial";
        var meta=stage+".partial";
        try
        {
            RenderStorage.Reserve(seal.Length+4096);
            await File.WriteAllTextAsync(meta,JsonSerializer.Serialize(seal),ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            File.Move(prepared,stage);
            ct.ThrowIfCancellationRequested();
            File.Move(stage,file,true);
            File.Move(meta,Path.ChangeExtension(file,".profile"),true);
            return new(file,entry,result);
        }
        finally{TakeFiles.TryDelete(stage);TakeFiles.TryDelete(meta);}
    }
    private static bool Match(Snapshot? slot,Movie film,ExportOptions options)=>slot!=null&&slot.Options==options&&
        (ReferenceEquals(slot.Movie,film)||slot.Movie==film with{Name=slot.Movie.Name,Output=slot.Movie.Output});
    private static bool Fresh(Snapshot snapshot)
    {
        try{return ReadFiles(snapshot.Movie).SequenceEqual(snapshot.Stamps);}
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){return false;}
    }
    public bool PreparedFor(Movie film,ExportOptions options)
    {
        lock(gate)return ready!=null&&Match(ready.Identity,film,options)&&File.Exists(ready.Path)&&Fresh(ready.Identity);
    }
    public void Interrupt()
    {
        lock(gate)worker?.Cancel();
    }
    public Task PauseAsync()
    {
        lock(gate){worker?.Cancel();return running;}
    }
    public void Reset()
    {
        lock(gate)
        {
            worker?.Cancel();
            failed=null;ready=null;fraction=0;
            foreach(string file in files.ToArray())
            {
                TakeFiles.TryDelete(file);
                if(!File.Exists(file))files.Remove(file);
            }
        }
    }
    public Task PrepareAsync(Movie film,ExportOptions options,MediaTools tools,bool lookupOnly=false)
    {
        lock(gate)
        {
            if(disposed||film.Length<10||options.Format==FormatKind.Audio||film.HasHtml||lookupOnly&&!RenderStorage.Present(project))
                return Task.CompletedTask;
            if(worker!=null)
            {
                if(!Match(current,film,options))worker.Cancel();
                return running;
            }
            if(PreparedFor(film,options)||Match(failed,film,options))return Task.CompletedTask;
            Reset();
            var entry=new Snapshot(film,options,ReadFiles(film));
            var owner=project;
            current=entry;
            var stop=worker=new CancellationTokenSource();
            var path=Path.Combine(folder,Guid.NewGuid().ToString("N")+".mp4");
            files.Add(path);
            return running=Task.Run(async ()=>
            {
                try
                {
                    string? persistent=owner==null?null:Path.Combine(RenderStorage.Home(owner),
                        RenderStorage.Revision(film,entry.Stamps,options)+".delivery");
                    if(persistent!=null&&await RestoreAsync(persistent,entry,stop.Token).ConfigureAwait(false) is {} match)
                    {
                        lock(gate)
                        {
                            if(!stop.IsCancellationRequested&&!disposed&&Fresh(entry))
                            {ready=match;fraction=1;}
                        }
                        return;
                    }
                    if(lookupOnly)return;
                    Directory.CreateDirectory(folder);
                    var space=new DriveInfo(Path.GetPathRoot(folder)!);
                    var size=EstimateBytes(RenderPlan.Create(film,options),options,film.HasAudio);
                    if(space.AvailableFreeSpace<Math.Max(536870912L,3*size))throw new IOException("缓存空间不足。");
                    if(persistent!=null&&size>RenderStorage.Limit)throw new IOException("已超出预渲染缓存上限。");
                    var progress=new Progress<RenderProgress>(step=>{lock(gate)if(worker==stop)fraction=step.Fraction;});
                    var result=await tools.RenderAsync(film,options,path,progress,stop.Token).ConfigureAwait(false);
                    stop.Token.ThrowIfCancellationRequested();
                    if(!Fresh(entry))return;
                    var prepared=persistent==null?new Prepared(path,entry,result):
                        await StoreAsync(persistent,path,entry,result,stop.Token).ConfigureAwait(false);
                    lock(gate)
                    {
                        if(!stop.IsCancellationRequested&&!disposed&&Fresh(entry))
                        {ready=prepared;fraction=1;}
                    }
                }
                catch(OperationCanceledException){}
                catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex);lock(gate)if(!lookupOnly&&!stop.IsCancellationRequested)failed=entry;}
                finally
                {
                    lock(gate)
                    {
                        worker=null;current=null;stop.Dispose();
                        if(ready==null)fraction=0;
                        if(ready?.Path!=path){TakeFiles.TryDelete(path);files.Remove(path);}
                        if(disposed)RemoveFolder();
                    }
                }
            });
        }
    }

    internal async Task<RenderResult?> CopyAsync(Movie film,ExportOptions options,string file,CancellationToken token)
    {
        FileStream input;
        Prepared chosen;
        lock(gate)
        {
            if(!PreparedFor(film,options))return null;
            chosen=ready!;
            try{input=new FileStream(chosen.Path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete,131072,true);}
            catch(IOException){return null;}
        }
        await using(input)
        {
            await using var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072,true);
            await input.CopyToAsync(output,token).ConfigureAwait(false);
            await output.FlushAsync(token).ConfigureAwait(false);
        }
        return chosen.Result with {Encoder=chosen.Result.Encoder+" · 已复用预渲染"};
    }
    private void RemoveFolder()
    {
        try{if(Directory.Exists(folder))Directory.Delete(folder);}
        catch(Exception e)when(e is UnauthorizedAccessException or IOException){}
    }
    public void Dispose()
    {
        lock(gate){disposed=true;Reset();if(worker==null)RemoveFolder();}
    }
    // Same pixel-count anchors, codec weights and quality levels as ExportEncodingPolicy.swift.
    internal static long EstimateBytes(RenderPlan plan,ExportOptions options,bool audio)
    {
        double bits=audio?192000:0;
        if(options.Format!=FormatKind.Audio)
        {
            (int Count,double Value)[] refs=[(0,0),(1280*720,plan.Fps==60?7.5:5),
                (1920*1080,plan.Fps==60?12:8),(2560*1440,plan.Fps==60?24:16),(3840*2160,plan.Fps==60?55:40)];
            int pixels=plan.Width*plan.Height;
            int high=Array.FindIndex(refs,p=>p.Count>=pixels);
            var a=high<0?refs[0]:refs[high-1];var b=high<0?refs[^1]:refs[high];
            var rate=a.Value+(b.Value-a.Value)*(pixels-a.Count)/(b.Count-a.Count);
            double quality=options.Quality>=23?.6:options.Quality<=14?1.5:1;
            bits+=Math.Max(250000,rate*1_000_000*quality*(options.Format==FormatKind.Hevc?.75:1));
        }
        return (long)Math.Round(bits*plan.Duration/8);
    }
    public static string Size(long bytes)=>bytes>=1_000_000_000?$"{bytes/1e9:0.0} GB":
        bytes>1_000_000?$"{bytes/1e6:0.0} MB":$"{bytes/1e3:0} KB";
}
