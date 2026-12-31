using System.IO;
using static DogSC.Windows.Fixtures;

namespace DogSC.Windows;

internal static class CameraTests
{
    internal static async Task RunAsync(string root,string preview)
    {
        var tools=MediaTools.Find();
        string file=Path.Combine(root,"原片.mp4");
        await FF("-f","lavfi","-i","testsrc2=size=480x270:d=6:rate=30","-c:v","libx264",file);
        var clip=await tools.ProbeAsync(file);
        var source=new Footage(clip,[new(.68,.5,.5),new(1.44,.55,.52),new(2.71,.85,.5)],Input:new(
            [new(0,.5,.5),new(.68,.5,.5,Click:true),new(1.44,.55,.52,Click:true),new(1.99,.56,.45),
                new(2.4,.85,.5),new(2.71,.85,.5,Click:true),new(3.57,.85,.5),new(3.6,.85,.5),
                new(3.98,.03,.04),new(5,.5,.5)],[]));
        var m=Movie.From(source) with{View=Looks.Default() with{Zoom=2}};
        var cut=m.Split(.73).Split(1.45).Split(2.3).Split(3.92);
        var camera=new SceneCamera(m,0);
        var group=CameraPlan.For(cut);
        Check(group.Group(4).First==0&&group.Zooms.Length==1&&MainWindow.Motions(cut,3).Length==0,"single generated move over four cuts");
        var split=cut.Scenes.Select((s,i)=>new SceneCamera(cut,i)).ToArray();
        for(int i=0;i<360;i++)
        {
            double t=i/60d;
            var pos=cut.Locate(t);
            var a=camera.At(t,480,270);var b=split[pos.Index].At(pos.Local,480,270);
            Check(Math.Abs(a.Zoom.Scale-b.Zoom.Scale)+Math.Abs(a.Zoom.X-b.Zoom.X)+Math.Abs(a.Zoom.Y-b.Zoom.Y)<.0001,
                $"no framing change after cuts at {t}");
        }
        var quiet=camera.At(1.6,480,270).Zoom;
        Check(Math.Abs(quiet.X-.5)<.0001&&Math.Abs(quiet.Y-.5)<.0001&&Math.Abs(quiet.Scale-2)<.0001,"22% quiet zone");
        var moved=camera.At(3,480,270).Zoom;
        Check(Math.Abs(moved.X-.74)<.001&&Math.Abs(moved.Scale-2)<.0001,"pan the excess without pumping");
        var retract=camera.At(3.99,480,270).Zoom;
        double pivot=.5+(retract.X-.5)*retract.Scale/(2*(retract.Scale-1));
        Check(Math.Abs(pivot-.74)<.001,"return does not chase later input");
        var detached=group.Detach(3);
        Check(detached.Items.Length==1&&detached.Scenes.All(s=>s.Edit.DisableAutomatic),"detach whole move from any member");
        var pos2=detached.Locate(2.64);
        Check(new SceneCamera(detached,pos2.Index).At(pos2.Local,480,270).Zoom==split[pos2.Index].At(pos2.Local,480,270).Zoom,"detach preserves framing");
        var other=new Footage(clip with{Path=Path.Combine(root,"other.mp4")},[]);
        var left=m.Scenes[0].Slice(0,3.8);
        var splice=m with{Scenes=[left,Scene.Full(other)]};
        var returning=new SceneCamera(splice,1);
        Check(returning.At(.01,480,270).Zoom.Scale>1.01&&returning.At(.71,480,270).Zoom.Scale==1,"release survives a source boundary");
        var tilts=m with{View=m.View with{Zoom=1}};
        var tilt=new Element(ElementKind.Tilt,0,2,UnitRect.Full){Lens=new(LensMode.Follow,1.22,Pitch:6,Yaw:-12,Roll:176,Curve:Timing.Ease,InheritMotion:true)};
        var pair=tilts.Add(tilt).Add(tilt.Shift(2) with{Lens=tilt.Lens with{Roll=-175}});
        var c=new SceneCamera(pair,0);
        var end=c.At(1.99999,480,270).Transform;var start=c.At(2,480,270).Transform;
        Check(Math.Abs(end.ScaleX-start.ScaleX)<.0001&&Math.Abs(end.TransX-start.TransX)<.1,"3D join");
        Check(c.At(2.27,480,270).Transform.ScaleX<0,"shortest arc at 180 degrees");
        var guide=SpatialGuide.Of(c.At(2.32,480,270),480,270);
        Check(guide.Hit(guide.Rotate)==SpatialPart.Rotate&&guide.Hit(guide.Anchor)==SpatialPart.Anchor&&
            guide.Hit(guide.Corners[2])==SpatialPart.Resize,"projected grip hit targets");
        var rotation=new SpatialGrip(SpatialPart.Rotate,new(200,35),new(200,135),tilt.Lens with{Roll=0});
        Check(rotation.Update(new(300,132),480,270,false).Roll==90&&rotation.Update(new(300,132),480,270,true).Roll<90,
            "rotation snaps with Alt bypass");
        var anchor=rotation with{Part=SpatialPart.Anchor};
        var movedAnchor=anchor.Update(new(248,62),480,270,false);
        Check(Math.Abs(movedAnchor.X-.6)<.0001&&movedAnchor.Mode==LensMode.Follow,"anchor drag keeps following");
        Check((rotation with{Part=SpatialPart.Plane}).Update(new(680,305),480,270,false) is{Pitch:-75,Yaw:75},"bounded pose");
        Check((rotation with{Part=SpatialPart.Resize}).Update(new(200,85),480,270,false).Amount==.61,"relative scale");
        var flight=tilts.Add(tilt with{Lens=tilt.Lens with{Flight=Flight.Left}});
        Check(new SceneCamera(flight,0).At(0,480,270).Transform.MapPoint(240,135).X<0,"offscreen entry");
        var intro=flight with{View=flight.View with{Opening=Opening.Default with{Enabled=true}}};
        Check(new SceneCamera(intro,0).At(0,480,270).Transform.MapPoint(240,135).X==240,"opening owns first entry");
        foreach(double t in new[]{.77,1.48,2.4,3.98})
        {
            var a=await tools.ExactAsync(m,m.Locate(t),480,270,default);
            var b=await tools.ExactAsync(cut,cut.Locate(t),480,270,default);
            Check(a.Zip(b,(x,y)=>Math.Abs(x-y)).Average()<.2,$"rendered click and pointer continuity {t}");
        }
        string project=Path.Combine(root,"motion.dogscwin");
        await ProjectFile.SaveAsync(pair,project);
        var editor=await UiChecks.OpenEditor();
        await editor.LoadVideoAsync(project);
        editor.PickObject(new(SelectKind.Element,1),2.7);
        await Task.Delay(380);UiChecks.SaveLayout(editor,Path.Combine(preview,"tilt.png"));
        editor.Apply(flight with{Items=[tilt with{End=4,Lens=tilt.Lens with{Roll=-6,Amount=1.04}}]},1.36,"");
        editor.PickObject(new(SelectKind.Element,0),1.36);
        await Task.Delay(320);UiChecks.SaveLayout(editor,Path.Combine(preview,"spatial.png"));
        editor.Close();
        Console.WriteLine("PASS 360 camera poses across cuts, threshold, excess-only pan, fixed release, crossing sources, short-arc 3D, flight, pixel checks");
    }
}
