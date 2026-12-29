using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using static DogSC.Windows.Fixtures;

namespace DogSC.Windows;

internal static class MarkTests
{
    internal static async Task RunAsync(MainWindow editor,string folder,string preview)
    {
        var source=editor.Document!.Scenes[0].Source;
        var scene=Scene.Full(source,[new(.73,"录制时")]);
        var a=new Movie([scene],new(),new());
        var removed=a.Remove([new(0,1)]);
        Check(!removed.Markers().Any()&&removed.AllBookmarks().Length==1,"hidden markers survive head trim");
        removed=removed.Update(0,removed.Scenes[0].Edit with{In=0});
        Check(removed.Markers().Single().Marker.Label=="录制时","reveal source-time marker");
        var two=a.Append(Scene.Full(source));
        var repeat=two.Duplicate(0).PlaceMark(2.41,2.36,name:"打开项目");
        Check(repeat.Markers().Count()==4&&repeat.AllBookmarks().Length==2,"copy shares original, insert owns a clock");
        var sped=repeat.Split(2).Update(1,repeat.Scenes[0].Edit with{In=2,Speed=2});
        var shot=sped.Markers().First(m=>m.Marker.Duration>0);
        Check(Math.Abs(shot.Marker.Time-2.205)<.00001&&shot.Marker.Duration==2.36,"source start and output duration");
        Check(sped.RemoveMarks(shot.Marker.Id).Markers().Count()==2,"delete every sibling");
        var hidden=two.Delete(0);
        Check(!hidden.Markers().Any()&&hidden.AllBookmarks().Length==1&&hidden.RemoveMarks().AllBookmarks().Length==0,"clear last use");
        var casefile=Path.Combine(folder,"marked.dogscwin");
        await ProjectFile.SaveAsync(hidden,casefile);
        var opened=await ProjectFile.OpenAsync(casefile,MediaTools.Find());
        Check(opened.AllBookmarks().Length==1&&!opened.Markers().Any(),"save hidden marker");
        var document=a.PlaceMark(1.234567,1.087,name:"打开项目").PlaceMark(2.35,.05,name:"转场")
            .PlaceMark(4.1,.92,name:"结束段").PlaceMark(.6,.41,name:"删减处").Remove([new(.54,.67)]);
        await ProjectFile.SaveAsync(document,casefile);
        await editor.LoadVideoAsync(casefile);
        await Task.Delay(240);
        Movie Film()=>editor.Document!;
        void Undo()=>editor.UndoButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        var rail=editor.Rail;
        var all=Film().Markers().Select(m=>m.Marker).ToArray();
        Check(all.Length==4&&Film().AllBookmarks().Length==5,"visible and hidden after reopen");
        Check(rail.MarkHitAt(all[1].End)==1&&rail.MarkHitAt(all[2].Time)==2,"nearest end wins in overlapping targets");
        double snap=rail.SnapMark(2,all[1].End+.0015,0,true);
        Check(Math.Abs(snap-all[1].End)<.000001&&Math.Abs(snap-rail.SnapMark(2,snap,0,false))>.0001,"sub-frame snap preserved");
        Check(Math.Abs(rail.ExpandedMark(Film().Length-.4).Length-2)<.0001,"expand toward left at final frame");
        editor.PickObject(new(SelectKind.Mark,2),all[2].Time);
        rail.BeginMarkName(2);await Task.Delay(70);
        Check(rail.MarkField!.ActualWidth>90,"zoom temporary mark name field");
        rail.MarkField.Text="效果检查";UiChecks.SaveLayout(rail,Path.Combine(preview,"marker-edit.png"));
        rail.EndMarkName(false);
        Check(Film().Markers().ElementAt(2).Marker.Label=="转场","cancel rename");
        rail.BeginMarkName(2);rail.MarkField!.Text="效果检查";rail.EndMarkName(true);
        Check(Film().Markers().ElementAt(2).Marker==all[2] with{Label="效果检查"},"rename without moving short range");
        editor.ChangeMark(2,new(2.58,3.95));
        editor.MarkerList();await Task.Delay(275);
        var menu=editor.OwnedWindows.OfType<FlyCard>().Single();
        UiChecks.SaveLayout(menu,Path.Combine(preview,"markers.png"));menu.Close();
        UiChecks.SaveLayout(rail,Path.Combine(preview,"ruler.png"));
        editor.ClearMarkers();
        Check(Film().AllBookmarks().Length==0,"clear hidden from UI");
        Undo();Check(Film().AllBookmarks().Length==5,"restore all annotations in one undo");
        Undo();Undo();
        editor.PickObject(new(SelectKind.Scene,0),.1);
        editor.PickObject(new(SelectKind.Mark,1),all[1].Time);editor.ExecuteEditor(EditCommand.Remove);
        Check(Film().AllBookmarks().Length==4&&Film().Scenes.Length==2,"delete only marker");
        Undo();editor.Seek(3.96);editor.ExecuteEditor(EditCommand.Marker);
        Check(Film().AllBookmarks().Length==4,"toggle existing mark within half a frame");
        Undo();editor.Seek(3.75);editor.ExecuteEditor(EditCommand.Marker);
        Check(Film().AllBookmarks().Length==6,"add point from keyboard");
        Undo();
        Console.WriteLine("PASS marker source identity, subframe snapping, range names, reveal after trim, list, clear-all and undo");
    }
}
