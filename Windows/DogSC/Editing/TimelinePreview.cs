using System.Windows.Media.Imaging;

namespace DogSC.Windows;

/// <summary>UI-thread controller. A request can be queued during playback. Only finished chunks
/// become visible. Both rendering and frame decoding run off the dispatcher thread.</summary>
internal sealed class TimelinePreview:IDisposable
{
    private sealed record Store(string Folder,RenderStorage.Stamp[] Files,PreviewPiece[] Available);
    private readonly List<PreviewPiece> pieces=[];
    private readonly Dictionary<int,Task<BitmapSource?>> decoded=[];
    private readonly List<(PreviewBand Range,PreviewPiece File)> blocks=[];
    private Movie? film;
    private string? path,folder;
    private RenderStorage.Stamp[]? stamps;
    private DirectoryInfo? scratch;
    private CancellationTokenSource? job,piece;
    private Task current=Task.CompletedTask;
    private bool suspended,disposed;
    private TaskCompletionSource? resume;
    internal event Action? Changed;
    internal event Action<string>? Failed;
    internal int Width {get;private set;}
    internal int Height {get;private set;}
    internal bool Busy=>job!=null&&Pending.Length>0;
    internal bool Held=>suspended;
    internal PreviewBand[] Ready {get;private set;}=[];
    internal PreviewBand[] Pending {get;private set;}=[];
    internal PreviewBand? Writing {get;private set;}
    internal Task Completion=>current;
    internal int PieceCount=>pieces.Count;

    internal static (int Width,int Height) Size(Movie film)
    {
        var (w,h)=RenderPlan.Canvas(film);
        var hd=RenderPlan.Canvas(film,1080);
        return w<=hd.Width||h<=hd.Height?(w,h):hd;
    }
    private static bool SameMovie(Movie first,Movie second)
    {
        if(first==second)return true;
        if(first.View!=second.View||first.Scenes.Length!=second.Scenes.Length||
            !first.Tracks.Hidden.SequenceEqual(second.Tracks.Hidden))return false;
        for(int i=0;i<first.Scenes.Length;i++)
        {
            var before=first.Scenes[i];var now=second.Scenes[i];
            if(before==now)continue;
            if(before.Source!=now.Source||before.Edit!=now.Edit with{Volume=before.Edit.Volume,Channels=before.Edit.Channels,VideoSound=before.Edit.VideoSound,Markers=before.Edit.Markers})return false;
        }
        return first.Items.Where(e=>!e.AudioOnly).SequenceEqual(second.Items.Where(e=>!e.AudioOnly));
    }
    internal void Attach(Movie next,string? file,bool force=false)
    {
        if(disposed)return;
        if(!force&&path==file&&film!=null&&SameMovie(film,next))return;
        Reset();film=next;path=file;
        (Width,Height)=Size(next);
        if(!next.HasHtml&&RenderStorage.Present(file))
            StartJob(null,[]);
    }
    private bool Fresh()
    {
        if(stamps==null||film==null)return true;
        try{return stamps.SequenceEqual(RenderStorage.Sources(film,false));}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){return false;}
    }
    internal void Validate()
    {
        if(film!=null&&(!Fresh()||pieces.Any(p=>!File.Exists(p.FileName))))Attach(film,path,true);
    }
    private Store Load(Movie source,string? file,string? local,int width,int height,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var files=RenderStorage.Sources(source,false);
        string dir=local??Path.Combine(RenderStorage.Home(file!),RenderStorage.Revision(source,files));
        var entries=new List<PreviewPiece>();
        if(Directory.Exists(dir))
        {
            int end=PreviewBand.Boundary(source.Length);
            foreach(string name in Directory.EnumerateFiles(dir,"*.preview"))
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var stored=PreviewPiece.Read(name,width,height,end);
                    if(stored.Visible.Length!=0)entries.Add(stored);
                }
                catch(Exception e)when(e is IOException or InvalidDataException or UnauthorizedAccessException){}
            }
        }
        return new(dir,files,entries.ToArray());
    }
    private void Publish(PreviewPiece? extra=null)
    {
        if(extra==null)
        {
            blocks.Clear();
            foreach(var entry in pieces)
                foreach(var range in entry.Visible)blocks.Add((range,entry));
            blocks.Sort((a,b)=>a.Range.First.CompareTo(b.Range.First));
            Ready=PreviewBand.Merge(blocks.Select(b=>b.Range));
        }
        else
        {
            int insert=blocks.FindLastIndex(b=>b.Range.First<extra.All.First)+1;
            blocks.Insert(insert,(extra.All,extra));
            Ready=PreviewBand.Merge([..Ready,extra.All]);
        }
        Pending=PreviewBand.Minus(Pending,Ready);
        Writing=null;Changed?.Invoke();
    }
    internal void Hold(bool hold)
    {
        if(hold==suspended)return;
        suspended=hold;
        if(hold)
        {
            resume=new(TaskCreationOptions.RunContinuationsAsynchronously);
            piece?.Cancel();
        }
        else
        {
            resume?.TrySetResult();
            resume=null;
        }
    }
    internal Task Begin(MediaTools tools,IEnumerable<SpanTime> ranges)
    {
        if(disposed||film==null)return Task.CompletedTask;
        Validate();
        var requested=PreviewBand.Frames(ranges,film.Length);
        var missing=PreviewBand.Minus(requested,Ready);
        if(missing.Length==0)return current;
        StartJob(tools,missing);return current;
    }
    private void StartJob(MediaTools? tools,PreviewBand[] ranges)
    {
        Cancel();
        var owner=job=new();
        Pending=ranges;Changed?.Invoke();
        current=Run(owner,tools,film!,path,ranges);
    }
    private async Task Run(CancellationTokenSource owner,MediaTools? tools,Movie source,string? file,PreviewBand[] ranges)
    {
        var token=owner.Token;
        try
        {
            if(folder==null)
            {
                if(tools==null)await Task.Delay(130,token);
                int w=Width,h=Height;
                string? local=file==null||source.HasHtml?(scratch??=Directory.CreateTempSubdirectory("dogsc-range-")).FullName:null;
                var loaded=await Task.Run(()=>Load(source,file,local,w,h,token),token);
                token.ThrowIfCancellationRequested();
                folder=loaded.Folder;stamps=loaded.Files;pieces.AddRange(loaded.Available);
                Publish();
            }
            if(tools==null)return;
            string store=folder;
            foreach(var unit in PreviewBand.Pieces(source,PreviewBand.Minus(ranges,Ready)))
            {
                while(true)
                {
                    token.ThrowIfCancellationRequested();
                    if(resume!=null){await resume.Task.WaitAsync(token);continue;}
                    int w=Width,h=Height;
                    using var step=piece=CancellationTokenSource.CreateLinkedTokenSource(token);
                    var progress=new Progress<int>(n=>
                    {
                        if(piece!=step||job!=owner)return;
                        Writing=new(unit.Band.First,unit.Band.First+n);Changed?.Invoke();
                    });
                    try
                    {
                        var ready=await Task.Run(()=>PreviewPiece.Render(store,source,tools,unit.Band,unit.Scene,
                            unit.Offset,w,h,((IProgress<int>)progress).Report,step.Token),step.Token);
                        if(job!=owner){TakeFiles.TryDelete(ready.FileName);return;}
                        if(!Fresh())
                        {
                            TakeFiles.TryDelete(ready.FileName);pieces.Clear();folder=null;stamps=null;decoded.Clear();Publish();
                            throw new IOException("源素材已变更，请重新开始预渲染。");
                        }
                        pieces.Add(ready);Publish(ready);break;
                    }
                    catch(Exception)when(step.IsCancellationRequested&&!token.IsCancellationRequested)
                    {Writing=null;Changed?.Invoke();}
                    finally{if(piece==step)piece=null;}
                }
            }
        }
        catch(Exception)when(token.IsCancellationRequested){}
        catch(Exception ex)
        {
            if(tools!=null)Failed?.Invoke("预渲染失败。"+ex.Message);
            else System.Diagnostics.Debug.WriteLine(ex);
        }
        finally
        {
            if(job==owner){job=null;Writing=null;Pending=[];Changed?.Invoke();}
            owner.Dispose();
        }
    }
    internal void Cancel()
    {
        var prior=job;job=null;prior?.Cancel();
        Writing=null;Pending=[];Changed?.Invoke();
    }
    internal void Clear(PreviewBand[] ranges)
    {
        Cancel();decoded.Clear();
        try
        {
            for(int i=pieces.Count-1;i>=0;i--)
                if(pieces[i].Clear(ranges) is {} retained)pieces[i]=retained;else pieces.RemoveAt(i);
        }
        catch(Exception ex){Failed?.Invoke("清除预渲染失败。"+ex.Message);}
        Publish();
    }
    internal void DropFrames()=>decoded.Clear();
    private PreviewPiece? At(int n)
    {
        int a=0,b=blocks.Count;
        while(a<b)
        {
            int mid=(a+b)/2;
            if(blocks[mid].Range.First<=n)a=mid+1;else b=mid;
        }
        while(a>0&&blocks[--a].Range.First>n-180)
            if(blocks[a].Range.Contains(n))return blocks[a].File;
        return null;
    }
    private static BitmapSource? Decode(PreviewPiece item,int n)
    {
        try{return item.Decode(n);}
        catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex);return null;}
    }
    // At most six decoded frames (about 48 MB at 1080p). Never wait for disk I/O from Tick.
    internal BitmapSource? Frame(double at)
    {
        if(Ready.Length==0)return null;
        int n=(int)Math.Floor(at*PreviewBand.Rate+1e-6);
        foreach(int k in decoded.Keys.Where(k=>k<n||k>=n+6).ToArray())decoded.Remove(k);
        for(int i=n;i<n+6;i++)
        {
            int read=i;
            if(!decoded.ContainsKey(read)&&At(read) is {} target)
                decoded[read]=Task.Run(()=>Decode(target,read));
        }
        return decoded.TryGetValue(n,out var frame)&&frame.IsCompletedSuccessfully?frame.Result:null;
    }
    internal void Reset()
    {
        Cancel();
        pieces.Clear();blocks.Clear();decoded.Clear();Ready=[];folder=null;film=null;path=null;stamps=null;
        if(scratch is {} dir)
        {
            scratch=null;
            _=current.ContinueWith(_=>MediaTools.ClearScratch(dir),TaskScheduler.Default);
        }
        Changed?.Invoke();
    }
    public void Dispose(){disposed=true;Reset();Hold(false);}
}
