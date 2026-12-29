using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using static DogSC.Windows.Fixtures;

namespace DogSC.Windows;

internal static class TimelineTests
{
    internal static async Task RunAsync(MainWindow editor,string root,string preview)
    {
        var tools=MediaTools.Find();
        string At(string file)=>Path.Combine(root,file);
        await FF("-f","lavfi","-i","color=red:s=640x360:r=30:d=6","-f","lavfi","-i","sine=f=350:d=6","-c:v","libx264","-c:a","aac",At("red.mp4"));
        await FF("-f","lavfi","-i","sine=f=420:d=1.5",At("tone.wav"));
        var source=new Footage(await tools.ProbeAsync(At("red.mp4")),[]);
        var test=Movie.From(source).Split(1).Split(3.7);
        var over=new Element(ElementKind.Video,.8,4.6,new(.3,.3,.4,.4)){File=source.Video.Path,Name="叠加",Layer=1};
        var title=new Element(ElementKind.Title,1.4,3.8,new(.2,.3,.6,.3)){Layer=1};
        var tone=new Element(ElementKind.Audio,2,3.5,UnitRect.Full){File=At("tone.wav"),Name="片段一"};
        var marked=test.Add(over).Add(title).Add(tone).Add(tone.Shift(.25) with{Muted=true,Name="片段二"})
            .Add(tone.Shift(.6) with{Name="片段三"}).Add(over.Shift(2) with{Layer=3}).WithSubtitles([new(.4,2.5,"字幕")]);
        var black=marked.InsertBlank(1.5);
        Check(black.Length==8&&black.Items[0].End==1.5&&black.Items[1].Start==3.5&&
            Math.Abs(black.Items[1].SourceIn-.7)<.00001&&black.Items[2].End==5.8&&
            black.Subtitles().Single().End==4.5,"insert ripples overlapping content");
        await ProjectFile.SaveAsync(test.InsertBlank(1),At("solid.dogscwin"));
        Check((await File.ReadAllTextAsync(At("solid.dogscwin"))).Contains("dogsc-black:640x360"),"built in slate reference");
        var reopened=await ProjectFile.OpenAsync(At("solid.dogscwin"),tools);
        var pixels=await tools.ExactAsync(reopened,reopened.Locate(1.15),640,360,default);
        Check(pixels[0]==0&&pixels[1]==0&&pixels[2]==0&&pixels[3]==255,"black primary slate");
        var before=await tools.ExactAsync(reopened,reopened.Locate(.5),640,360,default);
        Check(before[2]>213,"retained original red");
        var lifted=test.TransferToOverlay(0,0,true);
        Check(lifted.Items[0] is {Start:0,End:1,Sound:false}&&lifted.Length==6,"muted overlay copy");
        var moved=test.TransferToOverlay(0,0,false);
        Check(moved.Length==5&&moved.Items[0].Sound,"lift to overlay retains original sound");
        var lowered=moved.TransferToMain(0,0,source);
        Check(lowered.Items.Length==0&&lowered.Length==6&&lowered.Scenes[0].Edit.Volume==1,"move video back to picture");
        var still=test.Freeze(.5);
        var freeze=still.TransferToOverlay(1,0,true);
        Check(freeze.Items[0].StillAt==.5,"freeze source on overlay");
        var path=At("tracks.dogscwin");
        await ProjectFile.SaveAsync(marked,path);
        await editor.LoadVideoAsync(path);await Task.Delay(310);
        void Undo()=>editor.UndoButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Movie Film()=>editor.Document!;
        var rail=editor.Rail;
        Check(rail.RowCount(Lane.Audio)==3&&rail.RowCount(Lane.Title)==1&&rail.RowCount(Lane.Overlay)==2,"nonoverlapping lanes");
        rail.Fold(Lane.Audio);Check(rail.RowCount(Lane.Audio)==1,"collapse shared lane");
        rail.Reveal(Lane.Audio);
        Check(rail.RowCount(Lane.Audio)==3,"reveal all overlapping audio");
        editor.MuteLane(Lane.Audio,true);
        Check(Film().Items.Where(e=>e.AudioOnly).All(e=>e.Muted),"mute independent clips");
        Undo();
        Check(Film().Items.Count(e=>e.Muted)==1&&Film().Items[3].Muted,"restore per-item mute");
        editor.ChangeLayer(1,1);
        Check(Film().Items[0].Layer==3&&Film().Items[1].Layer==3&&Film().Items[^1].Layer==1,"shared overlay and title layer");
        Undo();editor.InsertBlank(1);
        Check(Film().Scenes.Length==4&&Film().Length==8&&rail.FocusedPick==new Pick(SelectKind.Scene,1),"insert slate in editor");
        Undo();
        editor.LiftScene(0,0,true);
        Check(Film().Items.Length==7,"copy overlay button");
        Undo();
        editor.Seek(1.2);editor.PickObject(new(SelectKind.Scene,1));
        await Task.Delay(260);
        UiChecks.SaveLayout(rail,Path.Combine(preview,"tracks.png"));
        var original=Film();
        Check(original.ReorderIndex(0,1.349)==0&&original.ReorderIndex(0,1.351)==1,"swap after midpoint");
        var gap=test.Remove([new(1.4,1.92)]);
        Check(Math.Abs(gap.MissingAt(2)!.Value-.52)<.00001&&gap.JoinAt(2).Length==6,"restore missing source section");
        rail.SetVisible(1,4);
        Check(rail.ViewDuration==3&&rail.ViewStart==1,"initial view");
        double first=rail.PixelAt(1);
        double Bar(double t)=>first+(rail.PixelAt(4)-first)*t/6;
        double low=rail.ActualHeight-11;
        rail.BeginPress(new(Bar(4),low));rail.DragTo(new(Bar(5),low));rail.ReleasePress();
        Check(Math.Abs(rail.ViewDuration-4)<.001&&rail.ViewStart==1,"overview right grip");
        rail.SetZoom(1,0);
        var primary=new Pick(SelectKind.Scene,0);
        var point=rail.CenterOf(primary)!.Value;
        rail.BeginPress(point);
        rail.DragTo(new(rail.PixelAt(2.1),point.Y));
        UiChecks.SaveLayout(rail,Path.Combine(preview,"reorder.png"));
        Check(Film()==original,"no changes while dragging");
        rail.ReleasePress();
        Check(Film().Scenes[1].Edit.In==0&&Film().Scenes[0].Edit.In==1,"drag reorders only on release");
        Undo();
        point=rail.CenterOf(primary)!.Value;
        rail.BeginPress(new(rail.PixelAt(1),point.Y),modifiers:ModifierKeys.Control);
        rail.DragTo(new(rail.PixelAt(.5),point.Y),ModifierKeys.Control);
        rail.ReleasePress();
        Check(Math.Abs(Film().Scenes[0].Edit.Speed-2)<.005&&Math.Abs(Film().Length-5.5)<.005,"rate right edge before seam");
        Undo();point=rail.CenterOf(primary)!.Value;
        rail.BeginPress(point);
        rail.DragTo(new(point.X,point.Y-67));
        rail.ReleasePress();
        Check(Film().Scenes.Length==2&&Film().Items[^1] is {Kind:ElementKind.Video, Sound:true},"body lifted from primary");
        Undo();
        rail.BeginPress(new(rail.PixelAt(2.7),28),2);rail.ReleasePress();
        Check(Film().Markers().Count()==1,"ruler double click");
        rail.BeginPress(new(rail.PixelAt(2.7),9),1,ModifierKeys.Alt);rail.ReleasePress();
        Check(Math.Abs(Film().Markers().Single().Marker.Duration-2)<.0001,"Alt click expands two seconds");
        rail.BeginPress(new(rail.PixelAt(4.7),9));rail.DragTo(new(rail.PixelAt(4.1),9));rail.CancelDrag();
        Check(Math.Abs(Film().Markers().Single().Marker.Duration-2)<.0001,"range cancellation");
        Undo();Undo();
        var narrow=Movie.From(source);
        for(int i=1;i<9;i++)narrow=narrow.Split(.09*i);
        editor.Apply(narrow,.01,"");await Task.Delay(90);
        editor.PickObject(new(SelectKind.Scene,3));
        UiChecks.SaveLayout(rail,Path.Combine(preview,"dense.png"));
        Check(rail.CenterOf(new(SelectKind.Scene,2))!.Value.X<rail.CenterOf(new(SelectKind.Scene,3))!.Value.X,"dense clips keep individual targets");
        Undo();
        Console.WriteLine("PASS overview grips, midpoint reordering, recoverable cut gap, rate and lift gestures, marker expansion and cancellation");
        Console.WriteLine("PASS overlay and main transfers, black card, ripple insertion, overlapping tracks, shared layer order, mute and undo");
    }
}
