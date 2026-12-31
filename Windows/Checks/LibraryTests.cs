using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls.Primitives;
using static DogSC.Windows.Fixtures;

namespace DogSC.Windows;

internal static class LibraryTests
{
    internal static async Task RunAsync(string folder,string output)
    {
        var root=Directory.CreateDirectory(Path.Combine(folder,"箱 中 盒")).FullName;
        string At(string name)=>Path.Combine(root,name);
        string View(string name)=>Path.Combine(output,name+".png");
        var editor=await UiChecks.OpenEditor();
        editor.Prefs.LibraryLocation=At("跨项目");
        Movie Current()=>editor.Document!;
        void Undo()=>editor.UndoButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        void Redo()=>editor.RedoButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        var tools=MediaTools.Find();
        await FF("-f","lavfi","-i","testsrc2=size=640x360:rate=30:d=3","-c:v","libx264",At("录制.mp4"));
        await FF("-f","lavfi","-i","color=#245abb:s=640x360:r=30:d=3","-c:v","libx264",At("演示.mp4"));
        await FF("-f","lavfi","-i","color=#64815a:s=720x480:d=1","-frames:v","1",At("森林.png"));
        await FF("-f","lavfi","-i","color=#d86732:s=720x480:d=1","-frames:v","1",At("晚霞.png"));
        await FF("-f","lavfi","-i","sine=f=380:d=3","-c:a","pcm_s16le",At("声音.wav"));
        var src=Movie.From(new(await tools.ProbeAsync(At("录制.mp4")),[new(.55,.2,.4)],Microphone:At("声音.wav")))
            .WithRecordingSources().PlaceMark(.6,1,name:"打开菜单").Split(1.4)
            .WithSubtitles([new(.5,1.9,"仅属于来源项目")]) with{Name="教程第一讲",Library=[new(At("缺失的无关图层.png"))]};
        var here=Movie.From(new(await tools.ProbeAsync(At("演示.mp4")),[])) with{Name="独立项目"};
        await ProjectFile.SaveAsync(src,At("来源.dogscwin"));
        await ProjectFile.SaveAsync(here,At("教学.dogscwin"));
        var dialog=new RecordingImport([new("教程第一讲",src)])
        {ShowInTaskbar=false,ShowActivated=false,Left=-20000,Top=-20000,WindowStartupLocation=WindowStartupLocation.Manual};
        dialog.Show();await Task.Delay(340);UiChecks.SaveLayout(dialog,View("import"),2);dialog.Close();
        await editor.LoadVideoAsync(At("教学.dogscwin"));
        await editor.ImportIntoLibrary([At("森林.png"),At("晚霞.png"),At("声音.wav")]);
        await Task.Delay(570);
        var files=editor.VisibleMedia;
        Check(files.Length==4&&files.All(f=>!f.Unavailable),"4 bin entries: "+editor.Status.Text);
        editor.MarkAsset(files[1],ModifierKeys.None);editor.MarkAsset(files[3],ModifierKeys.Shift);
        Check(editor.MarkedMedia.Count==3,"range selection");
        editor.MarkAsset(files[2],ModifierKeys.Control);
        Check(editor.MarkedMedia.Count==2,"toggle selection");
        var group=await editor.NewGroup([files[1],files[2]],false);
        await editor.RenameGroup(group,"插图");
        Check(editor.VisibleMedia.Length==2&&Current().Folders.Single().Name=="插图","bin at root");
        await editor.MoveInto([files[3]],group);
        editor.EnterGroup(group);
        Check(editor.VisibleMedia.Length==3,"drop selected media in folder");
        await editor.RenameAsset(files[1],"林间的晨光");
        await Task.Delay(260);
        UiChecks.SaveLayout(editor,View("binGroup"));
        editor.FilterMedia(3,"晨光");Check(editor.VisibleMedia is [{Title:"林间的晨光"}],"search inside");
        editor.FilterMedia(2,"演示");Check(editor.VisibleMedia.Length==0,"limit to folder");
        editor.EnterGroup(null);
        editor.FilterMedia(3,"晨光");Check(editor.VisibleMedia.Length==1,"search all folders");
        editor.FilterMedia(0,"");
        Check(await editor.SaveAsync(false),"save organized project");
        await editor.LoadVideoAsync(At("教学.dogscwin"));
        editor.ShowPage(DrawerPage.Media);
        Check(Current().Folders.Single().Id==group&&Current().Library.Count(a=>a.Folder==group)==3,"folder in manifest");
        await editor.DissolveGroup(group);
        Check(editor.VisibleMedia.Length==4,"dissolution");
        Undo();
        Check(editor.VisibleMedia.Length==1,"undo group");Redo();
        var forest=editor.VisibleMedia.Single(f=>f.Title=="林间的晨光");
        await editor.FavoriteAsync(forest);
        var shared=new FavoriteStore(editor.LibraryPath);
        var kept=shared.Media.Items.Single();
        Check(shared.Contains(forest.File)&&kept.Path!=forest.File&&
            File.ReadAllBytes(forest.File).SequenceEqual(File.ReadAllBytes(kept.Path)),"copy on star");
        editor.MediaScope(true);
        var fav=editor.VisibleMedia.Single();
        var sharedId=await editor.NewGroup([fav],false);
        await editor.RenameGroup(sharedId,"通用图片");
        Check(Current().Folders.Length==0&&new FavoriteStore(editor.LibraryPath).Media.Items.Single().Folder==sharedId,"independent index");
        editor.EnterGroup(sharedId);
        await editor.FavoriteAsync(fav);
        Check(!editor.Archive.Contains(forest.File)&&File.Exists(fav.File),"unstar retained file");
        editor.MediaScope(false);
        await editor.FavoriteAsync(forest);
        await editor.ImportProjectsAsync([At("来源.dogscwin")],false);
        Check(Current().Sources.Single().Source.Video.Path==At("录制.mp4")&&Current().Scenes.Length==1&&
            Current().Subtitles().Length==0&&Current().Markers().Count()==0,"linked recording and no timeline changes");
        Undo();Check(Current().Sources.Length==0,"one step undo");
        await editor.ImportProjectsAsync([At("来源.dogscwin")],true);
        var recording=Current().Sources.Single();
        var linked=recording.Source;
        Check(linked.Video.Path!=At("录制.mp4")&&linked.Microphone!=null&&linked.Microphone!=At("声音.wav")&&
            File.Exists(linked.Video.Path)&&File.Exists(linked.Microphone)&&linked.Clicks.Length==1,"copy video mic click");
        await editor.ImportProjectsAsync([At("来源.dogscwin")],true);
        Check(Current().Sources.Length==1,"deduplicate origin");
        var imported=editor.VisibleMedia.Single();
        editor.RemoveMedia([imported]);
        Check(Current().Sources.Length==0&&Current().AllBookmarks().Length==0,"drop unused recording");
        Undo();
        editor.FilterMedia(0,"");editor.ShowPage(DrawerPage.Media);
        await Task.Delay(550);
        UiChecks.SaveLayout(editor,View("bin"));
        editor.Prefs.MediaList=true;editor.ShowPage(DrawerPage.Media);
        await Task.Delay(250);UiChecks.SaveLayout(editor,View("binList"));
        await editor.PlaceAssetAsync(imported,0,Lane.Picture);
        Check(Current().Scenes.Length==2&&Current().Markers().Single().Marker.Label=="打开菜单"&&
            Current().Subtitles().Length==0&&Current().Length==6,"restore original recording and source mark");
        editor.RemoveMedia([imported]);
        Check(Current().Sources.Length==1,"protect media on timeline");
        var merged=Current() with{Library=Current().Library.Where(x=>x.Path!=At("声音.wav")).ToArray()};
        await ProjectFile.SaveAsync(merged,At("成片.dogscwin"));
        File.Move(At("录制.mp4"),At("移走.mp4"));
        File.Move(At("声音.wav"),At("移走.wav"));
        var reopened=await ProjectFile.OpenAsync(At("成片.dogscwin"),tools,default);
        Check(reopened.Sources.Single().Source.Microphone==linked.Microphone&&reopened.Markers().Count()==1,"usable without originals");
        var package=await MediaCopy.CollectAsync(reopened,At("完整包"),default);
        Check(package.Files.All(p=>p.StartsWith(At("完整包"))),"collect package");
        var archivePath=editor.LibraryPath;
        editor.Close();
        File.Move(At("森林.png"),At("移开.png"));
        Check(File.Exists(new FavoriteStore(archivePath).Media.Items.Single().Path),"favorite independent after move");
        Console.WriteLine("PASS grid/list, range selection, folders, search and undo, project and library storage, referenced/copied recordings with audio and marks, move originals and reopen");
    }
}
