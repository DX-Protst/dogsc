using System.IO;
using static DogSC.Windows.Fixtures;

namespace DogSC.Windows;

internal static class SpeechTests
{
    public static async Task CheckAsync(string folder, RecordedTake sample, string? model)
    {
        var tools=MediaTools.Find();
        var pauses = await tools.FindSilenceAsync(Movie.From(sample.Media),.6,-36,true,null,default);
        Check(pauses.Any(p => p.Range.Start is > 1.05 and < 1.2 && p.Range.End is > 2.1 and < 2.36), "pause detection");
        var repeats = MediaTools.RepeatedPhrases([new(0,1,"我们来试试…"),new(1.1,2.5,"我们来试试录屏。")]);
        Check(repeats.Length==1 && repeats[0].Range.Start==0, "retake detection");
        var translation = MediaTools.MatchTranslation([new(0,1,"蓝色")],[new(.1,1.1,"blue")]);
        Check(translation[0].Text=="蓝色\nblue","caption matching");
        var many = MediaTools.MatchTranslation([new(0,3,"点击开始录制")],[new(0,1,"Click"),new(1,3,"Start recording")]);
        Check(many[0].Text.EndsWith("Click Start recording"),"split translation lost");
        Console.WriteLine("PASS microphone-only pause analysis, repeat suggestions and bilingual cue matching");
        CaptionRules(Movie.From(sample.Media));
        if (model == null) return;
        await WordsAsync(folder,model,null);
    }

    private static void CaptionRules(Movie movie)
    {
        Subtitle[] raw=[new(0,.1,"嗯"),new(.15,.21,"好"),new(.9,1.25,"3.14"),new(1.9,2.1,"哇"),new(2.12,2.3,"哦")];
        var source=new Transcript(raw,[new(0,4)],[],[new(1.28,1.87)],true);
        var align=new SpeechCaptions(source,movie);
        var lines=align.Timed([new(0,1),new(2,2,"3点14","3 point 14",HoldToNext:false),new(3,4)]);
        Check(lines.Length==3&&lines[0].Text=="好"&&lines[0].Start==.15&&lines[0].End==.9,"filler drop and bridge to onset");
        Check(lines[1].Text=="3.14\n3.14"&&lines[1].End==1.25&&lines[2].Text=="哇哦"&&align.Breaks.Contains(3),
            "version punctuation, protected phrases and measured break");
        Check(align.Timed([new(0,0,"嗯",KeepInterjection:true)])[0].Text=="嗯","manual interjection");
        Check(align.Timed([new(0,0,"嗯")]).Length==0,"skip hesitation");
        var translated=MediaTools.MatchTranslation([new(0,1,"一"),new(1,2,"二"),new(2,3,"三")],
            [new(.1,1.2,"First"),new(1.25,1.7,"and"),new(1.75,2,"second"),new(2,3,"third")]);
        Check(translated.Select(c=>c.Text).SequenceEqual(["一\nFirst","二\nand second","三\nthird"]),"unique translated words");
        float[] rms=Enumerable.Repeat(-15f,5000).ToArray();
        Array.Fill(rms,-85,2134,12);
        Check(SpeechNative.WindowEnd(0,800000,rms)==2140*160,"quiet chunk boundary");
        string ByteString(params byte[] value)=>System.Text.Encoding.Latin1.GetString(value);
        var words=SpeechNative.DecodeTokens("击 record",[(ByteString(0xe5,0x87),2,4),(ByteString(0xbb),4,8),(" re",10,18),("cord",19,28)],1,1,0,.28);
        Check(words.Length==2&&words[0].Text=="击"&&words[0].Start==1.02&&words[0].End==1.08&&words[1].Text=="record",
            "byte-fragment UTF-8 and subwords");
        Console.WriteLine("PASS token boundaries, spacing, interjections, numeral fixes, pauses and bilingual assignment");
    }

    internal static async Task WordsAsync(string folder,string model,string? chinese)
    {
        var tools=MediaTools.Find();
        string speech=Path.Combine(folder,"本机语音测试.mp4");
        await FF("-f","lavfi","-i","color=black:s=320x180:r=30:d=6","-f","lavfi","-i",
            "flite=text='This is the first recording. Welcome to the new Windows application.':voice=slt",
            "-c:v","libx264","-c:a","aac","-af","apad","-t","6",speech);
        var movie=Movie.From(new(await tools.ProbeAsync(speech),[]));
        CaptionRules(movie);
        var (en,_)=await tools.TranscribeAsync(movie,model,"en",false,false,null,default);
        Check(en.WordTiming&&en.Words.Length>7&&en.Levels.Length==600,"native tokens: "+string.Join(" ",en.Words.Select(c=>c.Text)));
        var result=new SpeechCaptions(en,movie).Automatic();
        var text=string.Join(" ",result.Select(c=>c.Text));
        Check(text.Contains("recording",StringComparison.OrdinalIgnoreCase) && result.All(c=>c.Start>=0 && c.End<=6),
            "speech recognition: "+text);
        Console.WriteLine($"PASS local Whisper: {en.Words.Length} words, {result.Length} lines. "+text);
        await WordTools(folder,speech,model);
        if(chinese==null)return;
        string mandarin=Path.Combine(folder,"中文分词测试.mp4");
        await FF("-f","lavfi","-i","color=black:s=320x180:r=30","-i",chinese,"-c:v","libx264","-c:a","aac","-shortest",mandarin);
        var example=Movie.From(new(await tools.ProbeAsync(mandarin),[]));
        var (cn,translations)=await tools.TranscribeAsync(example,model,"zh",true,false,null,default);
        string raw=Transcript.Join(cn.Words);
        Check(cn.WordTiming&&cn.Words.Length>10&&raw.Contains("点击")&&raw.Contains("字幕")&&!raw.Contains('\uFFFD'),"Chinese tokens: "+raw);
        Check(cn.Words.All(w=>w.Start>=0&&w.End<=example.Length&&w.Start<w.End)&&
            cn.Words.SequenceEqual(cn.Words.OrderBy(w=>w.Start)),"Chinese timestamps");
        var cues=MediaTools.MatchTranslation(new SpeechCaptions(cn,example).Automatic(),translations);
        Check(cues.Any(c=>c.Text.Contains('\n')),"bilingual token pass");
        Check(string.Concat(cues.Select(c=>CaptionText.Lines(c.Text).secondary)).Replace(" ","")==
            string.Concat(translations.Select(t=>t.Text)).Replace(" ",""),"translation duplicated or dropped");
        Console.WriteLine($"PASS Chinese Whisper: {cn.Words.Length} words, {cues.Length} lines. "+string.Join(" · ",cues.Select(c=>c.Text)));
    }

    private static async Task WordTools(string folder,string path,string model)
    {
        var host=await UiChecks.OpenEditor();
        bool reduce=Sky.Reduce;Sky.Reduce=true;
        try
        {
            await host.LoadVideoAsync(path);
            await UiChecks.WaitFor(()=>host.Transport.IsEnabled,"speech fixture");
            host.Prefs.SpeechModel=Path.GetFullPath(model);
            var session=new AssistantSession(host,folder,false);
            async Task<System.Text.Json.JsonElement> Call(string name,object args)=>
                AgentJson.Data((await session.Call(name,AgentJson.Data(args),default)).Value);
            await Call("timeline_get",new{});
            var transcript=await Call("audio_transcribe",new{language="en-US",fromWord=0});
            string analysisId=transcript.Text("analysisId");
            Check(transcript.Text("granularity")=="word"&&transcript.List("words").Length>=8,"live MCP tokens");
            var second=await Call("audio_transcribe",new{analysisId,fromWord=4});
            Check(second.Flag("reused")&&second.List("words")[0].Number("i")==4,"pinned word ids");
            var detail=await Call("audio_analyze_edits",new{analysisId,includeWords=true,includeWaveform=true});
            Check(detail.Flag("reused")&&detail.List("words").Length==transcript.List("words").Length,"cross-tool reuse");
            await Call("marker_add",new{start=.3,name="词序不变"});
            var cue=await Call("subtitles_set_from_words",new{analysisId,cues=new[]{new{from=0,to=2,secondary="开头"}}});
            Check(cue.Number("count")==1&&host.Document!.Subtitles()[0].Text.EndsWith("\n开头"),"live partial word caption");
            var cut=new{analysisId,wordRanges=new[]{new{from=1,to=2}}};
            var preview=await Call("audio_preview_cuts",cut);
            var applied=await Call("timeline_cut",cut);
            Check(preview.Number("duration")==applied.Number("duration")&&session.Undo()&&host.Document!.Subtitles().Length==0,
                "live token edit preview and one undo");
            Console.WriteLine("PASS timed transcription, paged reads, stale checking, word cue and cut on a real model");
        }
        finally{Sky.Reduce=reduce;host.Close();}
    }
}
