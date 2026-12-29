namespace DogSC.Windows;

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

    public static RenderPlan Create(Movie movie, ExportOptions options)
    {
        if (movie.Scenes.Length == 0) throw new InvalidOperationException("请先添加素材。");
        ProjectFile.ValidateOptions(movie.View,movie.Sound);
        var first = movie.Scenes[0].Source.Video;
        int fps = options.FrameRate == 0 ? first.Fps : options.FrameRate;
        if (fps is not (30 or 60) || options.Quality is < 10 or > 32 || options.MaxHeight is < 0 or > 4320)
            throw new ArgumentOutOfRangeException(nameof(options));
        var (width,height)=Canvas(movie,options.MaxHeight);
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
        return new(width,height,fps,parts.ToArray(),frames);
    }

    public static (int Width,int Height) Canvas(Movie movie,int maxHeight=0)
    {
        var first=movie.Scenes[0].Source.Video;
        double aspect=movie.View.Aspect>0 ? movie.View.Aspect : (double)first.Width/first.Height;
        // Keep the recording's short edge for portrait projects.
        double h=movie.View.Aspect==0?first.Height:Math.Min(first.Width,first.Height)/Math.Min(1,aspect);
        double max=maxHeight==0?h:Math.Min(h,maxHeight/Math.Min(1,aspect));
        h=Math.Min(max,8192/Math.Max(1,aspect));
        return (Even(h*aspect),Even(h));
    }
    public static int Even(double number) => Math.Max(2, 2*(int)Math.Round(number*.5));
}

internal readonly record struct RenderProgress(double Fraction, string Message);
internal readonly record struct RenderResult(double Duration, string Encoder, bool Fallback);
