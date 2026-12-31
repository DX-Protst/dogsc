using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using SkiaSharp;
using static DogSC.Windows.Fixtures;

namespace DogSC.Windows;

internal static class OpticsTests
{
    internal static async Task RunAsync(string root,string preview)
    {
        var tools=MediaTools.Find();
        string file=Path.Combine(root,"光学.png");
        await FF("-f","lavfi","-i","testsrc=size=640x360:rate=30:d=1","-frames:v","1",file);
        var film=Movie.From(new(await tools.ProbeAsync(file),[]));
        var canvas=Looks.Default() with{Zoom=1,Decor=new(Backdrop.Solid,Radius:0),Background="292929"};
        var source=film with{View=canvas};
        using var buffer=new PixelFrame(640,360);
        using var surface=buffer.Surface();
        byte[] Draw(FrameComposer composer,double t,string? name=null)
        {
            composer.Draw(surface,t,null);
            surface.Canvas.Flush();
            if(name!=null)
            {
                using var snap=surface.Snapshot();using var encoded=snap.Encode(SKEncodedImageFormat.Png,100);
                File.WriteAllBytes(Path.Combine(preview,$"glass-{name}.png"),encoded.ToArray());
            }
            return buffer.Bytes.ToArray();
        }
        using var raw=new FrameComposer(source,0,640,360);
        var normal=Draw(raw,.4);
        foreach(var kind in Enum.GetValues<Texture>().Skip(1))
        {
            var fx=new Optics(Texture:new(kind,.95,.74));
            var movie=source with{View=canvas with{Effects=fx}};
            using var composer=new FrameComposer(movie,0,640,360);
            var data=Draw(composer,.4,kind.ToString());
            var repeat=Draw(composer,.4);
            Check(data.SequenceEqual(repeat),$"{kind} stable on seek");
            var mean=data.Zip(normal,(a,b)=>Math.Abs(a-b)).Average();
            Check(mean>.11&&data.Take(28).SequenceEqual(normal.Take(28)),$"{kind} picture changes, background stable ({mean:F3})");
            if(kind is Texture.Crt or Texture.Vhs or Texture.Film)
                Check(!Draw(composer,1.5).SequenceEqual(data),kind+" animates");
            composer.MonitorEffects=Optics.Off;
            Check(Draw(composer,.4).SequenceEqual(normal),kind+" monitor bypass");
            Console.WriteLine($"PASS {kind}, mean absolute color change {mean:F3}");
        }
        var baseLook=new Optics(.67,-18,true,.3,.4,new(Texture.Crt),true);
        var adjusted=source with{View=canvas with{Effects=baseLook}};
        var zoom=new Element(ElementKind.Zoom,.5,2.5,UnitRect.Full){Lens=new(Amount:1.5,EaseIn:.33,EaseOut:.33,OwnVignette:true)};
        var range=new Element(ElementKind.ScreenEffect,2.6,2.9,UnitRect.Full){Effects=new(Texture:new(Texture.Vhs))};
        var complete=adjusted.Add(zoom).Add(range);
        var camera=new SceneCamera(complete,0);
        Check(!camera.Appearance(.1).Any&&camera.Appearance(1.1) is{Vignette:0,Depth:.67,Surface.Style:Texture.Crt}
            &&camera.Appearance(2.7).Surface.Style==Texture.Vhs,"shot inheritance, timed effects, explicit off");
        var middle=Glass.Blend(new(Texture.Crt),new(Texture.Vhs),.5);
        Check(middle.Power==0,"distinct textures pass through clean frame");
        string path=Path.Combine(root,"效果.dogscwin");
        await ProjectFile.SaveAsync(complete,path);
        var reopened=await ProjectFile.OpenAsync(path,tools);
        Check(reopened.View.Effects==baseLook&&reopened.Items[1].Effects==range.Effects,"persist optics");
        var remembered=complete.SetOptic(0,new(Depth:.47),EffectComponent.Depth)
            .SetOptic(0,new(Vignette:0),EffectComponent.Vignette);
        Check(remembered.LastEffects.Seed(new()) is {Depth:.47,OwnDepth:true,OwnVignette:true,Vignette:0},"independent default groups with explicit off");
        await ProjectFile.SaveAsync(remembered,path);
        var editor=await UiChecks.OpenEditor();
        await editor.LoadVideoAsync(path);
        Check(editor.Document!.LastEffects==remembered.LastEffects,"memo roundtrip");
        editor.Seek(1.25);editor.Inspect(Pane.Effects);
        await Task.Delay(680);UiChecks.SaveLayout(editor.Details,Path.Combine(preview,"effects-panel.png"),2);
        var before=editor.Document;
        editor.MonitorOptics(new(Texture:new(Texture.Vhs)));await Task.Delay(245);
        editor.MonitorOptics(Optics.Off);await Task.Delay(260);
        editor.MonitorOptics(null);
        Check(ReferenceEquals(before,editor.Document),"hover and compare leave movie untouched");
        editor.ApplyAllTextures(new(Texture.Macro,.75));
        Check(editor.Document.Items[0].Lens is {Texture.Style:Texture.Macro,Depth:.47},"spread only texture group");
        editor.UndoButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Check(editor.Document.Items[0].Lens.Texture==null,"spread one undo");
        editor.Seek(.22);editor.SelectEffectRange();
        Check(editor.Document.Items.Length==3&&editor.Document.Items[2].Kind==ElementKind.ScreenEffect&&
            Math.Abs(editor.Document.Items[2].End-2.6)<.0001,"range bounded at next");
        await Task.Delay(340);UiChecks.SaveLayout(editor.Details,Path.Combine(preview,"range-panel.png"),2);editor.Close();
        string export=Path.Combine(root,"光学.mp4");
        await tools.RenderAsync(reopened,new(),export,null,default);
        Check((await tools.ProbeAsync(export)).Duration>2.8,"export optics");
        Console.WriteLine("PASS inherited, local and range optics, animated shaders on a still image and saved export");
    }
}
