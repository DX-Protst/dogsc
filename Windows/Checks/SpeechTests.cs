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
        if (model == null) return;
        string speech=Path.Combine(folder,"本机语音测试.mp4");
        await FF("-f","lavfi","-i","color=black:s=320x180:r=30:d=6","-f","lavfi","-i",
            "flite=text='This is the first recording. Welcome to the new Windows application.':voice=slt",
            "-c:v","libx264","-c:a","aac","-af","apad","-t","6",speech);
        var result=await tools.RecognizeAsync(Movie.From(new(await tools.ProbeAsync(speech),[])),model,"en",false,false,null,default);
        var text=string.Join(" ",result.Select(c=>c.Text));
        Check(text.Contains("recording",StringComparison.OrdinalIgnoreCase) && result.All(c=>c.Start>=0 && c.End<=6),
            "speech recognition: "+text);
        Console.WriteLine("PASS local Whisper: "+text);
    }
}
