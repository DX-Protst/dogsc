using System.Globalization;

namespace DogSC.Windows;

internal sealed partial class MediaTools
{
    public static string Number(double time) => time.ToString("0.#########", CultureInfo.InvariantCulture);
    internal const string Limiter = "alimiter=limit=0.96:level=0:latency=1";

    internal async Task AlignAudioAsync(string wav, string m4a, double offset, double duration, CancellationToken token)
    {
        // If capture started before the screen, trim the lead. If late, add the missing silence.
        var filter = "aresample=48000";
        if (offset < 0) filter += $",atrim=start={Number(-offset)},asetpts=PTS-STARTPTS";
        if (offset > 0) filter += $",adelay={Math.Round(offset * 48000)}S:all=1";
        filter += $",apad,atrim=duration={Number(duration)},asetpts=N/SR/TB";
        await FinishFileAsync(m4a, ["-protocol_whitelist", "file", "-i", wav, "-vn",
            "-af", filter, "-c:a", "aac", "-b:a", "192k"], token).ConfigureAwait(false);
    }

    internal async Task MuxOriginalAsync(string input, string output, string? system, string? mic, CancellationToken token)
    {
        var args = new List<string> { "-protocol_whitelist", "file", "-i", input };
        int count = 0;
        foreach (var file in new[] { system, mic })
        {
            if (file == null) continue;
            args.AddRange(["-protocol_whitelist", "file", "-i", file]);
            count++;
        }
        args.AddRange(["-map", "0:v:0", "-c:v", "copy"]);
        if (count == 1) args.AddRange(["-map", "1:a:0", "-c:a", "copy"]);
        else if (count == 2) args.AddRange(["-filter_complex",
            $"[1:a]aformat=channel_layouts=stereo[sys];[2:a]aformat=channel_layouts=stereo[mic];[sys][mic]amix=inputs=2:normalize=0,{Limiter}[a]",
            "-map", "[a]", "-c:a", "aac", "-b:a", "192k"]);
        else args.Add("-an");
        await FinishFileAsync(output, args, token).ConfigureAwait(false);
    }

    private async Task FinishFileAsync(string output, IEnumerable<string> options, CancellationToken ct)
    {
        string temp = Path.Combine(Path.GetDirectoryName(output)!, $".mux-{Guid.NewGuid():N}{Path.GetExtension(output)}");
        try
        {
            await RunAsync(FFmpeg, ["-v", "error", "-xerror", "-n", "-nostdin", .. options,
                "-map_metadata", "-1", "-movflags", "+faststart", temp], _ => { }, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            File.Move(temp, output);
        }
        finally { TakeFiles.TryDelete(temp); }
    }
}
