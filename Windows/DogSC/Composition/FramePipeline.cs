using System.Diagnostics;
using System.Runtime.InteropServices;
using SkiaSharp;
using static DogSC.Windows.MediaTools;

namespace DogSC.Windows;

/// <summary>BGRA memory shared directly between a local decoder, Skia and the encoder pipe.</summary>
internal sealed class PixelFrame:IDisposable
{
    private GCHandle pin;
    public byte[] Bytes {get;}
    public SKImageInfo Info {get;}
    internal IntPtr Pixels=>pin.AddrOfPinnedObject();
    public PixelFrame(int width,int height,bool opaque=true)
    {
        if(width<=0||height<=0||(long)width*height>64_000_000)
            throw new InvalidDataException("视频帧尺寸无效。");
        Info=new(width,height,SKColorType.Bgra8888,opaque?SKAlphaType.Opaque:SKAlphaType.Premul);
        Bytes=GC.AllocateUninitializedArray<byte>(Info.BytesSize,pinned:true);
        pin=GCHandle.Alloc(Bytes,GCHandleType.Pinned);
    }
    public SKSurface Surface()=>SKSurface.Create(Info,Pixels,Info.RowBytes);
    public SKImage Image()=>SKImage.FromPixels(Info,Pixels,Info.RowBytes);
    public void Dispose(){if(pin.IsAllocated)pin.Free();}
}

internal sealed class VideoReader:IDisposable
{
    private readonly Process process;
    private readonly Task<string> error;
    private readonly CancellationTokenRegistration abort;
    private readonly PixelFrame frame;
    private readonly bool required;
    private bool consumed,ended;
    public SKImage? Image {get;private set;}
    public VideoReader(string ffmpeg,Clip video,double start,double speed,int fps,int count,
        CancellationToken ct,bool required=false,int limit=8192)
    {
        this.required=required;
        double k=Math.Min(1,limit/(double)Math.Max(video.Width,video.Height));
        int w=RenderPlan.Even(video.Width*k),h=RenderPlan.Even(video.Height*k);
        var info=new ProcessStartInfo(ffmpeg)
        {
            RedirectStandardError=true,RedirectStandardOutput=true,CreateNoWindow=true,UseShellExecute=false
        };
        string scale=w==video.Width&&h==video.Height?"":$",scale={w}:{h}:flags=bicubic";
        string pad=required?",tpad=stop_mode=clone:stop_duration=1":"";
        double duration=count*speed/fps+.25;
        foreach(string arg in new[] {"-v","error","-nostdin","-protocol_whitelist","file",
            "-ss",Number(Math.Max(0,start)),"-t",Number(duration),"-threads","4","-i",video.Path,"-an","-sn","-dn",
            "-vf",$"crop={video.Width}:{video.Height}:0:0,setpts=(PTS-STARTPTS)/{Number(speed)}{pad},fps={fps}:start_time=0:round=near,trim=end_frame={count}{scale},setsar=1",
            "-pix_fmt","bgra","-threads","2","-f","rawvideo","pipe:1"})info.ArgumentList.Add(arg);
        ct.ThrowIfCancellationRequested();
        frame=new(w,h);
        try {process=Process.Start(info)??throw new InvalidOperationException("无法启动视频解码器。");}
        catch{frame.Dispose();throw;}
        abort=ct.Register(Stop);
        error=process.StandardError.ReadToEndAsync();
    }
    private void Stop()
    {
        try{if(!process.HasExited)process.Kill(true);}
        catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
    }
    public async ValueTask ReadAsync(CancellationToken ct)
    {
        if(ended)return;
        var bytes=frame.Bytes;
        int offset=0;
        while(offset<bytes.Length)
        {
            int n=await process.StandardOutput.BaseStream.ReadAsync(bytes.AsMemory(offset),ct).ConfigureAwait(false);
            if(n==0)
            {
                ended=true;
                await process.WaitForExitAsync(ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                if(offset!=0||process.ExitCode!=0||required&&!consumed)
                    throw new InvalidDataException("解码画面中断。"+(await error.ConfigureAwait(false)).Trim());
                if(!required){Image?.Dispose();Image=null;}
                return;
            }
            offset+=n;
        }
        consumed=true;
        Image?.Dispose();Image=frame.Image();
    }
    public void Dispose()
    {
        abort.Dispose();Stop();
        try{process.WaitForExit(1500);}catch(InvalidOperationException){}
        process.Dispose();Image?.Dispose();frame.Dispose();
    }
}

internal sealed partial class MediaTools
{
    internal async Task<byte[]> ExactAsync(Movie movie,PlayPosition pos,int width,int height,CancellationToken ct,Optics? preview=null)
    {
        using var data=new MemoryStream(width*height*4);
        var part=new RenderPart(movie.Scenes[pos.Index],pos.Index,1,60,(long)Math.Round(pos.Offset*60));
        await ComposeAsync(data,movie,new(width,height,part.Fps,[part],1),part,ct,pos.Local,preview,pos.Offset).ConfigureAwait(false);
        return data.GetBuffer();
    }
    internal async Task ComposeAsync(Stream pipe,Movie movie,RenderPlan plan,RenderPart part,CancellationToken ct,double seek=0,Optics? preview=null,double? origin=null)
    {
        var scene=part.Scene;
        var clip=scene.Source.Video;
        var cut=scene.Edit;
        var view=movie.DisplayAt(part.Index);
        using var composer=new FrameComposer(movie,part.Index,plan.Width,plan.Height){MonitorEffects=preview};
        using var output=new PixelFrame(plan.Width,plan.Height);
        using var surface=output.Surface();
        bool frozen=cut.FreezeAt!=null;
        double begin=cut.FreezeAt??Math.Min(cut.In+seek*cut.Speed,Math.Max(cut.In,clip.Duration-1d/clip.Fps));
        double absolute=(origin??part.Offset)+seek;
        using var main=clip.IsPicture?null:new VideoReader(FFmpeg,clip,begin,cut.Speed,part.Fps,
            frozen?1:part.Frames,ct,true);
        string? cameraFile=view.Camera?view.Overlay??scene.Source.Camera:null;
        double camSpeed=view.Overlay==null?cut.Speed:1;
        double camTime=view.Overlay==null?begin-scene.Source.CameraOffset:absolute;
        int camFirst=Math.Max(0,(int)Math.Ceiling(-camTime*part.Fps/camSpeed-1e-6));
        bool holdCamera=frozen&&view.Overlay==null;
        using var camera=cameraFile==null||camFirst>=part.Frames||holdCamera&&camFirst!=0?null:
            new VideoReader(FFmpeg,await ProbeAsync(cameraFile).ConfigureAwait(false),camTime+camFirst*camSpeed/part.Fps,
                camSpeed,part.Fps,holdCamera?1:part.Frames-camFirst,ct,holdCamera,Math.Max(960,plan.Width));
        var overlays=movie.ActiveElements(absolute,absolute+part.Length).Where(e=>e.Kind==ElementKind.Video).Distinct().ToArray();
        var streams=new Dictionary<Element,VideoReader>();
        var html=movie.ActiveElements(absolute,absolute+part.Length).Where(e=>e.Kind==ElementKind.Html).Distinct().ToArray();
        if(movie.Tracks.Visible(Lane.Picture)&&movie.PrimaryMotion(part.Index) is {} motion)html=[motion,..html];
        var animations=new Dictionary<Element,SKImage>();
        try
        {
            for(int i=0;i<part.Frames;i++)
            {
                ct.ThrowIfCancellationRequested();
                double local=seek+i/(double)part.Fps;
                double time=(origin??part.Offset)+local;
                if(main!=null&&(!frozen||i==0))await main.ReadAsync(ct).ConfigureAwait(false);
                if(camera!=null&&i>=camFirst&&(!holdCamera||i==camFirst))await camera.ReadAsync(ct).ConfigureAwait(false);
                foreach(var layer in overlays)
                {
                    if(!layer.Active(time))
                    {
                        if(streams.Remove(layer,out var expired))expired.Dispose();
                        continue;
                    }
                    if(!streams.TryGetValue(layer,out var reader))
                    {
                        if(streams.Count>=24)throw new InvalidDataException("同时解码的视频超过 24 路。");
                        var media=await ProbeAsync(layer.File!).ConfigureAwait(false);
                        var start=layer.StillAt??layer.SourceIn+(time-layer.Start)*layer.Speed;
                        reader=new VideoReader(FFmpeg,media,start,layer.Speed,part.Fps,layer.StillAt!=null?1:part.Frames-i,ct,layer.StillAt!=null,
                            Math.Max(960,plan.Width));
                        streams[layer]=reader;
                    }
                    if(layer.StillAt==null||reader.Image==null)await reader.ReadAsync(ct).ConfigureAwait(false);
                }
                foreach(var layer in html)
                {
                    if(animations.Remove(layer,out var previous))previous.Dispose();
                    if(!layer.Active(time))continue;
                    var frame=await MotionDocument.RenderAsync(layer,time,plan.Width,plan.Height,false,ct).ConfigureAwait(false);
                    animations[layer]=SKImage.FromEncodedData(frame.Png)??throw new InvalidDataException("无法读取 HTML 动效帧。");
                }
                composer.Draw(surface,local,main?.Image,camera?.Image,item=>item.Kind==ElementKind.Html?
                    animations.GetValueOrDefault(item):streams.GetValueOrDefault(item)?.Image);
                surface.Canvas.Flush();
                await pipe.WriteAsync(output.Bytes,ct).ConfigureAwait(false);
            }
        }
        finally
        {
            foreach(var reader in streams.Values)reader.Dispose();
            foreach(var image in animations.Values)image.Dispose();
        }
    }
}
