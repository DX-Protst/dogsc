using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using static DogSC.Windows.Fixtures;

namespace DogSC.Windows;

internal static class BatchTests
{
    internal static async Task RunAsync(MainWindow editor,string folder,string preview)
    {
        string At(string name)=>Path.Combine(folder,name);
        var tools=MediaTools.Find();
        await FF("-f","lavfi","-i","color=black:s=640x360:r=30:d=6","-c:v","libx264",At("batch.mp4"));
        var m=Movie.From(new(await tools.ProbeAsync(At("batch.mp4")),[])).Split(1.5).Split(3).Split(4.5);
        var cut1=m.Scenes[0].Edit;var cut2=m.Scenes[1].Edit;
        m=m.Update(0,cut1 with{Volume=.5,Style=SceneStyle.From(m.View with{Inset=.15,Background="411062"})});
        var crop=new UnitRect(.08,.14,.75,.66);
        m=m.Update(1,cut2 with{Style=SceneStyle.From(m.View with{Decor=m.View.Decor with{Crop=crop}})});
        var first=new Element(ElementKind.Title,.1,1.3,new(.2,.2,.5,.3)){Title=new(Text:"片头",Size:80,Color:"00FF00")};
        var second=new Element(ElementKind.Title,1.5,2.4,new(.4,.3,.4,.2)){Title=new(Text:"片尾")};
        var red=SubtitleAppearance.From(m.View with {CaptionColor="FF0000",CaptionSize=.11,CaptionBox=false});
        m=m.Add(first).Add(second).WithSubtitles([new(2.6,3.67,"红色字幕",red),new(4.8,5.9,"保留此行")]);
        await ProjectFile.SaveAsync(m,At("batch.dogscwin"));
        await editor.LoadVideoAsync(At("batch.dogscwin"));
        await Task.Delay(430);
        Movie Film()=>editor.Document!;
        void Command(EditCommand key)=>editor.ExecuteEditor(key);
        void Undo()=>editor.UndoButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        var a=new Pick(SelectKind.Scene,0);var b=new Pick(SelectKind.Scene,1);var c=new Pick(SelectKind.Scene,2);
        var one=new Pick(SelectKind.Element,0);var two=new Pick(SelectKind.Element,1);
        Check(Film().Subtitles().Length==2&&Film().Subtitles()[0].Appearance==red,"per cue appearance across cut");
        editor.PickObject(a,.7);Command(EditCommand.Copy);
        editor.PickMany([b,c],b);
        Check(editor.SelectionScope==new ExportScope(1,2),"contiguous group export");
        editor.PasteAttributes(AttributeSet.Canvas|AttributeSet.Level);
        Check(Film().StyleAt(2).Background=="411062"&&Film().StyleAt(1).Decor.Crop==crop&&
            Film().Scenes[1].Edit.Volume==.5&&Film().Scenes[2].Edit.Volume==.5&&Film().Scenes[3].Edit.Volume==1,"group attributes preserve crop");
        Undo();Check(Film().Scenes[1].Edit.Volume==1&&Film().StyleAt(2).Background!="411062","paste is one undo");
        editor.PickObject(one,.34);Command(EditCommand.Copy);editor.PickObject(two,1.7);
        editor.PasteAttributes(AttributeSet.Text);
        Check(Film().Items[1].Title.Text=="片尾"&&Film().Items[1].Title.Color=="00FF00"&&Film().Items[1].Start==1.5,"retain layer words and time");
        Undo();
        editor.PickMany([a,c,two],a);Check(editor.SelectionScope==null,"do not silently export gaps");
        await Task.Delay(250);
        UiChecks.SaveLayout(editor,Path.Combine(preview,"multi.png"));
        editor.PickMany([one,two],one);Command(EditCommand.Copy);Command(EditCommand.Remove);
        Check(Film().Items.Length==0,"batch remove");
        editor.Seek(2.8);Command(EditCommand.Paste);
        Check(Film().Items.Length==2&&Math.Abs(Film().Items[1].Start-4.2)<.0001,"batch relative offset");
        Undo();Undo();
        editor.PickObject(one,.5);Command(EditCommand.Copy);
        editor.PickMany([a,c,two],a);Command(EditCommand.Duplicate);
        Check(Film().Scenes.Length==6&&Film().Items.Length==3&&Film().Scenes[3].Edit.In==0&&
            Film().Scenes[4].Edit.In==3,"duplicate group after final selected cut");
        Undo();editor.Seek(3);Command(EditCommand.Paste);
        Check(Film().Items.Length==3&&Film().Items[^1].Title.Text=="片头","duplicate keeps prior clipboard");
        Undo();
        editor.PickMany([a,two],a);Command(EditCommand.Cut);
        Check(Film().Scenes.Length==3&&Film().Items.Length==0,"cut picture and title as one edit");
        editor.Seek(0);Command(EditCommand.Paste);
        Check(Film().Scenes.Length==4&&Film().Items is [{Title.Text:"片尾", Start:1.5}],"mixed clipboard restores title relative to picture");
        Undo();Undo();
        editor.PickMany([a,b,c,new(SelectKind.Scene,3),two],a);Command(EditCommand.Cut);
        Check(Film().Scenes.Length==4&&Film().Items.Length==2,"reject removal of entire main track");
        editor.PickObject(default);editor.Seek(0);Command(EditCommand.Paste);
        Check(Film().Scenes.Length==5&&Film().Items.Length==3,"rejected batch cut preserves clipboard");
        Undo();
        var line=new Pick(SelectKind.Caption,0);
        editor.PickObject(line,2.66);Command(EditCommand.Copy);editor.PickObject(new(SelectKind.Caption,1),4.84);
        editor.PasteAttributes(AttributeSet.Text);
        Check(Film().Subtitles()[1] is {Text:"保留此行"} last&&last.Appearance==red,"per-caption paste");
        var output=At("batch.mp4.result.mp4");
        await tools.RenderAsync(Film(),new(),output,null,default,scope:new(3,3));
        var data=await FF("-ss","0.59","-i",output,"-frames:v","1","-pix_fmt","rgb24","-f","rawvideo","pipe:1");
        int count=0;for(int i=0;i<data.Length;i+=3)if(data[i]>130&&data[i+1]<60&&data[i+2]<60)count++;
        Check(count>60,"selected red caption pixels");
        Undo();editor.PickObject(default);
        Console.WriteLine("PASS mixed selection, batch copy/paste and undo, appearance groups, per-line subtitles and red caption pixels");
        await MarkTests.RunAsync(editor,folder,preview);
        await TimelineTests.RunAsync(editor,folder,preview);
    }
}
