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
        var bounds=new ArtworkFrame(new Rect(91,73,208,156),-37);
        for(int i=0;i<4;i++)
        {
            var rect=bounds.Resize(i,new Vector(32,-3),true,new Size(500,400));
            var updated=new ArtworkFrame(rect,bounds.Degrees);
            int anchor=(i+2)%4;
            Check((updated.Corners()[anchor]-bounds.Corners()[anchor]).Length<.01&&Math.Abs(rect.Width/rect.Height-4d/3)<.001,
                "rotated opposite corner and aspect");
        }
        Check(bounds.Contains(bounds.Center)&&!bounds.Contains(bounds.Box.TopLeft)
            &&bounds.Angle(bounds.Turn,bounds.Center+new Vector(100,0),false,false)==90,"rotated hit and snap");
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
        var outgoing=first with{HideScreen=true,HideCamera=true,End=1};
        var incoming=duplicate with {Start=1,HideScreen=true,HideCamera=true};
        var crossing=copied with{Items=[outgoing,incoming]};
        var track=StickerTrack.For(crossing);
        foreach(double time in new[]{.85,.99,1,1.01,1.15})
        {
            Check(track.Backdrop(crossing.Items,time) is {Screen:1,Camera:1},"joined hidden backdrop");
            Check(track.At(outgoing,time) is {Visible:>0 and <1}&&track.At(incoming,time) is {Visible:>0 and <1},"two images at handoff");
        }
        var overlap=crossing.Set(1,incoming with {Start=.955});
        Check(StickerTrack.For(overlap).Backdrop(overlap.Items,.98).Screen==1,"crossing preserves screen suppression");
        var gap=crossing.Set(1,incoming with{Start=1+1d/30});
        Check(StickerTrack.For(gap).Backdrop(gap.Items,1.02).Screen==0,"one frame gap remains visible");
        var dissolve=crossing.Set(1,incoming with{HideScreen=false,BlurCamera=true,BackgroundBlur=.2});
        var middle=StickerTrack.For(dissolve).Backdrop(dissolve.Items,1);
        Check(middle is {Screen:>0 and <1,Camera:1,CameraBlur:>0,Blur:>0},"blend suppression and blur independently");
        var split=crossing.Split(1);
        foreach(double t in new[]{.899,1.03})
            Check((await tools.ExactAsync(crossing,crossing.Locate(t),960,540,default))
                .SequenceEqual(await tools.ExactAsync(split,split.Locate(t),960,540,default)),"across primary cut");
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
        editor.PickObject(new(SelectKind.Element,0),.75);
        await Task.Delay(260);
        Click(Named<Button>(editor.Adorners,"仅背景"));
        Check(editor.Document.Items[0].HideScreen,"canvas background only");
        Click(Named<Button>(editor.Adorners,"仅背景"));
        editor.SetArtworkMotion(Animation.SlideUp);
        Check(editor.Document.Items[0].Transition is {In:Animation.SlideUp,Out:Animation.SlideDown,AutoExit:true},"automatic exit");
        editor.SetArtworkMotion(Animation.Fade);
        Click(Named<Button>(editor.Details,"左上"));
        Check(Math.Abs(editor.Document.Items[0].Bounds.CenterX-.15)<.01,"nine point position");
        Click(Named<Button>(editor.Details,"居中"));
        await Task.Delay(480);
        SaveLayout(editor.Details,Path.Combine(preview,"title-panel.png"),2);
        SaveLayout(editor,Path.Combine(preview,"title-edited.png"));
        editor.AddItem(new(ElementKind.Blur,.1,1.5,new(.19,.2,.3,.25)));
        Click(Named<Button>(editor.Adorners,"复制"));
        Check(editor.Document.Items[2].Start==.1&&editor.Document.Items[2].Bounds.X==.22,"quick duplicate mosaic");
        Click(Named<Button>(editor.Adorners,"删除"));
        Check(editor.Document.Items.Length==2,"quick delete");
        editor.Close();
        var export=Path.Combine(root,"标题成片.mp4");
        await tools.RenderAsync(reopened,new(),export,null,default);
        var data=await FF("-ss","0.6","-i",export,"-frames:v","1","-pix_fmt","bgra","-f","rawvideo","pipe:1");
        double mean=left.Zip(data,(l,r)=>Math.Abs(l-r)).Average();
        Check(mean<5&&left.Length==data.Length,"title export matches preview");
        Console.WriteLine($"PASS four title faces, inline Enter/Escape, one shared PNG, independent copy, undo, project roundtrip, decoded MAE {mean:F2}");
    }
}
