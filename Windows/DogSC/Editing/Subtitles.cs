using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DogSC.Windows;

/// <summary>Times on disk are integer milliseconds. The shared canvas renders both subtitle languages.</summary>
internal static class Subtitles
{
    private static readonly Regex Timing = new(
        @"^(\d{1,3}:\d{2}:\d{2}[,.]\d{1,3})\s*-->\s*(\d{1,3}:\d{2}:\d{2}[,.]\d{1,3})",
        RegexOptions.CultureInvariant);

    public static string Stamp(double t)
    {
        var ms = (long)Math.Round(Math.Max(0,t) * 1000);
        return $"{ms/3600000:00}:{ms/60000%60:00}:{ms/1000%60:00},{ms%1000:000}";
    }

    public static bool TryTime(string value, out double time)
    {
        time = 0;
        var parts = value.Trim().Replace('，','.').Replace(',','.').Replace('：',':').Split(':');
        if (parts.Length is < 1 or > 3) return false;
        for (int i = 0; i < parts.Length; i++)
        {
            if (!double.TryParse(parts[i], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double n)
                || !double.IsFinite(n) || n < 0 || (i > 0 && n >= 60)) return false;
            time = time * 60 + n;
        }
        return time <= 86400 * 7;
    }

    public static Subtitle[] Parse(string text)
    {
        var result = new List<Subtitle>();
        var lines = text.TrimStart('\uFEFF').ReplaceLineEndings("\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var match = Timing.Match(lines[i].Trim());
            if (!match.Success || !TryTime(match.Groups[1].Value,out double a)
                || !TryTime(match.Groups[2].Value,out double b) || b <= a) continue;
            var content = new List<string>();
            for (i++; i < lines.Length && !string.IsNullOrWhiteSpace(lines[i]); i++)
            {
                if (Timing.IsMatch(lines[i])) { i--; break; }
                content.Add(lines[i].Trim());
            }
            var sentence = string.Join('\n',content);
            if (sentence.Length is > 0 and <= 8192) result.Add(new(a,b,sentence));
            if (result.Count > 50000) throw new InvalidDataException("字幕超过 50000 条。");
        }
        return result.OrderBy(c => c.Start).ToArray();
    }

    public static async Task<Subtitle[]> ReadAsync(string path, CancellationToken ct)
    {
        if (new FileInfo(path).Length > 16 * 1024 * 1024) throw new InvalidDataException("字幕文件过大。");
        var bytes = await File.ReadAllBytesAsync(path,ct);
        string content;
        try
        {
            if (bytes.Length > 1 && bytes[0] == 255 && bytes[1] == 254)
                content = Encoding.Unicode.GetString(bytes);
            else content = new UTF8Encoding(false,true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            content = Encoding.GetEncoding(54936).GetString(bytes);
        }
        return Parse(content);
    }

    public static async Task SaveLanguagesAsync(string path,Subtitle[] cues,CancellationToken token=default)
    {
        var lines=cues.Select(c=>(cue:c,parts:CaptionText.Lines(c.Text))).ToArray();
        var primary=lines.Select(c=>c.cue with{Text=c.parts.primary}).Where(c=>c.Text.Length!=0);
        var secondary=lines.Select(c=>c.cue with{Text=c.parts.secondary}).Where(c=>c.Text.Length!=0).ToArray();
        await SaveAsync(path,primary,token).ConfigureAwait(false);
        if(secondary.Length!=0)
            await SaveAsync(Path.ChangeExtension(path,"secondary.srt"),secondary,token).ConfigureAwait(false);
    }

    public static Task SaveAsync(string path, IEnumerable<Subtitle> cues, CancellationToken token = default,bool replace=true)
    {
        if (!Path.GetExtension(path).Equals(".srt",StringComparison.OrdinalIgnoreCase))
            throw new IOException("请选择 .srt 文件。");
        return ProjectFile.WriteAtomicAsync(path, async stream =>
        {
            await using var writer = new StreamWriter(stream, new UTF8Encoding(true), 4096, true);
            int i = 1;
            foreach (var c in cues)
            {
                token.ThrowIfCancellationRequested();
                await writer.WriteLineAsync($"{i++}\r\n{Stamp(c.Start)} --> {Stamp(c.End)}\r\n{c.Text.ReplaceLineEndings("\r\n")}\r\n");
            }
        },replace,token);
    }
}
