using System.Diagnostics;
using System.IO;
using SkiaSharp;
using static DogSC.Windows.Fixtures;

namespace DogSC.Windows;

internal static class MotionAndAudioTests
{
    internal const string Template="""
        <!doctype html><meta charset="utf-8"><meta name="dogsc-duration" content="1.2">
        <script type="application/json" id="dogsc-params">{"标题":"收藏到相册","主色":"#174FAE","页码":1,"标记":true}</script>
        <style>
        *{box-sizing:border-box} body{margin:0;font-family:'Microsoft YaHei UI',sans-serif}
        section{position:absolute;top:26vh;left:9vw;width:38vw;height:21vh;padding:2.4vh;border-radius:2.5vh;
          background:#fff;display:flex;align-items:center;gap:1.4vw;box-shadow:0 .8vw 1.6vw #0004}
        aside{background:var(--主色);border-radius:2vh;color:white;width:12vh;line-height:12vh;text-align:center;font-size:5vh;font-weight:700}
        .h{font-size:5vh;color:#10203c;font-weight:bold}.small{font-size:3.35vh;color:#576680;margin-top:1vh}
        #cursor{position:absolute;top:65vh;left:10vw;height:10vh;width:8vw;background:#00ff00;animation:move 1s linear both}
        #script{position:absolute;left:5vw;top:80vh;width:9vw;height:10vh;background:#ff0000}
        @keyframes move{to{transform:translateX(70vw)}}
        </style>
        <body><section><aside>01</aside><div><div class=h data-param="标题" data-name="步骤标题" data-split>收藏到相册</div>
        <div class=small>把喜欢的风景留在一起</div></div></section>
        <div id=cursor></div><div id=script></div>
        <script>window.dogsc={seek(t){document.getElementById('script').style.left=50*t+'vw'}};</script></body>
        """;
    internal static async Task Html(string root,string? preview)
    {
        string path=Path.Combine(root,"相册测试.dmhtml");
        await File.WriteAllTextAsync(path,Template);
        var doc=await MotionDocument.ReadAsync(path,default);
        Check(doc.Seconds==1.2&&doc.Script&&!MotionDocument.Allowed(doc),"motion metadata or default script");
        var e=new Element(ElementKind.Html,0,1.2,UnitRect.Full){File=path,Radius=0,Shadow=0,Width=0};
        var first=await MotionDocument.RenderAsync(e,.3,640,360,true,default);
        if(preview!=null)File.WriteAllBytes(Path.Combine(preview,"motion-test.png"),first.Png);
        using(var pixels=SKBitmap.Decode(first.Png))
        {
            Console.WriteLine($"HTML {pixels.Width}x{pixels.Height} alpha {pixels.GetPixel(0,0).Alpha} green {pixels.GetPixel(218,251)} red {pixels.GetPixel(42,310)}");
            Check(pixels.Width==640&&pixels.Height==360&&pixels.GetPixel(0,0).Alpha<5,"HTML alpha");
            Check(pixels.GetPixel(218,251).Green>245&&pixels.GetPixel(42,310).Red>245,"CSS seek / untrusted script must stay inert");
        }
        var title=first.Info!.Nodes.Single(n=>n.Name=="步骤标题");
        Check(title.Text=="收藏到相册"&&title.Color=="10203C"&&title.Box.W>0&&first.Info.Fields.Length==4,"motion hit test and declared fields");
        MotionDocument.Allow(doc,true);
        var edited=e with{Html=new([new("主色","#AC0000")],[new(title.Key,"完成了","A34213",Bold:true)])};
        var second=await MotionDocument.RenderAsync(edited,.9,640,360,true,default);
        if(preview!=null)File.WriteAllBytes(Path.Combine(preview,"motion-edited.png"),second.Png);
        using(var pixels=SKBitmap.Decode(second.Png))
        {
            Check(pixels.GetPixel(479,251).Green>245&&pixels.GetPixel(305,310).Red>245&&pixels.GetPixel(42,310).Alpha<5,"script seek or CSS seek");
            Check(second.Info!.Nodes.Single(n=>n.Key==title.Key).Text=="完成了","node update");
        }
        Check(await File.ReadAllTextAsync(path)==Template,"template modified");
        var tools=MediaTools.Find();
        string original=Path.Combine(root,"background.mp4");
        await FF("-f","lavfi","-i","color=c=blue:s=640x360:r=30:d=1.2","-c:v","libx264",original);
        var film=Movie.From(new(await tools.ProbeAsync(original),[])).Add(edited);
        string project=Path.Combine(root,"motion.dogscwin"),output=Path.Combine(root,"motion.mp4");
        await ProjectFile.SaveAsync(film,project);
        var reopened=await ProjectFile.OpenAsync(project,tools);
        Check(reopened.Items[0]==edited&&reopened.Items[0].Html.Nodes[0].Text=="完成了","motion project");
        var main=reopened.TransferToMain(0,0,null);
        var mainPath=Path.Combine(root,"main-motion.dogscwin");
        await ProjectFile.SaveAsync(main,mainPath);
        var mainClip=await ProjectFile.OpenAsync(mainPath,tools);
        Check(mainClip.Scenes.Length==2&&mainClip.PrimaryMotion(0)?.Html.Nodes.Single().Text=="完成了"&&
            mainClip.Items.Length==0&&mainClip.HasHtml,"main-track HTML round trip");
        var primaryPixels=await tools.ExactAsync(mainClip,mainClip.Locate(.3),640,360,default);
        Check(primaryPixels[(251*640+218)*4+1]>240&&primaryPixels[0]<10,"CSS movement on primary card");
        var splitMain=mainClip.Split(.2);
        var offsetPixels=await tools.ExactAsync(splitMain,splitMain.Locate(.3),640,360,default);
        Check(offsetPixels[(251*640+218)*4+1]>240,"HTML content keeps source time after split");
        var raised=mainClip.TransferToOverlay(0,0,false);
        Check(raised.Scenes.Length==1&&raised.Items.Single().Html.Nodes[0].Text=="完成了","motion returned to overlay");
        var watch=Stopwatch.StartNew();
        await tools.RenderAsync(reopened,new(Encoder:EncoderKind.Software),output,null,default);
        var raw=await FF("-i",output,"-an","-pix_fmt","rgb24","-f","rawvideo","pipe:1");
        Check(raw.Length==640*360*3*36,"motion frame count");
        int worst=0;
        for(int n=0;n<30;n++)
        {
            int index=(n*360+251)*640*3;
            int left=Enumerable.Range(0,640).FirstOrDefault(x=>raw[index+x*3+1]>190,-1000);
            int expected=(int)Math.Round((.10+.7*n/30)*640);
            worst=Math.Max(worst,Math.Abs(left-expected));
            Check(raw[index+2]>218,"template must be transparent");
        }
        Console.WriteLine($"HTML export 36 frames in {watch.Elapsed.TotalSeconds:F2}s, max motion error {worst}px");
        Check(worst<4,"stale CSS frames");
        MotionDocument.Allow(doc,false);
        Console.WriteLine("PASS HTML motion, CSS seek, disabled page scripts, trusted template, element edits, alpha and export");
    }
    internal static async Task Mix(string root)
    {
        string path=Path.Combine(root,"voice1.wav"),video=Path.Combine(root,"mono-film.mp4");
        await FF("-f","lavfi","-i","sine=f=440:d=0.65:r=48000",path);
        await FF("-f","lavfi","-i","color=c=green:r=30:d=3:s=256x144","-c:v","libx264",video);
        var tools=MediaTools.Find();var clip=await tools.ProbeAsync(video);
        var original=Movie.From(new(clip,[new(1,.65,.56)],Input:CompositionTests.Input()));
        var command=new ExportOptions(FormatKind.Audio);
        async Task<float[]> Read(Movie m,string name)
        {
            string output=Path.Combine(root,name+".m4a");
            await tools.RenderAsync(m,command,output,null,default);
            var pcm=await DecodeAudio(output);
            Check(Math.Abs(pcm.Length/48000d-m.Length)<.045,"mix duration");
            return pcm;
        }
        var music=new Element(ElementKind.Music,.3,2.62,UnitRect.Full){File=path,SourceIn=.24,Audio=new(.8,.8,.45,true)};
        var mix=original.Split(1).Split(1.9).Add(music);
        var raw=await Read(mix,"mix-envelope");
        float mid=Level(raw,1.22);
        Check(mid>.035&&Level(raw,.1)<.001&&Level(raw,2.7)<.001,"mix bounds");
        Check(Level(raw,.36)<mid*.2&&Level(raw,2.54)<mid*.22&&Level(raw,.98)>mid*.72&&Level(raw,1.89)>mid*.75,"loop/fade across picture cuts");
        var narration=new Element(ElementKind.Narration,1.45,2.2,UnitRect.Full){File=path,Audio=new(Gain:.35,Pan:.15,Voice:true),Speed=1.5};
        var multi=mix.Set(0,music with{Muted=true}).Add(narration) with{Sound=new(){Adaptive=true}};
        raw=await Read(multi,"adaptive-mix");
        Check(Level(raw,.7)<.001&&Level(raw,1.54)>.015&&Level(raw,2.06)<.001,"narration, adaptive level, speed and muted BGM");
        await TemplateAudio(root,original,tools,Read);
        var fx=new SoundFx(true,true,true);
        var effectFilm=original with {Sound=new(){Fx=fx}};
        var score=Feedback.Score(effectFilm);
        Check(score.Length>=4,"motion, click, two typing gestures");
        var onlyKeys=original with {Sound=new(){Fx=new(Typing:true)}};
        Check(Feedback.Score(onlyKeys).Length==2,"shortcut must not trigger typing sound");
        var keyCut=onlyKeys.Scenes[0].Edit;
        var silent=onlyKeys.Update(0,keyCut with{HintBlocks=keyCut.HintBlocks.Select(k=>k with{Muted=true}).ToArray()});
        Check(!silent.HasAudio,"muted typing must not create artificial sound");
        raw=await Read(onlyKeys,"typing");
        Check(Level(raw,.185,.1)>.002&&Level(raw,.58,.1)>.002&&Level(raw,1.78,.15)<.001,"typing timestamps");
        for(int ch=0;ch<3;ch++)for(int style=0;style<ch+2;style++)
        {
            var file=Path.Combine(root,$"fx{ch}-{style}.wav");
            Feedback.Demo(ch,style,.5,file);
            Check((await DecodeAudio(file)).Max(Math.Abs)>.004,"missing feedback voice");
        }
        foreach(var (key,_,duration) in Soundtrack.Library)
        {
            var file=Soundtrack.Get(key);Check(Math.Abs(await tools.AudioDurationAsync(file,default)-duration)<.025,"bundled duration");
        }
        var f=effectFilm.Add(music with{File=Soundtrack.Get("wind")});
        string project=Path.Combine(root,"mix-portable.dogscwin");
        await ProjectFile.SaveAsync(f,project);
        Check((await File.ReadAllTextAsync(project)).Contains("dogsc-sound:wind"),"music references version");
        var opened=await ProjectFile.OpenAsync(project,tools);
        Check(opened.Items[0].File==Soundtrack.Get("wind")&&opened.Sound==f.Sound,"reopen mix");
        await Read(opened,"feedback");
        Console.WriteLine("PASS mix with in/out, fades, looping across splits, narration, 9 feedback voices, gesture muting, 4 bundled tracks, project reopen");
    }

    private static async Task TemplateAudio(string root,Movie original,MediaTools tools,Func<Movie,string,Task<float[]>> read)
    {
        string wave=Path.Combine(root,"模板采样.wav"),file=Path.Combine(root,"滑入标题.dmhtml");
        await FF("-f","lavfi","-i","sine=f=675:d=0.18:r=24000",wave);
        string score="""
            <meta name="dogsc-duration" content="1.9">
            <script type="application/json" id="dogsc-samples">{"custom":"data:audio/wav;base64,DATA"}</script>
            <script type="application/json" id="dogsc-sound">[
              {"type":"custom","at":0.2,"volume":0.9},
              {"type":"mark","at":0.72,"volume":1},
              {"type":"push.deep","at":1.02,"volume":0.9,"rate":1.25}
            ]</script>
            """;
        await File.WriteAllTextAsync(file,score.Replace("DATA",Convert.ToBase64String(await File.ReadAllBytesAsync(wave))));
        var doc=await MotionDocument.ReadAsync(file,default);
        Check(doc.Sound!=null&&File.Exists(doc.Sound.File)&&!doc.Script,"inline WAV, gesture and legacy voice");
        var item=new Element(ElementKind.Html,.4,2.3,UnitRect.Full){File=file,MotionGain=.7};
        var overlay=original.Add(item).Split(.95);
        Check(overlay.HasAudio&&!MediaTools.SpeechSource(overlay,true).HasAudio,"template excluded from voice");
        var pcm=await read(overlay,"html-sound");
        Check(Level(pcm,.46)<.001&&Level(pcm,.65)>.025&&Level(pcm,1.13)>.005&&Level(pcm,1.63)>.004,"local score position across split");
        Check(!overlay.Set(0,item with{Muted=true}).HasAudio,"muted motion");
        var moved=original.Add(item).TransferToMain(0,0,null).Split(.6);
        Check(moved.SoundItems.Length==2&&Math.Abs(moved.SoundItems[1].SourceIn-.6)<.0001,"split score on source clock");
        pcm=await read(moved,"html-sound-main");
        Check(Level(pcm,.23)>.025&&Level(pcm,.73)>.005&&Level(pcm,1.65)<.001,"primary motion mix");
        var fast=original.Add(item with{Start=.1,End=1.1,SourceIn=.1,Speed=2});
        pcm=await read(fast,"html-speed");
        Check(Level(pcm,.15,.04)>.012&&Level(pcm,.8)<.001,"trim and double-rate sound");
        string project=Path.Combine(root,"动效声音.dogscwin");
        await ProjectFile.SaveAsync(moved,project);
        Check(!(await File.ReadAllTextAsync(project)).Contains("TemplateSounds"),"no derived path in saved project");
        string cached=doc.Sound!.File;
        if(!Path.GetFullPath(cached).StartsWith(Path.GetFullPath(root)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("outside test cache");
        File.Delete(cached);
        var opened=await ProjectFile.OpenAsync(project,tools);
        Check(opened.HasAudio&&File.Exists(cached)&&opened.SoundItems[0].Audio.Gain==.7,"rebuild sound on reopen");
        var attached=original.Add(item with{AttachedSound=wave,MotionGain=.3}).TransferToMain(0,0,null);
        string other=Path.Combine(root,"替换音效.dogscwin");
        await ProjectFile.SaveAsync(attached,other);
        var restored=await ProjectFile.OpenAsync(other,tools);
        Check(restored.SoundItems.Length==1&&restored.SoundItems.Single().File==wave&&restored.Files.Contains(wave),
            "external effect overrides embedded score without duplication");
        string copies=Path.Combine(root,"动效移交");
        var packaged=await MediaCopy.CollectAsync(restored,copies,default);
        Check(packaged.SoundItems.Single().File!.StartsWith(copies+Path.DirectorySeparatorChar)&&
            File.Exists(packaged.SoundItems.Single().File)&&!packaged.Files.Contains(wave),"collect attached sound with template");
        await File.WriteAllTextAsync(Path.Combine(root,"坏采样.html"),score);
        try{await MotionDocument.ReadAsync(Path.Combine(root,"坏采样.html"),default);throw new Exception("invalid sample accepted");}
        catch(InvalidDataException){}
        Console.WriteLine("PASS embedded template audio, custom WAV, palette, trim, speed, split, mute, transfer, reopen and external override");
    }
}
