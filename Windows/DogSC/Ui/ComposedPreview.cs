using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SkiaSharp;

namespace DogSC.Windows;

/// <summary>Manual WPF players keep the demux/audio clock. Paused seeks and playback
/// pass their decoded pictures through the same canvas as the offline renderer.</summary>
internal sealed class ComposedPreview:IDisposable
{
    private sealed class Grab:IDisposable
    {
        private readonly RenderTargetBitmap target;
        private readonly DrawingVisual surface=new();
        private readonly PixelFrame pixels;
        private readonly Rect bounds;
        internal Grab(int w,int h)
        {
            target=new(w,h,96,96,PixelFormats.Pbgra32);
            pixels=new(w,h,false);
            bounds=new(0,0,w,h);
        }
        public SKImage From(MediaElement player)
        {
            var brush=new VisualBrush(player){Stretch=Stretch.Fill,AutoLayoutContent=false};
            using(var dc=surface.RenderOpen())dc.DrawRectangle(brush,null,bounds);
            return Read();
        }
        public SKImage From(MediaPlayer player)
        {
            using(var dc=surface.RenderOpen())dc.DrawVideo(player,bounds);
            return Read();
        }
        private SKImage Read()
        {
            target.Clear();target.Render(surface);
            target.CopyPixels(Int32Rect.Empty,pixels.Pixels,pixels.Info.BytesSize,pixels.Info.RowBytes);
            return pixels.Image();
        }
        public void Dispose()=>pixels.Dispose();
    }

    private sealed class OverlayPlayer:IDisposable
    {
        private readonly MediaPlayer player=new(){IsMuted=true,ScrubbingEnabled=true};
        private Grab? grab;
        private bool ready,playing;
        private readonly int limit;
        public SKImage? Image {get;private set;}
        public OverlayPlayer(string file,int size,Action changed)
        {
            limit=size;
            player.MediaOpened+=(_,_)=>{ready=true;changed();};
            player.Open(new(file));player.Play();player.Pause();
        }
        public SKImage? At(double t,double speed,bool run)
        {
            Image?.Dispose();Image=null;
            if(!ready||player.NaturalVideoWidth<=0||player.NaturalVideoHeight<=0||t<0||
                player.NaturalDuration.HasTimeSpan&&t>=player.NaturalDuration.TimeSpan.TotalSeconds)return null;
            if(grab==null)grab=NewGrab(player.NaturalVideoWidth,player.NaturalVideoHeight,limit);
            if(Math.Abs(player.Position.TotalSeconds-t)>(run?.1:.005))player.Position=TimeSpan.FromSeconds(t);
            player.SpeedRatio=speed;
            if(playing!=run){playing=run;if(run)player.Play();else player.Pause();}
            return Image=grab.From(player);
        }
        public void Dispose(){player.Close();grab?.Dispose();Image?.Dispose();}
    }

    private readonly Dictionary<Element,OverlayPlayer> media=[];
    private readonly Dictionary<Element,SKImage> html=[];
    private readonly Dictionary<Element,double> timeFor=[];
    private readonly HashSet<Element> fetching=[];
    private readonly CancellationTokenSource stop=new();
    private bool disposed;
    private async void LoadHtml(Element item,double t,bool run)
    {
        if(disposed||!fetching.Add(item))return;
        try
        {
            var snap=await MotionDocument.RenderAsync(item,t,Width,Height,false,stop.Token);
            if(disposed)return;
            if(html.Remove(item,out var previous))previous.Dispose();
            html[item]=SKImage.FromEncodedData(snap.Png);
            timeFor[item]=t;
            if(!run)changed();
        }
        catch(OperationCanceledException){}
        catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex);timeFor[item]=t;}
        finally{fetching.Remove(item);}
    }
    private readonly WriteableBitmap screen;
    private readonly FrameComposer composer;
    private readonly Grab? main;
    private Grab? pip;
    private readonly Action changed;
    public Movie Film {get;}
    public int Index {get;}
    public int Width=>composer.Width;
    public int Height=>composer.Height;
    public BitmapSource Image=>screen;
    internal void Present(byte[] frame)=>screen.WritePixels(new Int32Rect(0,0,Width,Height),frame,Width*4,0);
    public SceneCamera Motion=>composer.Motion;
    public IReadOnlyList<(int Index,SKRect Box)> CaptionBoxes=>composer.CaptionBoxes;
    public (int Index,SKRect Box)? HintBox=>composer.HintBox;
    internal Optics? MonitorEffects {set=>composer.MonitorEffects=value;}
    private static Grab NewGrab(int width,int height,int maximum)
    {
        double k=Math.Min(1,maximum/(double)Math.Max(width,height));
        return new(Math.Max(2,(int)Math.Round(width*k)),Math.Max(2,(int)Math.Round(height*k)));
    }
    public ComposedPreview(Movie film,int index,int w,int h,Action changed)
    {
        Film=film;Index=index;this.changed=changed;
        composer=new(film,index,w,h);
        screen=new(w,h,96,96,PixelFormats.Pbgra32,null);
        var src=film.Scenes[index].Source.Video;
        if(!src.IsPicture)main=NewGrab(src.Width,src.Height,(int)(Math.Max(w,h)*1.42));
    }

    public void Draw(PlayPosition loc,MediaElement player,MediaElement? camera,bool run)
    {
        double t=loc.Offset+loc.Local;
        foreach(var remove in media.Keys.Where(item=>!item.Active(t)).ToArray())
        {
            media[remove].Dispose();media.Remove(remove);
        }
        SKImage? Overlay(Element item)
        {
            if(item.Kind==ElementKind.Html)
            {
                if(!timeFor.TryGetValue(item,out double last)||Math.Abs(last-t)>.001)LoadHtml(item,t,run);
                return html.GetValueOrDefault(item);
            }
            if(item.Kind!=ElementKind.Video||item.File==null)return null;
            if(!media.TryGetValue(item,out var reader))
                media[item]=reader=new(item.File,Math.Max(Width,Height),changed);
            return reader.At(item.StillAt??item.SourceIn+(t-item.Start)*item.Speed,item.Speed,run&&item.StillAt==null);
        }
        using var frame=player.ActualWidth>0?main?.From(player):null;
        if(camera is {NaturalVideoWidth:>0,NaturalVideoHeight:>0})
            pip??=NewGrab(camera.NaturalVideoWidth,camera.NaturalVideoHeight,Math.Max(640,Width));
        using var cam=camera!=null?pip?.From(camera):null;
        screen.Lock();
        try
        {
            using var surface=SKSurface.Create(new SKImageInfo(Width,Height,SKColorType.Bgra8888,SKAlphaType.Premul),
                screen.BackBuffer,screen.BackBufferStride);
            composer.Draw(surface,loc.Local,frame,cam,Overlay);
            surface.Canvas.Flush();screen.AddDirtyRect(new(0,0,Width,Height));
        }
        finally{screen.Unlock();}
    }
    public void Dispose()
    {
        disposed=true;stop.Cancel();stop.Dispose();
        foreach(var image in html.Values)image.Dispose();html.Clear();
        composer.Dispose();main?.Dispose();pip?.Dispose();
        foreach(var reader in media.Values)reader.Dispose();
    }
}

public partial class MainWindow
{
    private ComposedPreview? layered;
    private int previewRequest;
    private CancellationTokenSource? frameRequest;
    internal int ExactFrameCount {get;private set;}
    private double virtualStart;
    internal bool VirtualFrame=>movie!=null&&(movie.Scenes[cursor.Index].Edit.FreezeAt!=null||
        movie.Scenes[cursor.Index].Source.Video.IsPicture);
    private void ClearComposite()
    {
        previewRequest++;frameRequest?.Cancel();
        layered?.Dispose();layered=null;
        Composed.Source=null;
        Composed.Visibility=Visibility.Collapsed;
    }
    private void PaintComposition()
    {
        if(movie==null||previewWidth<=0||previewHeight<=0||!ready||
            (previewEffects==null&&!FrameComposer.Required(movie,cursor.Index)))
        {
            if(layered!=null)ClearComposite();
            return;
        }
        var dpi=VisualTreeHelper.GetDpi(this);
        double limit=Prefs.SmoothPreview&&playing?780:1920;
        double density=Math.Min(dpi.DpiScaleX,limit/Math.Max(previewWidth,previewHeight));
        int w=RenderPlan.Even(previewWidth*density),h=RenderPlan.Even(previewHeight*density);
        try
        {
            var display=captionPreview??movie;
            if(layered==null||!ReferenceEquals(display,layered.Film)||layered.Index!=cursor.Index||layered.Width!=w||layered.Height!=h)
            {
                ClearComposite();
                layered=new(display,cursor.Index,w,h,QueuePausedPreview);
                Composed.Source=layered.Image;
                Composed.Visibility=Visibility.Visible;
                QueuePausedPreview();
            }
            layered.MonitorEffects=previewEffects;
            layered.Draw(cursor,Player,pipReady&&PipBorder.Visibility==Visibility.Visible?Pip:null,playing);
        }
        catch(Exception ex)
        {
            ClearComposite();Notify("无法预览叠加效果。"+ex.Message);
        }
    }

    private async void QueuePausedPreview()
    {
        if(playing||movie==null||!ready||previewEffects==null&&!FrameComposer.Required(movie,cursor.Index))return;
        frameRequest?.Cancel();
        int id=++previewRequest;
        using var request=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        frameRequest=request;
        try
        {
            await Task.Delay(60,request.Token);
            if(id!=previewRequest||playing||!ready||movie==null||layered==null)return;
            PaintComposition();
            if(layered==null||id!=previewRequest)return;
            var target=layered;
            var film=captionPreview??movie;var pos=cursor;var preview=previewEffects;
            var bytes=await Task.Run(()=>Tools.ExactAsync(film,pos,target.Width,target.Height,request.Token,preview),request.Token);
            if(id!=previewRequest||playing||!ready||layered!=target||cursor!=pos)return;
            target.Present(bytes);ExactFrameCount++;
        }
        catch(OperationCanceledException){}
        catch(Exception ex) when(!request.IsCancellationRequested){Notify("定位画面失败。"+ex.Message);}
        catch(Exception) when(request.IsCancellationRequested){}
        finally{if(frameRequest==request)frameRequest=null;}
    }
}
