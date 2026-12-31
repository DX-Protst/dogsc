using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace DogSC.Windows;

internal readonly record struct Suggestion(SpanTime Range, string Reason)
{
    public string Display => $"{Subtitles.Stamp(Range.Start)}   −{Range.Length:0.0} 秒  ·  {Reason}";
}

internal sealed partial class MediaTools
{
    public const string DefaultModel = "ggml-small-q5_1.bin";
    public static string BundledModel => Path.Combine(AppContext.BaseDirectory,"models",DefaultModel);

    // Keep analysis independent of an optional music/voice-over track. If available, isolate the
    // microphone for speech recognition. Calls below process only local files and never start devices.
    internal static Movie SpeechSource(Movie movie, bool microphoneOnly)
    {
        var scenes = movie.Scenes.Select(s =>
            microphoneOnly && s.Source.Microphone != null && s.Edit.Channels.Level(movie.Sound,true)>0
                ? s with {Source = s.Source with {SystemAudio = null}}
                : s).Select(s=>s.Edit.VideoSound is {Detached:null}?s with{Edit=s.Edit with{VideoSound=null,Volume=0}}:s).ToArray();
        // Linked and free tracks share the same program clock. Flatten them once for speech
        // analysis, so a detached microphone is neither skipped nor mixed twice.
        var sounds=movie.SoundItems;
        var mics=sounds.Where(e=>e.Origin is {Microphone:true}&&e.Audio.Gain>0).Select(e=>e.Origin!.Group).ToHashSet();
        var narration=sounds.Where(e=>e.Kind==ElementKind.Narration||e.Audio.Voice||
                e.Origin is {Recording:true} origin&&(!microphoneOnly||!mics.Contains(origin.Group)))
            .Select(e=>e with{Audio=e.Audio with{Duck=0}}).ToArray();
        return movie with {Scenes=scenes,Items=narration,
            Sound=movie.Sound with {ExtraAudio=null,Mute=false,Fx=new(),Adaptive=false,MatchLoudness=false}};
    }

    public async Task<Subtitle[]> RecognizeAsync(Movie movie, string model, string language, bool bilingual,
        bool microphoneOnly, IProgress<RenderProgress>? progress, CancellationToken ct)
    {
        if (!File.Exists(model)) throw new FileNotFoundException("请选择 whisper.cpp 的多语言 ggml 模型。");
        if (language is not ("zh" or "en" or "ja" or "auto")) throw new ArgumentException("不支持的语言。");
        var speech = SpeechSource(movie,microphoneOnly);
        if (!speech.HasAudio) throw new InvalidOperationException("没有可识别的原片音轨。");
        var scratch = Directory.CreateTempSubdirectory("dogsc-speech-");
        try
        {
            string path = Path.Combine(scratch.FullName,"speech.m4a");
            progress?.Report(new(.01,"准备语音轨道"));
            await RenderAsync(speech,new(FormatKind.Audio),path,null,ct).ConfigureAwait(false);
            string linked = Path.Combine(scratch.FullName,"model.bin");
            if (!CreateHardLinkW(linked,Path.GetFullPath(model),0))
            {
                await using var input = File.OpenRead(model);
                await using var copy = new FileStream(linked,FileMode.CreateNew,FileAccess.Write);
                await input.CopyToAsync(copy,ct).ConfigureAwait(false);
            }
            double duration = movie.Length;
            bool dual = bilingual && language != "en";
            async Task<Subtitle[]> Pass(bool translate)
            {
                string file = translate ? "translated.srt" : "captions.srt";
                var start = translate ? .55 : .1;
                var weight = dual ? .44 : .89;
                string label = translate ? "生成英文翻译" : "本机识别语音";
                progress?.Report(new(start,label));
                string filter = $"apad=pad_dur=0.4,whisper=model=model.bin:language={language}:queue=18:use_gpu=false:" +
                    $"destination={file}:format=srt:translate={(translate ? 1 : 0)}:max_len={(translate || language == "en" ? 50 : 26)}";
                await RunAsync(FFmpeg,["-nostdin","-v","error","-i","speech.m4a","-vn",
                    "-af",filter,"-progress","pipe:1","-f","null","-"],line =>
                {
                    if (line.StartsWith("out_time_us=") && long.TryParse(line.AsSpan(12),out long us))
                        progress?.Report(new(start + weight*Math.Clamp(us/1e6/duration,0,1),label));
                },ct,scratch.FullName).ConfigureAwait(false);
                string srt = Path.Combine(scratch.FullName,file);
                if (!File.Exists(srt)) return [];
                var result = await Subtitles.ReadAsync(srt,ct).ConfigureAwait(false);
                return result.Where(c => c.Start<duration && c.End>0)
                    .Select(c => c with {End=Math.Min(c.End,duration)}).ToArray();
            }

            var captions = await Pass(false).ConfigureAwait(false);
            if (captions.Length == 0 || !dual) return captions;
            return MatchTranslation(captions,await Pass(true).ConfigureAwait(false));
        }
        finally { ClearScratch(scratch); }
    }

    internal static Subtitle[] MatchTranslation(Subtitle[] original, Subtitle[] translation)
    {
        int first = 0;
        var output = new List<Subtitle>();
        foreach (var cue in original)
        {
            while (first < translation.Length && translation[first].End <= cue.Start) first++;
            var matches = new List<string>();
            for (int j=first; j<translation.Length && translation[j].Start<cue.End; j++)
            {
                double overlap = Math.Min(cue.End,translation[j].End)-Math.Max(cue.Start,translation[j].Start);
                double shortest = Math.Min(cue.End-cue.Start,translation[j].End-translation[j].Start);
                if (overlap <= 0 || overlap < .15*shortest) continue;
                matches.Add(translation[j].Text);
            }
            string line = string.Join(' ',matches);
            output.Add(line.Length == 0 || line == cue.Text ? cue : cue with {Text = $"{cue.Text}\n{line}"});
        }
        return output.ToArray();
    }

    public async Task<Suggestion[]> FindSilenceAsync(Movie movie, double pause, int db, bool microphoneOnly,
        IProgress<RenderProgress>? progress, CancellationToken ct)
    {
        if (pause is < .3 or > 10 || db is < -80 or > -10) throw new ArgumentOutOfRangeException(nameof(pause));
        var speech = SpeechSource(movie,microphoneOnly);
        if (!speech.HasAudio) throw new InvalidOperationException("没有可分析的原片音轨。");
        var scratch = Directory.CreateTempSubdirectory("dogsc-pauses-");
        try
        {
            string path = Path.Combine(scratch.FullName,"speech.m4a");
            progress?.Report(new(.02,"准备语音轨道"));
            await RenderAsync(speech,new(FormatKind.Audio),path,null,ct).ConfigureAwait(false);
            var found = new List<Suggestion>();
            double start = -1;
            double duration = movie.Length;
            progress?.Report(new(.46,"分析停顿"));
            await RunAsync(FFmpeg,["-v","info","-nostdin","-nostats","-i",path,"-af",
                $"silencedetect=noise={db}dB:duration={Number(pause)}","-progress","pipe:1","-f","null","-"],
                line =>
                {
                    if (line.StartsWith("out_time_us=") && long.TryParse(line.AsSpan(12),out long us))
                        progress?.Report(new(.46+.53*Math.Clamp(us/1e6/duration,0,1),"分析停顿"));
                },ct,scratch.FullName,line =>
                {
                    var match = Regex.Match(line,@"silence_(start|end):\s*([0-9.]+)");
                    if (!match.Success || !double.TryParse(match.Groups[2].Value, NumberStyles.Float,
                        CultureInfo.InvariantCulture,out double t)) return;
                    if (match.Groups[1].Value=="start") {start = t; return;}
                    if (start < 0) return;
                    // Keep a little breath on both sides. Apply to the timeline only after review.
                    var cut = new SpanTime(start+.12,Math.Min(t,duration)-.12);
                    if (cut.Length >= .06) found.Add(new(cut,"停顿"));
                    start = -1;
                }).ConfigureAwait(false);
            return found.ToArray();
        }
        finally { ClearScratch(scratch); }
    }

    public static Suggestion[] RepeatedPhrases(Subtitle[] captions)
    {
        static string Text(Subtitle item) => string.Concat(item.Text.Split('\n')[0]
            .Where(char.IsLetterOrDigit)).ToLowerInvariant();
        var found = new List<Suggestion>();
        for (int i=1; i<captions.Length; i++)
        {
            var first=captions[i-1];
            var second=captions[i];
            if (second.Start-first.End>3 || first.End>second.Start+.1) continue;
            string a=Text(first), b=Text(second);
            if (a.Length<4 || !b.StartsWith(a,StringComparison.Ordinal)) continue;
            found.Add(new(new(first.Start,Math.Min(first.End,second.Start)), $"疑似重说 · {first.Text.Split('\n')[0]}"));
        }
        return found.ToArray();
    }

    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,SetLastError=true)]
    private static extern bool CreateHardLinkW(string link,string existing,nint attributes);
}
