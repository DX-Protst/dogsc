using SkiaSharp;

namespace DogSC.Windows;

/// <summary>A composition is immutable across seeks. This class owns all raster caches and
/// only borrows frames for the duration of Draw. Preview and offline rendering call the same code.</summary>
internal sealed partial class FrameComposer : IDisposable
{
    private readonly Scene scene;
    private readonly Layout view;
    private readonly Element[] elements;
    private readonly Dictionary<PointerRole,SKImage> cursors=[];
    private readonly Dictionary<string,SKImage> pictures=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string,bool,bool),SKTypeface> faces=[];
    private SKImage? background;
    private readonly double offset;
    private readonly bool pictureVisible;
    internal SceneCamera Motion {get;}
    internal int Width {get;}
    internal int Height {get;}
    private readonly float unit;
    private readonly SKRect full;
    private static readonly SKSamplingOptions Linear=PointerArt.Smooth;

    public FrameComposer(Movie movie,int index,int width,int height)
    {
        scene=movie.Scenes[index];view=movie.DisplayAt(index);
        offset=movie.Start(index);
        elements=movie.ActiveElements(offset,offset+scene.Length).Where(x=>!x.AudioOnly&&!x.IsLens).ToArray();
        pictureVisible=movie.Tracks.Visible(Lane.Picture);
        if(pictureVisible&&movie.PrimaryMotion(index) is {} motion)elements=[motion,..elements];
        Motion=new(movie,index);
        Width=width;Height=height;
        unit=Math.Min(width,height)/1080f;
        full=new(0,0,width,height);
        if(view.Opening.Enabled&&offset<view.Opening.Duration)openingFocus=FocusAtStart(movie,width,height);
    }

    internal static bool Required(Movie movie,int index)
    {
        var scene=movie.Scenes[index];var v=movie.DisplayAt(index);
        double start=movie.Start(index);
        return scene.Source.Video.IsPicture||scene.Edit.FreezeAt.HasValue||scene.Edit.Style!=null||
            (v.Pointer.Visible&&scene.Source.Input?.Pointer is {Length:>0})||
            (v.Hints.Visible&&scene.Edit.HintBlocks.Length!=0)||v.Decor!=new Decoration()||
            v.Pip!=new CameraStyle()||v.Opening.Enabled||v.Caption!=new CaptionStyle()||scene.Edit.Captions.Any(c=>c.Appearance!=null)||
            v.Aspect>0||v.Pointer!=new PointerLook()||movie.Tracks.Hidden.Length!=0||CameraPlan.For(movie).NeedsSceneCamera(index)||
            movie.ActiveElements(start,start+scene.Length).Any(e=>!e.AudioOnly);
    }

    public void Dispose()
    {
        foreach(var image in cursors.Values)image.Dispose();
        foreach(var image in pictures.Values)image.Dispose();
        foreach(var face in faces.Values)face.Dispose();
        background?.Dispose();
    }

    internal static SKColor Color(string hex,double opacity=1)
    {
        if(!SKColor.TryParse(hex,out var result))result=SKColors.Black;
        return result.WithAlpha(Alpha(opacity));
    }
    internal static byte Alpha(double opacity)=>(byte)Math.Clamp(Math.Round(255*opacity),0,255);
    private static SKPaint Paint(SKColor color,float line=0)=>new()
    {
        IsAntialias=true,Color=color,Style=line>0?SKPaintStyle.Stroke:SKPaintStyle.Fill,
        StrokeWidth=line,StrokeJoin=SKStrokeJoin.Round,StrokeCap=SKStrokeCap.Round
    };
    private SKRect Box(UnitRect r)=>SKRect.Create((float)r.X*Width,(float)r.Y*Height,(float)r.W*Width,(float)r.H*Height);
    internal SKImage Photo(string path)
    {
        if(pictures.TryGetValue(path,out var image))return image;
        using var codec=SKCodec.Create(path)??throw new InvalidDataException("无法打开图片 "+Path.GetFileName(path));
        var info=codec.Info;
        if(info.Width<=0||info.Height<=0||(long)info.Width*info.Height>64_000_000)
            throw new InvalidDataException("图片尺寸超限。");
        using var original=SKBitmap.Decode(codec)??throw new InvalidDataException("无法读取图片。");
        var origin=codec.EncodedOrigin;
        bool swap=(int)origin>=5;
        int w=swap?info.Height:info.Width,h=swap?info.Width:info.Height;
        using var s=SKSurface.Create(new SKImageInfo(w,h));var c=s.Canvas;
        c.Clear(SKColors.Transparent);c.Translate(w/2f,h/2f);
        switch(origin)
        {
            case SKEncodedOrigin.TopRight:c.Scale(-1,1);break;
            case SKEncodedOrigin.BottomRight:c.RotateDegrees(180);break;
            case SKEncodedOrigin.BottomLeft:c.Scale(1,-1);break;
            case SKEncodedOrigin.LeftTop:c.RotateDegrees(90);c.Scale(1,-1);break;
            case SKEncodedOrigin.RightTop:c.RotateDegrees(90);break;
            case SKEncodedOrigin.RightBottom:c.RotateDegrees(90);c.Scale(-1,1);break;
            case SKEncodedOrigin.LeftBottom:c.RotateDegrees(-90);break;
        }
        c.DrawBitmap(original,-info.Width/2f,-info.Height/2f);
        return pictures[path]=s.Snapshot();
    }

    public void Draw(SKSurface surface,double local,SKImage? image,SKImage? camera=null,Func<Element,SKImage?>? getFrame=null)
    {
        double time=offset+local;
        var c=surface.Canvas;
        c.Save();
        if(scene.Source.Video.IsPicture&&image==null)image=Photo(scene.Source.Video.Path);
        var pose=Motion.At(local,Width,Height);
        Background(c,image,time);
        if(pictureVisible&&image!=null&&!elements.Any(e=>e.HideScreen&&e.Active(time)))
        {
            var lens=pose.Tilt?.Lens;
            if(lens!=null&&lens.MotionBlur>.001&&pose.Amount is >.001 and <.999)
            {
                // Accumulate temporal samples around the exposure, without feeding blur back
                // into the next frame. The UI can jump directly to any time.
                float shutter=(float)lens.MotionBlur/32;
                Card(c,image,Motion.At(local-shutter,Width,Height),local);
                for(int i=1;i<=3;i++)
                {
                    using var alpha=Paint(SKColors.White.WithAlpha((byte)(255/(i+1))));
                    c.SaveLayer(alpha);
                    Card(c,image,Motion.At(local-shutter+2*shutter*i/3,Width,Height),local);
                    c.Restore();
                }
            }
            else Card(c,image,pose,local);
            if(lens!=null&&pose.Amount>.001)Depth(surface,pose,lens);
        }
        foreach(var e in elements)
            if(e.Active(time))Layer(surface,e,time,getFrame);
        if(camera!=null&&view.Camera&&!elements.Any(e=>e.HideCamera&&e.Active(time)))Camera(c,camera,pose);
        double instant=scene.Edit.ToSource(local);
        if(view.Hints.Visible&&scene.Edit.HintBlocks.Length>0)Hints(c,instant);
        if(view.Opening.Enabled&&time<view.Opening.Duration)
        {
            if(view.Opening.Kind==OpeningKind.Classic)Intro(c,time);
            else DrawOpening(surface,time);
        }
        if(view.ShowCaptions&&scene.Edit.Captions.Length>0)Captions(c,instant);
        c.Restore();
    }

    private void Card(SKCanvas c,SKImage image,SceneCamera.Pose pose,double local)
    {
        var d=view.Decor;var screen=pose.Screen;
        float radius=Math.Min(Math.Min(screen.Width,screen.Height)/2,(float)d.Radius*unit);
        if(d.Frame!=Mockup.None)radius=Math.Max(radius,unit*(d.Frame==Mockup.Phone?54:12));
        if(d.Frame!=Mockup.None&&d.Inside!=null)radius=(float)d.Inside*unit;
        c.Save();
        var matrix=pose.Transform;
        c.Concat(matrix);
        float outer=d.Frame==Mockup.None||d.Outside==null?radius:(float)d.Outside*unit;
        if(d.Shadow>0)Shadow(c,pose.Frame,outer,d.Shadow);
        if(d.Frame!=Mockup.None)Mock(c,pose,radius);
        c.Save();
        if(d.Frame is Mockup.Mac or Mockup.Windows or Mockup.Browser&&outer>0)
        {
            using var outline=new SKRoundRect(pose.Frame,outer,outer);
            c.ClipRoundRect(outline,SKClipOperation.Intersect,true);
        }
        if(radius>0)
        {
            using var path=new SKRoundRect(screen,radius,radius);
            c.ClipRoundRect(path,SKClipOperation.Intersect,true);
        }
        else c.ClipRect(screen);
        c.DrawImage(image,pose.Source,Linear);
        Pointer(c,pose,local);
        c.Restore();
        if(d.Border>0)
        {
            using var line=Paint(Color(d.Edge,d.BorderAlpha),unit*(float)d.Border);
            c.DrawRoundRect(screen,radius,radius,line);
        }
        if(d.Frame==Mockup.Phone)
        {
            float r=Math.Min(unit*15,screen.Width*.05f);
            using var fill=Paint(SKColors.Black);
            c.DrawRoundRect(SKRect.Create(screen.MidX-4*r,screen.Top+r,8*r,2*r),r,r,fill);
        }
        c.Restore();
    }

    private void Pointer(SKCanvas c,SceneCamera.Pose pose,double local)
    {
        var p=view.Pointer;
        double instant=scene.Edit.FreezeAt??scene.Edit.ToSource(local);
        double size=Math.Max(1,44*unit*p.Size);
        SKPoint Project(double x,double y)=>new(pose.Source.Left+pose.Source.Width*(float)x,pose.Source.Top+pose.Source.Height*(float)y);
        var clicks=Motion.Clicks;
        int lo=0,hi=clicks.Length;
        while(lo<hi){int mid=(lo+hi)/2;if(clicks[mid].Time<=local)lo=mid+1;else hi=mid;}
        double elapsed=lo==0?10:local-clicks[lo-1].Time;
        if(view.ClickRings)
            for(int j=lo-1;j>=0&&local-clicks[j].Time<=.38&&lo-j<24;j--)
                PointerArt.Click(c,Project(clicks[j].X,clicks[j].Y),size,local-clicks[j].Time,p);
        if(!p.Visible||Motion.Trajectory.At(instant,p.Motion) is not {} point)return;
        float opacity=p.HideIdle&&!point.Down?(float)Math.Clamp(1-(point.Still-p.Idle)/.18,0,1):1;
        if(opacity<=0)return;
        if(!cursors.TryGetValue(point.Role,out var sprite))
            cursors[point.Role]=sprite=PointerArt.Sprite(p.Style,p.White,point.Role);
        if(p.Press)size*=PointerTrajectory.PressScale(elapsed);
        if(p.Blur>0)
            for(int i=4;i>=1;i--)
                if(Motion.Trajectory.At(instant-i*p.Blur/120,p.Motion) is {} tail)
                    PointerArt.Draw(c,sprite,Project(tail.X,tail.Y),size,tail.Roll*p.Swing/2,(float)(p.Blur*(5-i)*.07*opacity));
        PointerArt.Draw(c,sprite,Project(point.X,point.Y),size,point.Roll*p.Swing/2,opacity);
    }

    private void Depth(SKSurface surface,SceneCamera.Pose pose,Lens lens)
    {
        var c=surface.Canvas;
        if(lens.Depth>0)
        {
            using var clear=surface.Snapshot();
            double angle=lens.Direction*Math.PI/180;
            float dx=(float)Math.Sin(angle),dy=(float)Math.Cos(angle);
            float half=(Math.Abs(dx)*Width+Math.Abs(dy)*Height)/2;
            var start=new SKPoint(Width/2f-dx*half,Height/2f-dy*half);
            var end=new SKPoint(Width/2f+dx*half,Height/2f+dy*half);
            float begin=(float)Math.Max(.001,lens.Focus-lens.Clear/2),stop=(float)Math.Min(.999,lens.Focus+lens.Clear/2);
            stop=Math.Max(begin,stop);begin=Math.Min(stop,begin);
            float blur=(float)(lens.Depth*pose.Amount*14*unit);
            using var filter=SKImageFilter.CreateBlur(blur,blur,SKShaderTileMode.Clamp);
            using var mask=SKShader.CreateLinearGradient(start,end,[SKColors.White,SKColors.Transparent,SKColors.Transparent,SKColors.White],
                [0,begin,stop,1],SKShaderTileMode.Clamp);
            using var pen=new SKPaint{ImageFilter=filter};
            c.SaveLayer();
            c.DrawImage(clear,0,0,pen);
            pen.ImageFilter=null;pen.Shader=mask;pen.BlendMode=SKBlendMode.DstIn;
            c.DrawRect(full,pen);c.Restore();
        }
        if(lens.Vignette>0)
        {
            using var radial=SKShader.CreateRadialGradient(new(full.MidX,full.MidY),MathF.Sqrt(Width*Width+Height*Height)/2,
                [SKColors.Transparent,Color("000000",lens.Vignette*pose.Amount)],[.3f,1],SKShaderTileMode.Clamp);
            using var pen=new SKPaint{Shader=radial};c.DrawRect(full,pen);
        }
    }
}
