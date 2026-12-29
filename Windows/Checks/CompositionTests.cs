using System.Diagnostics;
using System.IO;
using SkiaSharp;
using static DogSC.Windows.Fixtures;

namespace DogSC.Windows;

internal static class CompositionTests
{
    public static InputTrack Input()
    {
        var points=Enumerable.Range(0,31).Select(i=>new PointerFrame(i/30d,.08+.57*i/30d,
            .56+.02*Math.Sin(Math.PI*i/30),PointerRole.Arrow,i==30,i==30)).ToList();
        points.Add(new(1.2,.65,.56,PointerRole.Hand));
        points.Add(new(1.9,.65,.56,PointerRole.Hand));
        points.Add(new(2,.64,.55,PointerRole.IBeam));
        points.Add(new(2.12,.64,.55,PointerRole.Hidden));
        return new(points.ToArray(),[new(.2,HintKind.Typing),new(.6,HintKind.Typing),new(1.8,HintKind.Save)]);
    }

    public static Movie Decorate(Clip clip,string? cam=null)
    {
        var source=new Footage(clip,[new(1,.65,.56)],Camera:cam,Input:Input());
        var view=new Layout(Zoom:1.66,Inset:.095,Background:"061027",ClickRings:true,CaptionSize:.044)
        {
            Decor=new(Backdrop.Fluid,"102755","64E0FF",Intensity:.92,Frame:Mockup.Mac,Radius:14,Shadow:.75),
            Pip=new(Shape.Circle,Shadow:.8,Border:4),Pointer=new(Style:PointerStyle.Puppy,Size:2.5,Tint:"FFC848"),
            Caption=new(Margin:.08,Alpha:.81),Opening=new(false)
        };
        return new Movie([Scene.Full(source)],view,new())
        {
            Name="DogSC · 合成测试",
            Items=[new(ElementKind.Title,.05,1.16,new(.09,.19,.55,.2))
                {Title=new(Heading.Chapter,"01   /   开场",Size:80,Shadow:.8,BoxOpacity:.8),Transition=new(Animation.Rise,Animation.Fade)},
                new(ElementKind.Tilt,1.18,2.88,UnitRect.Full)
                {Lens=new(Amount:1.14,X:.54,Y:.5,Pitch:13,Yaw:-28,Roll:-5,Perspective:.74,EaseIn:.53,EaseOut:.40,MotionBlur:.68,Depth:.88,Direction:-26,Vignette:.43)},
                new(ElementKind.Spotlight,2.55,2.95,new(.15,.2,.24,.27)){Radius=22,Strength=.7},
                new(ElementKind.Blur,2.1,2.5,new(.6,.24,.3,.35)) {Strength=.8}]
        }.WithSubtitles([new(.12,1.38,"把鼠标移到这里\nMove the pointer here"),new(1.48,2.88,"检查画面与声音")]);
    }
    public static async Task RunAsync(string root,string? preview)
    {
        var tools=MediaTools.Find();
        string FileAt(string file)=>Path.Combine(root,file);
        if(preview!=null)Directory.CreateDirectory(preview);
        var input=Input();
        var track=new PointerTrajectory(input.Pointer);
        Check(track.At(1) is {Down:true} click&&Math.Abs(click.X-.65)<.000001&&track.At(.5)!.Value.X>.4&&track.At(2.2)==null,"trajectory, click and hiding");
        Check(Math.Abs(PointerTrajectory.PressScale(.08)-.82)<.001&&Math.Abs(PointerTrajectory.PressScale(.26)-1)<.001,"press");
        string src=FileAt("运动 & 画面.mp4"),cam=FileAt("镜头.mp4");
        await FF("-f","lavfi","-i","testsrc2=s=640x360:r=30:d=3","-f","lavfi","-i","sine=frequency=680:sample_rate=48000:duration=3","-c:v","libx264","-c:a","aac","-shortest",src);
        await FF("-f","lavfi","-i","color=red:s=320x180:r=30:d=2.5","-c:v","libx264",cam);
        await input.SaveAsync(src);
        Check(InputTrack.Read(src) is {} t&&t.Pointer.Length==input.Pointer.Length&&t.Beats.SequenceEqual(input.Beats),"recording sidecar");
        var movie=Decorate(await tools.ProbeAsync(src),cam);
        var scene=movie.Scenes[0];
        var groups=scene.Edit.HintBlocks;
        Check(groups.Length==2&&groups[0].End==groups[1].Start,"hint grouping");
        var edited=movie.Freeze(1.5,.5);
        Check(edited.Length==3.5&&edited.Scenes[1].Edit.FreezeAt==1.5&&edited.Items.Last().Start==2.6,"ripple freeze");
        var file=FileAt("画面.dogscwin");
        await ProjectFile.SaveAsync(edited,file);
        Check(!File.ReadAllText(file).Contains(root),"portable assets");
        var opened=await ProjectFile.OpenAsync(file,tools);
        Check(opened.View==edited.View&&opened.Items.SequenceEqual(edited.Items)&&opened.Scenes[1].Edit.FreezeAt==1.5,"composition round trip");
        var motion=new SceneCamera(movie,0);
        var pose=motion.At(1.95,640,360);
        var xy=pose.Project(.65,.56);
        var point=pose.Unproject(xy.X,xy.Y);
        Check(point.HasValue&&Math.Abs(point.Value.X-.65)<.0001&&Math.Abs(point.Value.Y-.56)<.0001,"projective inverse");
        Console.WriteLine("PASS smooth pointer, hot spot, groups, freeze, perspective and style round trip");
        using(var surface=SKSurface.Create(new SKImageInfo(800,480)))
        {
            var c=surface.Canvas;c.Clear(new SKColor(0xffd6e2f8));
            foreach(var style in Enum.GetValues<PointerStyle>())
                foreach(var role in Enum.GetValues<PointerRole>().Where(r=>r!=PointerRole.Hidden))
                {
                    using var sprite=PointerArt.Sprite(style,false,role);
                    PointerArt.Draw(c,sprite,new(28+(int)style*78,24+(int)role*80),54,0);
                }
            if(preview!=null)
            {
                using var snap=surface.Snapshot();using var data=snap.Encode(SKEncodedImageFormat.Png,100);
                File.WriteAllBytes(Path.Combine(preview,"cursors.png"),data.ToArray());
            }
        }
        var watch=Stopwatch.StartNew();
        var output=FileAt("合成教学.mp4");
        var result=await tools.RenderAsync(movie,new(Encoder:EncoderKind.Software),output,null,default);
        var clip=await tools.ProbeAsync(output);
        Check(clip.HasAudio&&Math.Abs(clip.Duration-3)<.02,"composited stream");
        var frames=await FF("-i",output,"-an","-vf","select='eq(n,25)+eq(n,59)+eq(n,85)'","-fps_mode","passthrough","-pix_fmt","rgb24","-f","rawvideo","pipe:1");
        Check(frames.Length==640*360*3*3,"decode size");
        int P(int i,int x,int y,int channel)=>frames[((i*360+y)*640+x)*3+channel];
        Check(P(0,557,286,0)>180&&P(0,557,286,1)<80,"picture-in-picture color");
        int bright=0;
        for(int x=130;x<510;x++)for(int y=282;y<335;y++)
            if(P(0,x,y,0)>185&&P(0,x,y,1)>185&&P(0,x,y,2)>185)bright++;
        Check(bright>40,"bilingual caption");
        Check(Enumerable.Range(265,230).Any(x=>Enumerable.Range(0,3).Any(ch=>P(2,x,200,ch) is >55 and <120)),
            "spotlight should darken, not replace, the background");
        Console.WriteLine($"PASS 90 frames, 3D/blur, animated captions/title, click, camera, keyboard and audio ({watch.Elapsed.TotalSeconds:F2}s)");
        if(preview!=null)
        {
            File.Copy(output,Path.Combine(preview,"demo.mp4"),true);
            foreach(int frame in new[]{25,59,85})
                File.WriteAllBytes(Path.Combine(preview,"compose-"+frame+".png"),await FF("-i",output,"-vf",$"select='eq(n,{frame})'","-frames:v","1","-f","image2pipe","-c:v","png","pipe:1"));
        }
        string freeze=FileAt("定格.mp4");
        await tools.RenderAsync(opened,new(Encoder:EncoderKind.Software),freeze,null,default);
        var audio=await DecodeAudio(freeze);
        Check(Level(audio,1.25)>.01&&Level(audio,1.67)<.002&&Level(audio,2.2)>.01,"freeze audio");
        Check(Math.Abs((await tools.ProbeAsync(freeze)).Duration-3.5)<.04,"freeze duration");
        string screenshot=FileAt("插图.png");
        await FF("-f","lavfi","-i","color=yellow:s=360x640","-frames:v","1",screenshot);
        var still=Movie.From(new(await tools.ProbeAsync(screenshot),[])).Keep([new(0,.2)]);
        var portrait=FileAt("静止图.mp4");
        await tools.RenderAsync(still,new(Encoder:EncoderKind.Software),portrait,null,default);
        Check((await tools.ProbeAsync(portrait)) is {Width:360,Height:640,Duration:>.19 and <.21},"still");
        Console.WriteLine("PASS still image, portrait, freeze time and silence boundaries");
    }
}
