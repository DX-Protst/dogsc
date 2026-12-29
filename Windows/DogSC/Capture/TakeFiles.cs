using System.Text.Json;
using System.Text.RegularExpressions;

namespace DogSC.Windows;

internal sealed record TakeClocks(double? SystemStart, double? MicStart, double? CameraStart, bool SaveClicks, bool Mov=false);
internal sealed record RecordedTake(Footage Media, Marker[] Markers, string? Warning);

/// <summary>Fixed local names under a newly allocated folder. Recovery never follows paths in JSON.</summary>
internal sealed class TakeFiles
{
    public string Folder { get; }
    public string Stem { get; }
    public bool Mov { get; set; }
    public string RawVideo => Stem + (Mov?".capture.mov":".capture.mp4");
    public string RawCamera => Stem + ".webcam.mp4";
    public string RawSystem => Stem + ".system.wav";
    public string RawMic => Stem + ".microphone.wav";
    public string SystemAudio => Stem + ".system.m4a";
    public string Microphone => Stem + ".microphone.m4a";
    public string Camera => Stem + ".camera.mp4";
    public string Original => Stem + (Mov?".mov":".mp4");
    public string ResumeFile => Stem + ".recover.json";

    public TakeFiles(string folder, int number)
    {
        if (number is < 1 or > 9999) throw new ArgumentOutOfRangeException(nameof(number));
        Folder = Path.GetFullPath(folder);
        Stem = Path.Combine(Folder, $"录屏-{number:D3}");
    }

    public async Task JournalAsync(TakeClocks clocks)
    {
        await using var stream = File.Open(ResumeFile, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        await JsonSerializer.SerializeAsync(stream, clocks).ConfigureAwait(false);
    }

    internal async Task UpdateJournalAsync(TakeClocks clocks)
    {
        var next=ResumeFile+".next";
        try
        {
            await File.WriteAllTextAsync(next,JsonSerializer.Serialize(clocks));
            File.Move(next,ResumeFile,true);
        }
        finally{TryDelete(next);}
    }

    public static async Task<RecordedTake> RecoverAsync(string journal, MediaTools tools, CancellationToken ct)
    {
        var match = Regex.Match(Path.GetFileName(journal), @"^录屏-(\d{3,4})\.recover\.json$");
        if (!match.Success || new FileInfo(journal).Length > 4096) throw new InvalidDataException("恢复记录无效。");
        var files = new TakeFiles(Path.GetDirectoryName(Path.GetFullPath(journal))!, int.Parse(match.Groups[1].Value));
        if (!string.Equals(files.ResumeFile, Path.GetFullPath(journal), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("恢复文件名称无效。");
        var clocks = JsonSerializer.Deserialize<TakeClocks>(await File.ReadAllTextAsync(journal, ct))
            ?? throw new InvalidDataException("无法读取录制的时间信息。");
        files.Mov=clocks.Mov;
        foreach (double? sec in new[] { clocks.SystemStart, clocks.MicStart, clocks.CameraStart })
            if (sec.HasValue && (!double.IsFinite(sec.Value) || Math.Abs(sec.Value) > 120))
                throw new InvalidDataException("恢复记录时间无效。");
        var points = Array.Empty<ClickPoint>();
        if (File.Exists(Clip.Sidecar(files.Original)))
            points = (await tools.ProbeAsync(File.Exists(files.Original) ? files.Original : files.RawVideo) with
                { Path = files.Original }).ReadClicks().ToArray();
        // A user can also select a copied recovery journal. Never delete originals on this path.
        return await files.FinalizeAsync(tools, clocks, points, [], ct, recovering: true);
    }

    public async Task<RecordedTake> FinalizeAsync(MediaTools tools, TakeClocks clocks, IReadOnlyList<ClickPoint> clicks,
        IReadOnlyList<Marker> marks, CancellationToken ct, bool recovering = false,InputTrack? track=null)
    {
        var notes = new List<string>();
        var main = await tools.ProbeAsync(File.Exists(Original) ? Original : RawVideo).ConfigureAwait(false);
        if (clocks.SaveClicks && !recovering)
        {
            try { await Clip.SaveClicksAsync(Original, clicks).ConfigureAwait(false); }
            catch (IOException e) { notes.Add("点击文件未写入。" + e.Message); }
        }

        if(recovering)track=InputTrack.Read(Original);
        else if(track!=null)
        {
            try{await track.SaveAsync(Original,ct).ConfigureAwait(false);}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException)
            { notes.Add("无法单独写入输入轨，已随工程保留。"+e.Message); }
        }

        async Task<string?> AudioAsync(string wav, string m4a, double? offset, string label)
        {
            if (offset is null) return null;
            try
            {
                if (!File.Exists(m4a))
                    await tools.AlignAudioAsync(wav, m4a, offset.Value, main.Duration, ct).ConfigureAwait(false);
                return m4a;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                notes.Add($"{label}整理失败，已保留录制文件。{e.Message}");
                return null;
            }
        }
        string? system = await AudioAsync(RawSystem, SystemAudio, clocks.SystemStart, "系统音").ConfigureAwait(false);
        string? mic = await AudioAsync(RawMic, Microphone, clocks.MicStart, "麦克风").ConfigureAwait(false);
        string? camera = null;
        if (clocks.CameraStart != null)
        {
            try
            {
                if (!File.Exists(Camera)) await tools.MuxOriginalAsync(RawCamera, Camera, null, null, ct).ConfigureAwait(false);
                camera = Camera;
            }
            catch (Exception e) when (e is not OperationCanceledException) { notes.Add("摄像头原片整理失败。" + e.Message); }
        }
        if (!File.Exists(Original))
            await tools.MuxOriginalAsync(RawVideo, Original, system, mic, ct).ConfigureAwait(false);
        var video = await tools.ProbeAsync(Original).ConfigureAwait(false);
        if (Math.Abs(video.Duration - main.Duration) > .15 || (!video.HasAudio && (system != null || mic != null)))
            throw new InvalidDataException("录制检查未通过。保留了所有临时文件，可从恢复记录重试。");

        if (!recovering && notes.Count == 0)
        {
            // Own, known files from this session only. Keep all partials for a failed take.
            TryDelete(RawVideo);
            if (system != null) TryDelete(RawSystem);
            if (mic != null) TryDelete(RawMic);
            if (camera != null) TryDelete(RawCamera);
            TryDelete(ResumeFile);
        }
        var source = new Footage(video, clicks.Where(c => c.Time < video.Duration).ToArray(),
            system, mic, camera, clocks.CameraStart ?? 0,track);
        return new(source, marks.Where(m => m.Time < video.Duration).ToArray(),
            notes.Count == 0 ? null : string.Join("\n", notes));
    }

    internal static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
