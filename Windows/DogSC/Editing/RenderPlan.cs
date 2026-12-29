namespace DogSC.Windows;

internal readonly record struct ExportScope(int First,int Last)
{
    public string Label=>First==Last?$"第 {First+1} 段":$"第 {First+1}–{Last+1} 段";
    internal static ExportScope At(Movie film,SpanTime span)=>
        new(film.Locate(span.Start+.000001).Index,film.Locate(span.End-.000001).Index);
    public SpanTime Times(Movie film)=>new(film.Start(First),film.Start(Last)+film.Scenes[Last].Length);
}

internal sealed record RenderPart(Scene Scene, int Index, int Frames, int Fps, long FirstFrame)
{
    public double Length => Frames / (double)Fps;
    public double Offset => FirstFrame / (double)Fps;
    public long Samples => 48000L * Frames / Fps;
}

/// <summary>Round cumulative boundaries once. All clips, audio samples and final validation use this schedule.</summary>
internal sealed record RenderPlan(int Width, int Height, int Fps, RenderPart[] Parts, long FrameCount)
{
    public double Duration => FrameCount / (double)Fps;

    public static RenderPlan Create(Movie movie, ExportOptions options,ExportScope? scope=null)
    {
        if (movie.Scenes.Length == 0) throw new InvalidOperationException("请先添加素材。");
        ProjectFile.ValidateOptions(movie.View,movie.Sound);
        var first = movie.Scenes[0].Source.Video;
        int fps = options.FrameRate == 0 ? first.Fps : options.FrameRate;
        if (fps is not (30 or 60) || options.Quality is < 10 or > 32 || options.MaxHeight is < 0 or > 4320)
            throw new ArgumentOutOfRangeException(nameof(options));
        var (width,height)=Canvas(movie,options.MaxHeight);
        if(options.Format==FormatKind.H264&&Math.Max(width,height)>4096)
        {
            double ratio=4096d/Math.Max(width,height);
            width=Even(width*ratio);height=Even(height*ratio);
        }
        var parts = new List<RenderPart>();
        double total = 0;
        long frames = 0;
        for (int index = 0; index < movie.Scenes.Length; index++)
        {
            Scene scene = movie.Scenes[index];
            total += scene.Length;
            long end = Math.Max(frames+1,(long)Math.Round(total*fps,MidpointRounding.AwayFromZero));
            parts.Add(new(scene,index,checked((int)(end-frames)),fps,frames));
            frames = end;
        }
        if(scope is {} slice)
        {
            if(slice.First<0||slice.First>slice.Last||slice.Last>=parts.Count)
                throw new ArgumentException("主轨选区无效。");
            // Keep the project clock (including audio and motion that start before the selection).
            parts=parts.GetRange(slice.First,slice.Last-slice.First+1);
            frames=parts.Sum(p=>(long)p.Frames);
        }
        return new(width,height,fps,parts.ToArray(),frames);
    }

    public static (int Width,int Height) Canvas(Movie movie,int maxHeight=0)
    {
        var first=movie.Scenes[0].Source.Video;
        var crop=movie.View.Decor.Crop??UnitRect.Full;
        double cw=first.Width*crop.W,ch=first.Height*crop.H;
        double aspect=movie.View.Aspect>0?movie.View.Aspect:cw/ch;
        double h=Math.Min(ch,cw/aspect);
        if(maxHeight>0)
        {
            // The fixed presets describe a target canvas, even for a smaller input.
            double shortRatio=Math.Min(1,aspect);
            bool standard=movie.View.Aspect>0&&new[]{1d,16/9d,9/16d,4/3d,3/4d}.Any(r=>Math.Abs(r-aspect)<1e-5);
            h=standard?maxHeight/shortRatio:maxHeight*16d/9/Math.Max(1,aspect);
        }
        h=Math.Min(h,8192/Math.Max(1,aspect));
        return (Even(h*aspect),Even(h));
    }
    public static int Even(double number) => Math.Max(2, 2*(int)Math.Round(number*.5));
}

internal readonly record struct RenderProgress(double Fraction, string Message);
internal readonly record struct RenderResult(double Duration, string Encoder, bool Fallback);
