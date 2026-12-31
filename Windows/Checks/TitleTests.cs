using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SkiaSharp;
using static DogSC.Windows.Fixtures;
using static DogSC.Windows.UiChecks;

namespace DogSC.Windows;

internal static class TitleTests
{
    internal static async Task Run(string root,string preview)
    {
        var tools=MediaTools.Find();
        string source=Path.Combine(root,"原始画面.mp4");
        await FF("-f","lavfi","-i","color=#3450a5:s=960x540:r=30:d=2","-c:v","libx264",source);
        var editor=await OpenEditor();
        await editor.LoadVideoAsync(source);
        var first=editor.TitleItem(2,0,1.9);
        Check(first.Title.Fitted&&first.Bounds.W==.34&&first.Transition is {In:Animation.Fade,Enter:.21,Exit:.16},
            "chapter defaults");
        foreach(int n in Enumerable.Range(0,4))
        {
            var t=editor.TitleItem(n,text:"01 / 收藏照片");
            Check(t.Title.Plate is {Width:<=2880,Height:<=1024},"plate cap");
            File.WriteAllBytes(Path.Combine(preview,$"glyph-{n}.png"),t.Title.Plate!.Bytes);
        }
        Check(TitlePlate.Normalize(" A\nB ")=="A B","normalize title");
        try{TitlePlate.Normalize(new string('1',97));throw new Exception("accepted long title");}
        catch(InvalidDataException){}
        editor.AddItem(first);
        await Task.Delay(360);
        void Enter(Key key,string text)
        {
            Click(Named<Button>(editor.Details,"修改标题"));
            var input=Named<TextBox>(editor.Details,"标题文字");
            input.Text=text;
            input.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(input)!,1,key)
                {RoutedEvent=Keyboard.PreviewKeyDownEvent});
        }
        Enter(Key.Escape,"不应保存");
        Check(editor.Document!.Items.Single().Title.Text==first.Title.Text,"cancel title");
        Enter(Key.Enter,"01 / 收藏照片");
        var a=editor.Document!.Items.Single();
        Check(a.Title.Fitted&&a.Title.Text=="01 / 收藏照片"&&a.Bounds.H!=first.Bounds.H,"commit, refit after text");
        var duplicate=editor.TitleItem(2,0,1.9,"01 / 收藏照片");
        Check(ReferenceEquals(a.Title.Plate,duplicate.Title.Plate),"equal edits reuse a plate");
        var copied=editor.Document.Add(duplicate);
        string project=Path.Combine(root,"字形.dogscwin");
        await ProjectFile.SaveAsync(copied,project);
        using(var json=JsonDocument.Parse(File.ReadAllBytes(project)))
            Check(json.RootElement.GetProperty("titleImages").EnumerateObject().Count()==1,"single PNG in archive");
        var reopened=await ProjectFile.OpenAsync(project,tools);
        Check(ReferenceEquals(reopened.Items[0].Title.Plate,reopened.Items[1].Title.Plate)&&
            reopened.Items[0].Title.Plate!.Bytes.SequenceEqual(a.Title.Plate!.Bytes),"portable glyph data");
        var left=await tools.ExactAsync(copied,copied.Locate(.6),960,540,default);
        var right=await tools.ExactAsync(reopened,reopened.Locate(.6),960,540,default);
        Check(left.SequenceEqual(right),"same pixels after reopening");
        editor.AddItem(duplicate);editor.ChangeTitle("02 / 已存",Heading.Serif,"fff580");
        Check(editor.Document.Items[0]==a&&editor.Document.Items[1].Title.Plate!=a.Title.Plate,"editing a copy changes only its pixels");
        Click(editor.UndoButton);Click(editor.UndoButton);
        await Task.Delay(480);
        SaveLayout(editor.Details,Path.Combine(preview,"title-panel.png"),2);
        SaveLayout(editor,Path.Combine(preview,"title-edited.png"));
        editor.Close();
        var export=Path.Combine(root,"标题成片.mp4");
        await tools.RenderAsync(reopened,new(),export,null,default);
        var data=await FF("-ss","0.6","-i",export,"-frames:v","1","-pix_fmt","bgra","-f","rawvideo","pipe:1");
        double mean=left.Zip(data,(l,r)=>Math.Abs(l-r)).Average();
        Check(mean<5&&left.Length==data.Length,"title export matches preview");
        Console.WriteLine($"PASS four title faces, inline Enter/Escape, one shared PNG, independent copy, undo, project roundtrip, decoded MAE {mean:F2}");
    }
}
