using System.Text.Json.Serialization;

namespace DogSC.Windows;

internal enum Corner { BottomRight, BottomLeft, TopRight, TopLeft }

internal sealed record Mix(double SystemVolume = 1, double MicVolume = 1, string? ExtraAudio = null,
    double ExtraVolume = .4, double ExtraStart = 0, bool Mute = false, double MicDelay = 0)
{
    public bool SystemMute {get;init;}
    public bool MicMute {get;init;}
    public bool Adaptive {get;init;}
    public bool MatchLoudness {get;init;}
    public SoundFx Fx {get;init;}=new();
}
internal sealed record Layout(double Zoom = 1.6, bool Camera = true, Corner CameraCorner = Corner.BottomRight,
    double CameraWidth = .24, bool Mirror = false, string? Overlay = null, double Inset = 0,
    string Background = "152C4B", double CaptionSize = .03, bool ShowCaptions = true,
    bool ClickRings = false, string CaptionColor = "FFFFFF", bool CaptionBox = true)
{
    public double Aspect {get;init;}
    public Decoration Decor {get;init;}=new();
    public CameraStyle Pip {get;init;}=new();
    public CaptionStyle Caption {get;init;}=new();
    public Opening Opening {get;init;}=Opening.Default;
    public PointerLook Pointer {get;init;}=new();
    public HintLook Hints {get;init;}=new();
    public bool ContinuousMotion {get;init;}
    public double FollowThreshold {get;init;}=.22;
    public Optics Effects {get;init;}=new();
}
internal sealed record ExportOptions(FormatKind Format = FormatKind.H264, EncoderKind Encoder = EncoderKind.Automatic,
    int MaxHeight = 0, int FrameRate = 0, int Quality = 18)
{
    [JsonIgnore] public bool Valid=>Format is FormatKind.H264 or FormatKind.Hevc&&Enum.IsDefined(Encoder)&&
        MaxHeight is 0 or 1080 or 1440 or 2160&&FrameRate is 0 or 30 or 60&&Quality is 14 or 18 or 23;
}

/// <summary>All timings stored in a cut are in *source* seconds. Retiming, reordering and
/// ripple deletes thereby affect every attached caption, click, marker and camera together.</summary>
internal sealed record Cut(double In, double Out, double Speed, double Volume, ClickPoint[] Added,
    Subtitle[] Captions, Marker[] Markers, bool SuppressClicks = false)
{
    public Guid BookmarkSource {get;init;}=Guid.NewGuid();
    public VideoSound? VideoSound {get;init;}
    public PictureMix Channels {get;init;}=new();
    public Element? Motion {get;init;}
    public bool DisableAutomatic {get;init;}
    public double? FreezeAt {get;init;}
    public SceneStyle? Style {get;init;}
    public Guid? PresetId {get;init;}
    public HintBlock[] HintBlocks {get;init;}=[];
    [JsonIgnore] public double Length => (Out - In) / Speed;
    public double ToSource(double local) => Math.Clamp(In + local * Speed, In, Out);
    public double ToLocal(double source) => (source - In) / Speed;
    public bool Contains(double source) => source >= In && source < Out;
    public Cut Slice(double localStart, double localEnd)
    {
        double begin = ToSource(localStart), end = ToSource(localEnd);
        if (localStart <= 1e-8) begin = In;
        if (localEnd >= Length - 1e-8) end = Out;
        return this with
        {
            In = begin, Out = end,
            HintBlocks = HintBlocks.Where(h=>h.Start<end && h.End>begin)
                .Select(h=>h with { Start=Math.Max(begin,h.Start),End=Math.Min(end,h.End) }).ToArray(),
            Added = Added.Where(p => p.Time >= begin && p.Time < end).ToArray(),
            Captions = Captions.Where(c => c.Start < end && c.End > begin)
                .Select(c => c with{Start=Math.Max(begin,c.Start), End=Math.Min(end,c.End)}).ToArray(),
            Markers = Markers.Where(m => m.Time >= begin && m.Time < end).ToArray()
        };
    }
}

internal sealed record Scene(Footage Source, Cut Edit)
{
    public static Scene Full(Footage media, Marker[]? marks = null)
        => new(media, new(0, media.Video.Duration, 1, 1, [], [], marks ?? []) { HintBlocks=media.Input?.Groups(media.Video.Duration)??[] });
    public double Length => Edit.Length;
    public Scene Slice(double localIn, double localOut) => this with { Edit = Edit.Slice(localIn, localOut) };
    public ClickPoint[] Clicks()
    {
        IEnumerable<ClickPoint> points = Edit.SuppressClicks ? Edit.Added : Source.Clicks.Concat(Edit.Added);
        return points.Where(p => Edit.Contains(p.Time))
            .Select(p => p with { Time = Edit.ToLocal(p.Time) }).OrderBy(p => p.Time).ToArray();
    }
    public ZoomPlan Plan(double scale) => ZoomPlan.Create(Clicks(), Length, Edit.DisableAutomatic?1:scale);
}

internal readonly record struct PlayPosition(int Index, double Offset, double Local, double Source);
internal readonly record struct SpanTime(double Start, double End)
{
    public double Length => End - Start;
}

internal sealed partial record Movie(Scene[] Scenes, Layout View, Mix Sound)
{
    public ExportOptions? Output {get;init;}
    public const int MaxScenes = 2000;
    public static Movie From(Footage source) => new([Scene.Full(source)], new(), new());
    public double Length => Scenes.Sum(s => s.Length);
    public bool HasAudio => Sound.ExtraAudio != null || SoundItems.Any() || Scenes.Any(s => s.Edit.VideoSound==null&&s.Edit.FreezeAt==null&&s.Source.HasSound)
        || (Sound.Fx.Enabled && Feedback.Score(this).Length!=0);
    public bool HasCamera => View.Overlay != null || Scenes.Any(s => s.Source.Camera != null);
    public IEnumerable<string> Files => Scenes.Select(s => s.Source).Concat(Sources.Select(s=>s.Source)).Distinct().SelectMany(m => m.Files())
        .Concat(new[] { View.Overlay, Sound.ExtraAudio,View.Decor.Picture }.OfType<string>())
        .Concat(Scenes.Select(s=>s.Edit.Style?.Decor.Picture).OfType<string>())
        .Concat(Scenes.Select(s=>s.Edit.Motion?.File).OfType<string>())
        .Concat(Scenes.Select(s=>s.Edit.Motion?.AttachedSound).Concat(Items.Select(e=>e.AttachedSound)).OfType<string>())
        .Concat(LinkedFiles).Concat(Items.Select(e=>e.File).OfType<string>()).Concat(Library.Select(a=>a.Path)).Distinct(StringComparer.OrdinalIgnoreCase);

    public double Start(int index) => Scenes.Take(index).Sum(s => s.Length);
    public PlayPosition Locate(double time)
    {
        double offset = 0;
        for (int i = 0; i < Scenes.Length; i++)
        {
            var scene = Scenes[i];
            if (time < offset + scene.Length - 1e-9 || i == Scenes.Length - 1)
            {
                double local = Math.Clamp(time - offset, 0, scene.Length);
                return new(i, offset, local, scene.Edit.ToSource(local));
            }
            offset += scene.Length;
        }
        throw new InvalidOperationException("没有可播放的片段。");
    }

    public Movie Update(int index, Cut edit)
    {
        if (edit.Length <= 0 || edit.In < 0 || edit.Out > (edit.FreezeAt!=null||Scenes[index].Source.Video.IsPicture?86400:Scenes[index].Source.Video.Duration) + 1e-6)
            throw new InvalidOperationException("片段超出原始素材范围。");
        var copy = (Scene[])Scenes.Clone();
        copy[index] = copy[index] with { Edit = edit };
        double diff=edit.Length-Scenes[index].Length;
        if(Math.Abs(diff)<1e-7)return this with {Scenes=copy};
        double end=Start(index)+Scenes[index].Length;
        return this with {Scenes=copy,Bookmarks=AllBookmarks(),Items=Items.Select(it=>it.Start>=end-1e-6?it.Shift(diff):it).ToArray()};
    }

    public Movie Append(params Scene[] scenes) => WithScenes([.. Scenes, .. scenes]);

    private Movie WithScenes(Scene[] scenes)
    {
        if (scenes.Length == 0) throw new InvalidOperationException("请至少保留一段画面。");
        if (scenes.Length > MaxScenes) throw new InvalidOperationException("片段超过 2000 个，请减少切点。");
        return this with { Scenes = scenes, Bookmarks = AllBookmarks() };
    }

    public Movie Split(double at)
    {
        var loc = Locate(at);
        var scene = Scenes[loc.Index];
        double min = 1d / scene.Source.Video.Fps - 1e-9;
        if (loc.Local < min || scene.Length - loc.Local < min)
            throw new InvalidOperationException("请将播放头移到片段中间，切点两侧各留至少一帧。");
        return WithScenes([.. Scenes[..loc.Index], scene.Slice(0, loc.Local), scene.Slice(loc.Local, scene.Length),
            .. Scenes[(loc.Index + 1)..]]);
    }

    public Movie Delete(int index) => Remove([new(Start(index),Start(index)+Scenes[index].Length)]);

    public Movie Move(int index, int destination)
    {
        if (destination < 0 || destination >= Scenes.Length || destination == index) return this;
        var moved = Scenes.ToList();
        moved.RemoveAt(index);
        moved.Insert(destination, Scenes[index]);
        return WithScenes(moved.ToArray());
    }

    public Movie Duplicate(int index) => Insert(Start(index)+Scenes[index].Length,new AudioCopies().Copy(Scenes[index]));

    // Input ranges are in the original output clock. Merge overlaps first to avoid applying ripple twice.
    public Movie Remove(IEnumerable<SpanTime> ranges)
    {
        var retained = new List<SpanTime>();
        double time = 0, length = Length;
        foreach (var r in ranges.OrderBy(r => r.Start))
        {
            double a = Math.Clamp(r.Start, 0, length), b = Math.Clamp(r.End, 0, length);
            if (b <= a || b <= time) continue;
            if (a > time) retained.Add(new(time, a));
            time = b;
        }
        if (time < length) retained.Add(new(time, length));
        return Keep(retained);
    }

    public Movie Keep(IReadOnlyList<SpanTime> retained)
    {
        var result = new List<Scene>();
        double offset = 0;
        int first = 0;
        foreach (var scene in Scenes)
        {
            while (first < retained.Count && retained[first].End <= offset) first++;
            for (int j = first; j < retained.Count && retained[j].Start < offset + scene.Length; j++)
            {
                double a = Math.Max(0, retained[j].Start - offset), b = Math.Min(scene.Length, retained[j].End - offset);
                if (a <= 1e-8 && b >= scene.Length - 1e-8) result.Add(scene);
                else if (b - a >= 1.0 / scene.Source.Video.Fps - 1e-8) result.Add(scene.Slice(a, b));
            }
            offset += scene.Length;
        }
        return WithScenes(result.ToArray()) with {Items=Ripple(Items,retained)};
    }

    public Subtitle[] Subtitles()
    {
        var list = new List<Subtitle>();
        double offset = 0;
        foreach (var scene in Scenes)
        {
            foreach (var cue in scene.Edit.Captions)
            {
                var mapped = cue with {Start=offset + scene.Edit.ToLocal(cue.Start),
                    End=offset + scene.Edit.ToLocal(cue.End)};
                if (list.Count > 0 && list[^1].Continuity==mapped.Continuity && list[^1].Text == mapped.Text &&
                    list[^1].Appearance==mapped.Appearance && Math.Abs(list[^1].End - mapped.Start) < .001)
                    list[^1] = list[^1] with { End = mapped.End };
                else list.Add(mapped);
            }
            offset += scene.Length;
        }
        return list.ToArray();
    }

    public Movie WithSubtitles(IEnumerable<Subtitle> captions)
    {
        var cues = captions.Where(c => c.End > c.Start && !string.IsNullOrWhiteSpace(c.Text))
            .OrderBy(c => c.Start).ToArray();
        // Preserve intentional repetitions ("好"/"好") even when a cue is split at a picture cut.
        for(int i=1;i<cues.Length;i++)
            if(cues[i-1].Text==cues[i].Text && cues[i-1].Continuity==cues[i].Continuity &&
               Math.Abs(cues[i-1].End-cues[i].Start)<.001)
                cues[i]=cues[i] with{Continuity=Guid.NewGuid()};
        double offset = 0;
        int first = 0;
        var scenes = new List<Scene>();
        foreach (var scene in Scenes)
        {
            var local = new List<Subtitle>();
            while (first < cues.Length && cues[first].End <= offset) first++;
            for (int i = first; i < cues.Length && cues[i].Start < offset + scene.Length; i++)
            {
                var item = cues[i];
                double a = scene.Edit.ToSource(item.Start-offset), b = scene.Edit.ToSource(item.End-offset);
                if (b > a + 1e-6) local.Add(item with{Start=a,End=b});
            }
            scenes.Add(scene with { Edit = scene.Edit with { Captions = local.ToArray() } });
            offset += scene.Length;
        }
        return WithScenes(scenes.ToArray());
    }

}
