using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using static DogSC.Windows.Fixtures;

namespace DogSC.Windows;

internal static class PresetTests
{
    internal static async Task RunAsync(string folder,string preview)
    {
        string At(string name)=>Path.Combine(folder,name);
        string Snapshot(string name)=>Path.Combine(preview,"style-"+name+".png");
        var tools=MediaTools.Find();
        await FF("-f","lavfi","-i","color=#2153c3:s=640x360:r=30:d=4","-c:v","libx264",At("look.mp4"));
        await FF("-f","lavfi","-i","color=#d05662:s=640x360:d=1","-frames:v","1",At("warm.png"));
        var input=new Footage(await tools.ProbeAsync(At("look.mp4")),[new(.62,.3,.8)]);
        var film=Movie.From(input).WithRecordingSources().Split(1).Split(2).Split(3);
        var editor=await UiChecks.OpenEditor();
        await ProjectFile.SaveAsync(film,At("style.dogscwin"));
        await editor.LoadVideoAsync(At("style.dogscwin"));
        Movie Doc()=>editor.Document!;
        void Undo()=>editor.UndoButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        async Task Show(FloatingCard window,string name)
        {
            window.Left=window.Top=-20000;window.ShowActivated=window.ShowInTaskbar=false;
            window.WindowStartupLocation=WindowStartupLocation.Manual;
            window.Show();await Task.Delay(245);
            UiChecks.SaveLayout(window,Snapshot(name),2);
        }
        var crop=new UnitRect(.115,.1,.7,.8);
        var style=Looks.Default() with{Aspect=9d/16,Camera=false,CameraWidth=.32,
            Hints=new(false,1.24,.35,.74),Decor=new(Backdrop.Picture,Picture:At("warm.png"),Crop:crop,Border:10)};
        var fx=new SoundFx(true,true,true,1,2,3,.45,.61,.74);
        var sound=new Mix(.3,.68){Fx=fx};
        var prepared=Doc() with{View=style,Sound=sound};
        editor.Apply(prepared,0,"");
        var naming=new PresetNameCard(style,input.Video,[],null);
        await Show(naming,"name");naming.Close();
        var preset=await editor.StorePreset("直播教程",null,default);
        Check(preset.View.Decor.Picture!=At("warm.png")&&File.Exists(preset.View.Decor.Picture),"stored background copy");
        Undo();File.Move(At("warm.png"),At("moved.png"));
        editor.Prefs.Starred=preset.Name;
        var fresh=editor.NewFilm(film);
        Check(fresh.View.Decor.Crop==null&&!fresh.View.Camera&&fresh.View.Hints==style.Hints&&fresh.Sound.Fx==fx&&
            !editor.Prefs.Keys,"default keeps full frame and capture preference");
        editor.Prefs.UsePresetCrop=preset.Id;
        Check(editor.NewFilm(film).View.Decor.Crop==crop,"opt-in starred crop");
        var scope=new PresetScopeCard(preset,Doc(),[0,2],editor.Rail.PreviewChoice);
        await Show(scope,"scope");
        scope.Mode(true);scope.Toggle(1);Check(scope.Selected.SequenceEqual([0,2,3]),"toggle item from all");
        scope.Toggle(3);scope.Close();editor.Rail.PreviewChoice(null);
        await editor.ApplyPreset(preset,scope.Selected,default);
        var changed=Doc();var background=changed.StyleAt(0).Decor.Picture;
        Check(changed.View.Aspect==9d/16&&changed.StyleAt(0).Decor.Crop==crop&&changed.StyleAt(1).Decor.Crop==null&&
            changed.StyleAt(2).Decor.Border==10&&changed.Sound==film.Sound&&changed.View.Hints==film.View.Hints&&
            File.Exists(background)&&background!=preset.View.Decor.Picture,"local style only, one ratio, project-owned background");
        Undo();
        Check(Doc().View==film.View&&Doc().Scenes.All(s=>s.Edit.Style==null),"one undo for group");
        await editor.ApplyPreset(preset,[0,1,2,3],default);
        Check(Doc().Sound.Fx==fx&&Doc().Sound.MicVolume==1&&Doc().View.Hints==style.Hints&&
            Doc().Scenes.All(s=>s.Edit.PresetId==preset.Id),"all restores interactions, no volume or clip edits");
        Check(await editor.SaveAsync(false),"save applied preset");
        await editor.LoadVideoAsync(At("style.dogscwin"));
        Check(Doc().StyleAt(3).Decor.Crop==crop&&editor.SceneName.Text==preset.Name,"preset identity persisted");
        editor.ScenesButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Task.Delay(260);
        var fly=editor.OwnedWindows.OfType<FlyCard>().Single();
        UiChecks.SaveLayout(fly,Snapshot("menu"),2);fly.Close();
        var output=At("style-check.mp4");
        await tools.RenderAsync(Doc(),new(),output,null,default,scope:new(2,2));
        var result=await tools.ProbeAsync(output);
        Check(result.Height>result.Width&&Math.Abs(result.Duration-1)<.04,"output ratio matches local preset");
        editor.Close();
        Console.WriteLine("PASS preset dialogs, star and crop opt-in, independent backgrounds, local/global scope, undo, persistence and portrait export");
    }
}
