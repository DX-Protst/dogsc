namespace DogSC.Windows;

/// <summary>Original files. Auxiliary track times are measured against the source video's clock.</summary>
internal sealed record Footage(Clip Video, ClickPoint[] Clicks, string? SystemAudio = null, string? Microphone = null,
    string? Camera = null, double CameraOffset = 0,InputTrack? Input=null)
{
    public bool HasSeparateAudio => SystemAudio != null || Microphone != null;
    public bool HasSound => Video.HasAudio || HasSeparateAudio;

    public IEnumerable<string> Files()
    {
        yield return Video.Path;
        if (SystemAudio != null) yield return SystemAudio;
        if (Microphone != null) yield return Microphone;
        if (Camera != null) yield return Camera;
    }
}

internal readonly record struct Marker(double Time, string Label);
internal readonly record struct Subtitle(double Start, double End, string Text)
{
    public bool Covers(double time) => Start <= time && End > time;
}
