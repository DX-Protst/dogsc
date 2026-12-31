using System.IO;
using static DogSC.Windows.Fixtures;

namespace DogSC.Windows;

internal static class MovieTests
{
    public static async Task RunAsync(string root, RecordedTake take, bool hardware)
    {
        string folder = Directory.CreateDirectory(Path.Combine(root,"工程测试 & one")).FullName;
        string FileAt(string name) => Path.Combine(folder,name);
        var tools = MediaTools.Find();
        string next = FileAt("第二段.mp4");
        await FF("-f","lavfi","-i","color=green:s=320x240:r=60:d=2","-c:v","libx264",next);
        var other = new Footage(await tools.ProbeAsync(next),[]);
        var movie = new Movie([Scene.Full(take.Media,take.Markers)],new(ClickRings:true){Pointer=new(Tint:"FFE74D",ClickOpacity:1,ClickScale:2)},new());
        var captions = Subtitles.Parse("1\n00:00:00,200 --> 00:00:01,600\n上午好！\nHello\n\n2\n00:00:02,000 --> 00:00:02,700\n第二行\n");
        Check(captions.Length == 2 && captions[0].Text == "上午好！\nHello", "bilingual SRT");
        movie = movie.WithSubtitles(captions);
        var split = movie.Split(1).Split(2);
        Check(split.Scenes.Length == 3 && split.Subtitles().Length == 2 && split.Markers().Single().Marker.Time == .6,
            "split and subtitle join");
        var edited = split.Delete(1);
        Check(edited.Length == 2 && edited.Subtitles().Last().Start == 1 && edited.Subtitles()[0].End == 1, "ripple");
        var ripple = movie.Remove([new(1,1.75),new(1.5,2)]);
        Check(edited.Subtitles().SequenceEqual(ripple.Subtitles()),"merge cuts");
        var moved = edited.Move(0,1);
        Check(Math.Abs(moved.Markers().Single().Marker.Time - 1.6) < 1e-6, "marker after moving");
        edited = edited.Append(Scene.Full(other));
        edited = edited.Update(2,edited.Scenes[2].Edit with {Speed = 2});
        Check(edited.Locate(2.5).Source == 1 && edited.Length == 3,"retimed clock");
        string title = FileAt("教程.dogscwin");
        await ProjectFile.SaveAsync(edited,title);
        var reopened = await ProjectFile.OpenAsync(title,tools);
        Check(reopened.Length == 3 && reopened.Scenes.Length == 3 && reopened.Subtitles().SequenceEqual(edited.Subtitles()) &&
            reopened.Scenes[0].Source.Clicks.Length == 1 && reopened.Scenes[1].Source.CameraOffset == -.15 &&
            reopened.Markers().Count() == 1, "round trip local project");
        Check(!File.ReadAllText(title).Contains(root),"portable paths");
        string subFile = FileAt("字幕.srt");
        await Subtitles.SaveAsync(subFile,reopened.Subtitles());
        var parsed = await Subtitles.ReadAsync(subFile,default);
        Check(parsed.Length == 2 && parsed.Zip(reopened.Subtitles()).All(pair => pair.First.Text == pair.Second.Text &&
            Math.Abs(pair.First.Start-pair.Second.Start)<.00051 && Math.Abs(pair.First.End-pair.Second.End)<.00051),"SRT round trip");
        Console.WriteLine("PASS split, ripple, join, reorder, 2x speed, portable project and SRT");

        var options = new ExportOptions(Encoder: EncoderKind.Software);
        string output = FileAt("教程.mp4");
        await tools.RenderAsync(reopened,options,output,null,default);
        var clip = await tools.ProbeAsync(output);
        Check(clip is { HasAudio:true, Fps:30, Width:640, Height:360 } && Math.Abs(clip.Duration-3)<.04,"rendered movie");
        var frames = await FF("-i",output,"-an","-vf","select='eq(n,6)+eq(n,20)+eq(n,59)+eq(n,60)+eq(n,78)'",
            "-fps_mode","passthrough","-pix_fmt","rgb24","-f","rawvideo","pipe:1");
        int Color(int n,int x,int y,int ch) => frames[((n*360+y)*640+x)*3+ch];
        Check(Color(0,300,70,2)>190 && Color(1,565,302,0)>180 && Color(1,565,302,2)<70,
            "blue screen and red camera");
        Check(Color(2,300,80,2)>190 && Color(3,300,80,1)>90 && Color(4,300,80,2)<80,"frame-exact transition");
        int bright=0,gold=0;
        for(int y=0;y<360;y++) for(int x=0;x<640;x++)
        {
            if(y>=260 && x>110 && x<500 && Color(1,x,y,0)>190 && Color(1,x,y,1)>190) bright++;
            if(y<260 && x<320 && Color(1,x,y,0)>130 && Color(1,x,y,1)>130 && Color(1,x,y,2)<180) gold++;
        }
        Check(bright>30,"caption pixels missing");
        Check(gold>5,"click ring pixels missing");
        var plain=Movie.From(take.Media) with{View=new(Zoom:1,Camera:false,ClickRings:true)};
        var plainFile=FileAt("默认蓝色点击圈.mp4");
        await tools.RenderAsync(plain,options,plainFile,null,default);
        var blue=await FF("-i",plainFile,"-an","-vf","select='eq(n,18)'","-frames:v","1","-pix_fmt","rgb24","-f","rawvideo","pipe:1");
        Check(Enumerable.Range(0,blue.Length/3).Count(i=>blue[i*3]<60&&blue[i*3+1]>30&&blue[i*3+2]>165)>12,
            "default blue ring on simple, uncaptioned clip");
        float[] mixed = await DecodeAudio(output);
        Check(Level(mixed,.34)>.08 && Level(mixed,1.44)>.08 && Level(mixed,2.4)<.002,"ripple audio alignment");
        Console.WriteLine("PASS real H.264, camera composite, timed Chinese subtitle, click ring and decoded frame/audio checks");

        var micOnly = edited with {Sound=edited.Sound with {SystemVolume=0}};
        var m4a = FileAt("麦克风.m4a");
        await tools.RenderAsync(micOnly,new(Format:FormatKind.Audio),m4a,null,default);
        var voice = await DecodeAudio(m4a);
        Check(Level(voice,.34)<.002 && Level(voice,.84)>.08 && Level(voice,2.4)<.002,"independent volume");
        string extra = FileAt("旁白.wav");
        await FF("-f","lavfi","-i","sine=frequency=500:sample_rate=48000:duration=0.5",extra);
        var mixedIn = Movie.From(other) with {Sound = new(ExtraAudio:extra,ExtraStart:.3)};
        string voiceOut = FileAt("带旁白.mp4");
        await tools.RenderAsync(mixedIn,options,voiceOut,null,default);
        float[] delayed = await DecodeAudio(voiceOut);
        Check(Level(delayed,.05)<.002 && Level(delayed,.5)>.01 && Level(delayed,1)<.002,"extra audio offset");
        string tiny = FileAt("只要一帧.mp4");
        await tools.RenderAsync(Movie.From(other).Keep([new(other.Video.Duration-1d/60,other.Video.Duration)]),options,tiny,null,default);
        Check(Math.Abs((await tools.ProbeAsync(tiny)).Duration - 1d/60) < .001,"one frame render");
        Console.WriteLine("PASS independent system/mic mix, AAC-only, offset voice track and one-frame export");
        await ExportTests.RunAsync(folder);
        if (hardware)
        {
            foreach (var format in new[] {FormatKind.H264,FormatKind.Hevc})
            {
                var setting = new ExportOptions(format, FrameRate:60);
                var result = await tools.RenderAsync(reopened,setting,FileAt($"GPU-{format}.mp4"),null,default);
                Console.WriteLine($"PASS {format} multi-part 60 fps using {result.Encoder}, fallback={result.Fallback}");
            }
        }
    }
}
