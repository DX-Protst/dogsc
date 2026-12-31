using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DogSC.Windows;

/// <summary>Times on disk are integer milliseconds. ASS text and drawing data are generated separately.</summary>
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

    public static Task SaveAsync(string path, IEnumerable<Subtitle> cues, CancellationToken token = default)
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
        },true,token);
    }

    private static string AssTime(double t)
    {
        var cs = (long)Math.Round(Math.Max(0,t)*100);
        return $"{cs/360000}:{cs/6000%60:00}:{cs/100%60:00}.{cs%100:00}";
    }

    private static StreamWriter AssFile(string filename, int width, int height, Layout view)
    {
        var output = new StreamWriter(filename,false,new UTF8Encoding(true));
        int size = Math.Max(9,(int)Math.Round(height * view.CaptionSize * 1.15));
        string rgb = view.CaptionColor;
        string bgr = rgb[4..6]+rgb[2..4]+rgb[0..2];
        int outline = Math.Max(1, (int)Math.Round(size * (view.CaptionBox ? .15 : .055)));
        string outlineColor = view.CaptionBox ? "&H720A0A0A" : "&H10080808";
        output.WriteLine("[Script Info]\nScriptType: v4.00+");
        output.WriteLine($"PlayResX: {width}\nPlayResY: {height}\nScaledBorderAndShadow: yes\nWrapStyle: 0");
        output.WriteLine("[V4+ Styles]");
        output.WriteLine("Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding");
        output.WriteLine($"Style: Text,Microsoft YaHei,{size},&H00{bgr},&H00FFFFFF,{outlineColor},&H55000000,0,0,0,0,100,100,0,0,{(view.CaptionBox?3:1)},{outline},0,2,{width/20},{width/20},{height/16},1");
        output.WriteLine("Style: Ring,Arial,24,&HFFF5B44D,&HFFFFFFFF,&H004DE7FF,&H00000000,0,0,0,0,100,100,0,0,1,2,0,7,0,0,0,1");
        output.WriteLine("[Events]\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text");
        return output;
    }

    public static void WriteAss(string file, Scene scene, Layout view, int width, int height)
    {
        using var writer = AssFile(file,width,height,view);
        foreach (var cue in scene.Edit.Captions)
        {
            // Subtitle text cannot introduce ASS override tags or drawing commands.
            string safe = cue.Text.Replace("\\","＼").Replace("{","｛").Replace("}","｝")
                .ReplaceLineEndings("\\N").Replace("\0","");
            writer.WriteLine($"Dialogue: 0,{AssTime(scene.Edit.ToLocal(cue.Start))},{AssTime(scene.Edit.ToLocal(cue.End))},Text,,0,0,0,,{safe}");
        }
    }

    public static void WriteRings(string file, IEnumerable<ClickPoint> clicks, Layout layout, int width, int height)
    {
        using var writer = AssFile(file,width,height,layout);
        int r = Math.Max(6, (int)Math.Round(height*.024)), k = (int)Math.Round(r*.55228475);
        string circle = $"m 0 {-r} b {k} {-r} {r} {-k} {r} 0 b {r} {k} {k} {r} 0 {r} b {-k} {r} {-r} {k} {-r} 0 b {-r} {-k} {-k} {-r} 0 {-r}";
        foreach (var point in clicks)
        {
            int x = (int)Math.Round(point.X*width), y=(int)Math.Round(point.Y*height);
            string style = $@"{{\an7\pos({x},{y})\p1\bord{Math.Max(2,r/7)}\fad(0,230)}}";
            writer.WriteLine($"Dialogue: 0,{AssTime(point.Time)},{AssTime(point.Time+.38)},Ring,,0,0,0,,{style}{circle}");
        }
    }
}
