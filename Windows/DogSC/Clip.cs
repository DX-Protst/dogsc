using System.Text.Json;

namespace DogSC.Windows;

internal sealed record Clip(string Path, int Width, int Height, double Duration, int Fps, bool HasAudio)
{
    public bool IsPicture=>Picture(Path);
    public static bool Picture(string path)=>System.IO.Path.GetExtension(path).ToLowerInvariant()
        is ".png" or ".bmp" or ".jpg" or ".jpeg" or ".webp" or ".gif" or ".tif" or ".tiff" or ".heic" or ".avif";
    public static bool Audio(string path)=>System.IO.Path.GetExtension(path).ToLowerInvariant()
        is ".wav" or ".m4a" or ".aac" or ".mp3" or ".flac" or ".ogg" or ".wma" or ".opus" or ".aif" or ".aiff" or ".caf";
    public static bool Html(string path)=>System.IO.Path.GetExtension(path).ToLowerInvariant() is ".html" or ".htm" or ".dmhtml";
    public static string Sidecar(string path) => System.IO.Path.ChangeExtension(path, ".dogsc.json");

    public static async Task SaveClicksAsync(string path, IReadOnlyList<ClickPoint> clicks)
    {
        // The recorder creates a new file for every take. Never modify existing user metadata.
        await using var file = new FileStream(Sidecar(path), FileMode.CreateNew, FileAccess.Write);
        await JsonSerializer.SerializeAsync(file, clicks);
    }

    public IReadOnlyList<ClickPoint> ReadClicks()
    {
        var sidecar = new FileInfo(Sidecar(Path));
        if (!sidecar.Exists) return MacClickTrack.ReadForVideo(Path);
        if (sidecar.Length > 16 * 1024 * 1024)
            throw new InvalidDataException("点击记录超过 16 MB。");
        using var file = sidecar.OpenRead();
        return (JsonSerializer.Deserialize<ClickPoint[]>(file) ?? [])
            .Where(c => c.Time >= 0 && c.Time < Duration && c.X is >= 0 and <= 1 && c.Y is >= 0 and <= 1)
            .ToArray();
    }

    public static string RecordingsFolder()
    {
        string parent = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        if (string.IsNullOrEmpty(parent)) parent = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return Directory.CreateDirectory(System.IO.Path.Combine(parent, "DogSC")).FullName;
    }
}

internal readonly record struct EditRange(double Start, double End)
{
    public double Duration => End - Start;
    public bool IsValid(Clip clip) => Start >= 0 && End <= clip.Duration && Duration > 0 &&
        Duration + 1e-9 >= Math.Min(clip.Duration, 1.0 / clip.Fps);

    // As in RecorderCore, only retained clicks affect the cut. Plan in output time.
    public ZoomPlan Plan(IEnumerable<ClickPoint> clicks, double scale)
    {
        var (start, end) = this;
        return ZoomPlan.Create(clicks.Where(c => c.Time >= start && c.Time < end)
            .Select(c => c with { Time = c.Time - start }).ToArray(), Duration, scale);
    }
}
