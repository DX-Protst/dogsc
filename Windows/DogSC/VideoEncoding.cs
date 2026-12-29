using System.Collections.Concurrent;

namespace DogSC.Windows;

internal enum EncoderKind { Automatic, Nvidia, Amd, Intel, Software }
internal enum FormatKind { H264, Hevc, Audio, ProRes }

internal readonly record struct VideoEncoding(EncoderKind Engine, FormatKind Format)
{
    public string Name => Engine switch
    {
        EncoderKind.Nvidia => "NVIDIA NVENC",
        EncoderKind.Amd => "AMD AMF",
        EncoderKind.Intel => "Intel QSV",
        EncoderKind.Software => "CPU",
        _ => "自动"
    };

    public string[] Arguments(bool live, int quality = 18)
    {
        if (Format == FormatKind.ProRes)
            return ["-c:v","prores_ks","-profile:v","2","-pix_fmt","yuv422p10le","-threads","0"];
        string codec = Format == FormatKind.Hevc ? "hevc" : "h264";
        string q = quality.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string[] args = Engine switch
        {
            EncoderKind.Nvidia => ["-c:v", codec + "_nvenc", "-preset", live ? "p3" : "p5",
                "-tune", live ? "ll" : "hq", "-rc", "vbr", "-cq", q, "-b:v", "0"],
            EncoderKind.Amd => ["-c:v", codec + "_amf", "-quality", live ? "balanced" : "quality",
                "-rc", "cqp", "-qp_i", q, "-qp_p", q],
            EncoderKind.Intel => ["-c:v", codec + "_qsv", "-preset", live ? "veryfast" : "medium",
                "-global_quality", q],
            _ when Format == FormatKind.Hevc => ["-c:v", "libx265", "-preset", "veryfast", "-crf", q,
                "-x265-params", "log-level=error"],
            _ when live => ["-c:v", "libx264", "-preset", "ultrafast", "-tune", "zerolatency", "-crf", q],
            _ => ["-c:v", "libx264", "-preset", "veryfast", "-crf", q]
        };
        // B-frames offset the clock of MP4 fragments and multi-part joins. Keep DTS and PTS equal.
        return [.. args, "-bf", "0", "-pix_fmt", "yuv420p"];
    }

    private static readonly ConcurrentDictionary<(string, VideoEncoding, int, int, int, bool), bool> Working = new();

    public static async Task<VideoEncoding> SelectAsync(MediaTools tools, EncoderKind requested,
        FormatKind format, int width, int height, int fps, bool live, CancellationToken token)
    {
        if (format == FormatKind.ProRes) return new(EncoderKind.Software, format);
        EncoderKind[] candidates = requested == EncoderKind.Automatic
            ? [EncoderKind.Nvidia, EncoderKind.Amd, EncoderKind.Intel]
            : requested == EncoderKind.Software ? [] : [requested];
        foreach (var kind in candidates)
        {
            token.ThrowIfCancellationRequested();
            VideoEncoding codec = new(kind, format);
            var key = (tools.FFmpeg, codec, width, height, fps, live);
            if (!Working.TryGetValue(key, out bool supported))
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(7));
                try
                {
                    // Listing an encoder only checks how FFmpeg was built, not the GPU, driver or size.
                    await MediaTools.RunAsync(tools.FFmpeg, ["-nostdin", "-v", "error", "-f", "lavfi",
                        "-i", $"color=black:s={width}x{height}:r={fps}", "-frames:v", "3",
                        .. codec.Arguments(live), "-f", "null", "-"], _ => { }, timeout.Token).ConfigureAwait(false);
                    supported = true;
                }
                catch (Exception e) when (e is InvalidOperationException or OperationCanceledException)
                {
                    token.ThrowIfCancellationRequested();
                    supported = false;
                }
                Working[key] = supported;
            }
            if (supported) return codec;
        }
        return new(EncoderKind.Software, format);
    }
}
