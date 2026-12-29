namespace DogSC.Windows;

/// A debounced recovery copy never replaces a user's project. A companion exclusive file
/// prevents reopening a draft from a second, still-running instance.
internal sealed class RecoveryDraft : IDisposable
{
    private readonly string root;
    private readonly object gate=new();
    private string? current;
    private FileStream? lease;
    private CancellationTokenSource? change;
    private Task queued=Task.CompletedTask;
    public RecoveryDraft(string directory)=>root=directory;
    internal Task WriteSoon(Movie film,string title,int delay=2000)
    {
        lock(gate)
        {
            change?.Cancel();
            var stop=change=new();
            string safe=new(title.Where(c=>!Path.GetInvalidFileNameChars().Contains(c)).Take(56).ToArray());
            return queued=Task.Run(async ()=>
            {
                try
                {
                    await Task.Delay(delay,stop.Token).ConfigureAwait(false);
                    string file;
                    lock(gate)
                    {
                        stop.Token.ThrowIfCancellationRequested();
                        Directory.CreateDirectory(root);
                        if(current==null)
                        {
                            string target=Path.Combine(root,$"{Guid.NewGuid():N}-{safe}"+ProjectFile.Extension);
                            lease=new FileStream(target+".edit",FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None);
                            current=target;
                        }
                        file=current;
                    }
                    await ProjectFile.SaveAsync(film,file,stop.Token).ConfigureAwait(false);
                    lock(gate)if(current!=file)TakeFiles.TryDelete(file);
                }
                catch(OperationCanceledException){}
                catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex);}
                finally
                {
                    lock(gate){if(change==stop)change=null;stop.Dispose();}
                }
            });
        }
    }
    internal IEnumerable<FileInfo> Pending()
    {
        try
        {
            if(!Directory.Exists(root))return [];
            return new DirectoryInfo(root).EnumerateFiles("*"+ProjectFile.Extension)
                .Where(f=>f.Name.Length>=34&&f.Name[32]=='-'&&Guid.TryParseExact(f.Name[..32],"N",out _)&&
                    !f.Attributes.HasFlag(FileAttributes.ReparsePoint)&&Available(f.FullName))
                .OrderByDescending(f=>f.LastWriteTimeUtc).Take(50).ToArray();
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){return [];}
    }
    private static bool Available(string file)
    {
        try
        {
            if(!File.Exists(file+".edit"))return true;
            using var check=File.Open(file+".edit",FileMode.Open,FileAccess.Read,FileShare.None);
            return true;
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){return false;}
    }
    internal void Discard()
    {
        lock(gate)
        {
            change?.Cancel();
            lease?.Dispose();lease=null;
            if(current!=null){TakeFiles.TryDelete(current);TakeFiles.TryDelete(current+".edit");}
            current=null;
        }
    }
    internal void Forget(string file)
    {
        if(Pending().Any(f=>string.Equals(f.FullName,file,StringComparison.OrdinalIgnoreCase)))
        {TakeFiles.TryDelete(file);TakeFiles.TryDelete(file+".edit");}
    }
    public void Dispose()
    {
        lock(gate)
        {
            change?.Cancel();
            lease?.Dispose();lease=null;
        }
    }
}
