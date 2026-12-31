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

internal readonly record struct Marker(double Time, string Label,double Duration=0)
{
    public Guid Id {get;init;}=Guid.NewGuid();
    internal double End=>Time+Duration;
}
internal sealed record SubtitleAppearance(CaptionStyle Caption,double Size,string Color,bool Box)
{
    internal static SubtitleAppearance From(Layout v)=>new(v.Caption,v.CaptionSize,v.CaptionColor,v.CaptionBox);
    internal Layout Apply(Layout v)=>v with {Caption=Caption,CaptionSize=Size,CaptionColor=Color,CaptionBox=Box};
}
internal readonly record struct Subtitle(double Start, double End, string Text,SubtitleAppearance? Appearance=null,
    Guid? Continuity=null)
{
    public bool Covers(double time) => Start <= time && End > time;
}
