using System.IO;
using System.Text.Json;
using SkiaSharp;
using static DogSC.Windows.Fixtures;

namespace DogSC.Windows;

internal static class OverlayTests
{
    internal static async Task Run(MainWindow host,string root,string preview,string media,string picture)
    {
        var session=new AssistantSession(host,Path.Combine(root,"视频叠加"),false,[new(media),new(picture)]);
        async Task<JsonElement> Call(string name,object args)=>AgentJson.Data((await session.Call(name,AgentJson.Data(args),default)).Value);
        await Call("timeline_get",new{});
        var added=await Call("timeline_add_video",new{path="asset1",start=.5,maskShape="圆角矩形",maskCornerRadius=.23,cameraMode="videoInFront"});
        string id=added.Text("clipId");
        var entry=host.Document!.Items.Single();
        Check(entry.Bounds==UnitRect.Full&&entry.Framing is {CameraAbove:false,Radius:.23}&&entry.Shape==Shape.Rounded,
            "fitted video and placement appearance");
        await Call("timeline_update",new{changes=new[]{new{id,patch=new{maskShape="圆形",cameraMode="pictureInPicture",width=.32,x=.78,y=.76}}}});
        var shape=host.Document!.Items.Single();
        var inspect=(await Call("timeline_inspect",new{ids=new[]{id}})).List("items")[0];
        Check(inspect.Text("maskShape")=="圆形"&&inspect.Text("cameraMode")=="pictureInPicture"&&
            Math.Abs(inspect.Number("maskCornerRadius")-.23)<1e-6&&Math.Abs(shape.Bounds.H-16d/9*.32)<1e-6&&
            Math.Abs(shape.Bounds.CenterX-.78)<1e-6,"circle, remembered radius and center");
        await Call("timeline_add_sticker",new{path="asset2",start=1,end=2,x=.25,y=.38});
        var sticker=host.Document.Items.Last();
        Check(sticker.Bounds.W==.38&&Math.Abs(sticker.Bounds.CenterX-.25)<1e-6&&Math.Abs(sticker.Bounds.CenterY-.38)<1e-6,"sticker center");
        var filmed=host.Document with{Items=[shape with{Framing=shape.Framing! with{Scale=1.85,X=.34,Y=.72}}]};
        var saved=Path.Combine(root,"蒙版.dogscwin");
        await ProjectFile.SaveAsync(filmed,saved);
        var loaded=await ProjectFile.OpenAsync(saved,MediaTools.Find());
        Check(loaded.Items[0].Framing==filmed.Items[0].Framing&&loaded.Items[0].Shape==Shape.Circle,"mask saved");
        Check(session.Undo(),"combined overlay undo");

        var view=Looks.Default() with{Camera=true,CameraWidth=.14,Zoom=1,ShowCaptions=false,
            Pip=new(X:.5,Y:.5,Border:0),Opening=Opening.Default with{Enabled=false}};
        var fixture=Movie.From(new(await MediaTools.Find().ProbeAsync(media),[],Camera:media)) with{View=view};
        var framing=new VideoFraming(16d/9);
        var scene=VideoFraming.Set(entry,framing,16d/9,Shape.Circle,.4,.5,.5);
        using var backdrop=new SKBitmap(640,360);backdrop.Erase(SKColors.Black);
        using var screen=SKImage.FromBitmap(backdrop);
        using var red=new SKBitmap(100,100);red.Erase(SKColors.Red);
        using var camera=SKImage.FromBitmap(red);
        using var green=new SKBitmap(640,360);green.Erase(SKColors.Lime);
        using var clip=SKImage.FromBitmap(green);
        using var result=new SKBitmap(640,360,SKColorType.Bgra8888,SKAlphaType.Premul);
        using var surface=SKSurface.Create(result.Info,result.GetPixels(),result.RowBytes);
        foreach(bool above in new[]{true,false})
        {
            var target=fixture with{Items=[scene with{Framing=framing with{CameraAbove=above}}]};
            using var compositor=new FrameComposer(target,0,640,360);
            compositor.Draw(surface,1,screen,camera,_=>clip);
            surface.Canvas.Flush();
            var center=result.GetPixel(320,180);
            Check((above?center.Red:center.Green)>245&&result.GetPixel(400,180).Green>245&&result.GetPixel(430,290).Green<100,
                "rendered camera stacking and circular mask corners");
        }
        var framed=framing with{Scale=2,X=1,Y=1};
        var destination=framed.Cover(new(0,0,100,100),640,360);
        Check(Math.Abs(destination.Right-100)<.01&&Math.Abs(destination.Bottom-100)<.01,"framing reaches bottom right");
        var rate=VideoFraming.SetRate(scene,2,8);
        Check(rate.Speed*rate.Length==scene.Length,"rate keeps source range");
        var editor=await UiChecks.OpenEditor();
        var editPath=Path.Combine(root,"视频取景.dogscwin");
        await ProjectFile.SaveAsync(fixture with{Items=[loaded.Items[0] with{End=3.5}]},editPath);
        await editor.LoadVideoAsync(editPath);
        await UiChecks.WaitFor(()=>editor.Transport.IsEnabled,"mask inspector ready");
        editor.PickObject(new(SelectKind.Element,0),1);
        editor.OrderCamera(false);
        Check(editor.Document!.Items[0].Framing?.CameraAbove==false&&!editor.Prefs.OverlayCameraAbove,"manual camera order");
        await Task.Delay(300);
        UiChecks.SaveLayout(editor,Path.Combine(preview,"mask-overlay.png"));
        editor.Close();
        Console.WriteLine("PASS fitted video, sticker center, crop, mask, camera stacking, speed, inspector, undo and reopen");
    }
}
