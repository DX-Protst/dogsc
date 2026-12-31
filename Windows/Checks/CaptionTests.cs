using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using static DogSC.Windows.Fixtures;
using static DogSC.Windows.UiChecks;

namespace DogSC.Windows;

internal static class CaptionTests
{
    internal static async Task Run(string root,string preview)
    {
        var red=SubtitleAppearance.From(new(CaptionColor:"FF2400"));
        Subtitle[] rough=[new(0,1.7,"呃啊今天，嗯 1,200.50 啊！！\nHello, world!",red),new(1.7,2,"嗯！"),new(2,3.8,"好的！")];
        var clean=CaptionText.Normalize(rough);
        Check(clean.Length==2&&clean[0]==(rough[0] with{Text="今天 1,200.50\nHello world"})&&clean[1]==(rough[2] with{Text="好的"}),"clean fillers, amounts, timing and secondary");
        var split=CaptionText.Split(new(1,4,"收藏照片\nSave your photos",red),2);
        Check(split is {} halves&&halves.first.Text=="收藏\nSave your"&&halves.second.Text=="照片\nphotos"&&
            halves.first.End==2.5&&halves.first.End==halves.second.Start&&halves.second.Appearance==red,"bilingual, appearance, word safe");
        Check(CaptionText.Split(new(0,2,"👧🏽拍照"),2)==null&&CaptionText.Split(new(0,2,"e\u0301拍照"),1)==null,"grapheme safety");
        Check(CaptionText.NewAt(rough,.6,6) is {Start:3.8,End:5.8}&&CaptionText.NewAt(rough,0,3.85)==null,"skip occupied spans");
        string srt=Path.Combine(root,"两行.srt");
        await Subtitles.SaveLanguagesAsync(srt,rough);
        var main=await Subtitles.ReadAsync(srt,default);
        var second=await Subtitles.ReadAsync(Path.ChangeExtension(srt,"secondary.srt"),default);
        Check(main.Length==3&&main.All(c=>!c.Text.Contains('\n'))&&second.Single()==new Subtitle(0,1.7,"Hello, world!"),"separate secondary SRT");
        float[] levels=Enumerable.Repeat(-70f,600).ToArray();
        Array.Fill(levels,-21f,60,380);levels[14]=-20;levels[15]=-24;
        var quiet=CaptionSpeech.Groups(levels);
        Check(quiet.Length==2&&quiet[0]==new SpanTime(0,.6)&&quiet[1]==new SpanTime(4.4,6),"discard brief noise impulses");
        Check(CaptionSpeech.Settle([new(0,.2,"a"),new(.7,4,"b")],quiet).SequenceEqual([new Subtitle(0,.2,"a"),new Subtitle(.7,4,"b")]),
            "silent or voiced entire cue remains untouched");

        string source=Path.Combine(root,"合成语音间隔.mp4");
        await FF("-f","lavfi","-i","color=#3450a5:s=960x540:r=30:d=4","-f","lavfi","-i",
            "aevalsrc=exprs='if(between(t,0.3,1.4)+between(t,2.1,3.3),0.3*sin(2*PI*770*t),0)':d=4:s=48000",
            "-c:v","libx264","-c:a","aac",source);
        var tools=MediaTools.Find();
        var film=Movie.From(new(await tools.ProbeAsync(source),[])).WithSubtitles(clean).Split(1);
        foreach(var mode in new[]{Animation.Fade,Animation.Rise,Animation.Pop,Animation.Type})
        {
            var appearance=SubtitleAppearance.From(film.View with{Caption=new(Entrance:mode,Alpha:.8),CaptionSize=.055});
            var clip=film.WithSubtitles([new(.55,1.88,"做一行连续的字幕\nAcross the edit",appearance)]);
            var left=await tools.ExactAsync(clip,clip.Locate(.985),480,270,default);
            var right=await tools.ExactAsync(clip,clip.Locate(1.001),480,270,default);
            Check(left.SequenceEqual(right),"stable subtitle over cut: "+mode);
        }
        var aligned=await tools.AlignCaptionsAsync(film,true,null,default);
        Check(aligned[0] is {Start:>.27 and <.33,End:>1.38 and <1.46}&&aligned[1] is {Start:>2.07 and <2.14,End:>3.28 and <3.36}
            &&aligned[0].Text==clean[0].Text&&aligned[0].Appearance==red,"align across cut: "+string.Join(',',aligned));
        var speed=film.Update(0,film.Scenes[0].Edit with{Speed=2});
        var faster=await tools.AlignCaptionsAsync(speed,true,null,default);
        Check(faster[0] is {Start:>.09 and <.21,End:>.88 and <.97}&&faster[1].Start is >1.55 and <1.67,"speech clock after speed change");
        using var cancel=new CancellationTokenSource();
        cancel.Cancel();
        try{await tools.AlignCaptionsAsync(film,true,null,cancel.Token);throw new Exception("ignored cancellation");}
        catch(OperationCanceledException){}
        var path=Path.Combine(root,"重复字幕.dogscwin");
        var repeated=film.WithSubtitles([new(0,1.4,"好"),new(1.4,1.9,"好"),new(1.9,2.4,"好")]);
        await ProjectFile.SaveAsync(repeated,path);
        Check((await ProjectFile.OpenAsync(path,tools)).Subtitles().Length==3,"preserve adjacent repeated lines across cut and save");
        Console.WriteLine($"PASS caption text and adaptive silence. Voice intervals {aligned[0].Start:f2}–{aligned[0].End:f2}, {aligned[1].Start:f2}–{aligned[1].End:f2}");
        var editor=await OpenEditor();
        await editor.LoadVideoAsync(source);
        editor.Apply(film,.47,"");
        var session=new AssistantSession(editor,Path.Combine(root,"字幕助手"),false);
        await session.Call("timeline_get",AgentJson.Data(new{}),default);
        await session.Call("subtitles_align_to_speech",AgentJson.Data(new{}),default);
        Check(editor.Document!.Subtitles().SequenceEqual(aligned)&&session.Undo(),"assistant aligns without transcription");
        editor.Apply(film.WithSubtitles([new(.05,1.82,"点一下「收藏到相册」"),new(1.82,3.25,"给新相册起个名字\nName your new album."),new(3.25,3.66,"点「保存」就收好了")]),2.32,"");
        editor.Prefs.SubtitleStylesExpanded=false;
        editor.ShowPage(DrawerPage.Subtitles);
        editor.CaptionList.SelectedIndex=1;
        await Task.Delay(280);
        Check(editor.AssistantTime==2.32&&editor.CueText.Text=="给新相册起个名字"&&editor.SecondText.Text=="Name your new album.","select retains playhead");
        SaveLayout(editor,Path.Combine(preview,"caption-editor.png"));
        SaveLayout(editor.Details,Path.Combine(preview,"caption-controls.png"),2);
        SaveLayout(editor.TextPanel,Path.Combine(preview,"caption-lines.png"),2);
        var menu=editor.CaptionOptions();
        menu.Left=menu.Top=-20000;menu.ShowActivated=false;menu.Show();
        await Task.Delay(50);
        SaveLayout(menu,Path.Combine(preview,"caption-menu.png"),2);
        Check(Named<Button>(menu,"整理字幕").IsEnabled&&Named<Button>(menu,"对齐语音").IsEnabled,"cue tools enabled");
        menu.Close();
        Click(editor.CueStyles);
        await Task.Delay(120);
        Check(editor.AllCueControls.IsVisible&&Children<Slider>(editor.AllCueControls).Count()==3,"expand shared styles in place");
        SaveLayout(editor.TextPanel,Path.Combine(preview,"caption-shelf.png"),2);
        Click(editor.CueStyles);
        editor.UpdateLayout();
        var field=Children<TextBox>(editor.CaptionList).ElementAt(1);
        void Focus(TextBox box,bool enter)=>box.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice,1,
            enter?null:box,enter?box:null){RoutedEvent=enter?Keyboard.GotKeyboardFocusEvent:Keyboard.LostKeyboardFocusEvent});
        void KeyTo(Key key)=>field.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(field)!,1,key)
            {RoutedEvent=Keyboard.PreviewKeyDownEvent});
        var before=editor.Document;
        int undo=editor.AssistantUndoDepth;
        Focus(field,true);
        field.SetCurrentValue(TextBox.TextProperty,"改一改");
        Check(editor.CaptionPreview?.Subtitles().Any(c=>c.Text.StartsWith("改一改"))==true&&editor.CueText.Text=="改一改"&&editor.Document==before,"live preview isolated");
        KeyTo(Key.Escape);
        Check(editor.CaptionPreview==null&&editor.Document==before&&field.Text=="给新相册起个名字","escape restores");
        Focus(field,true);
        field.SetCurrentValue(TextBox.TextProperty,"我");
        field.SetCurrentValue(TextBox.TextProperty,"我的相册");
        Focus(field,false);
        Check(editor.AssistantUndoDepth==undo+1&&editor.Document.Subtitles()[1].Text=="我的相册\nName your new album.","one undo per commit");
        Focus(field,true);
        field.CaretIndex=2;KeyTo(Key.Enter);
        var cues=editor.Document.Subtitles();
        Check(cues.Length==4&&cues[1].Text=="我的\nName your"&&cues[2].Text=="相册\nnew album."&&cues[1].End==cues[2].Start,"split with translation at caret");
        Click(editor.CueAdd);
        Check(editor.Document.Subtitles().Last().Text=="新字幕"&&editor.Document.Subtitles().Last().Start==3.66,"add skips occupied lines");
        Click(Named<Button>(editor.Details,"删除字幕"));
        Check(editor.Document.Subtitles().Length==4,"remove selected only");
        var updated=editor.Document.WithSubtitles([new(.15,1.7,"一行字幕\nA subtitle"),new(1.9,3,"稍后")]);
        updated=updated.Update(0,updated.Scenes[0].Edit with{HintBlocks=[new(.2,.97,HintKind.Typing)]});
        editor.Apply(updated,.58,"");
        editor.PickMany([new(SelectKind.Caption,0),new(SelectKind.Caption,1)],new(SelectKind.Caption,0));
        await WaitFor(()=>editor.VisibleTextLayers().Count()==2,"subtitle and hint hits");
        Point Center(SelectKind kind)
        {
            var bounds=editor.VisibleTextLayers().First(t=>t.Target.Kind==kind).Bounds;
            return new(bounds.Left+bounds.Width/2,bounds.Top+bounds.Height/2);
        }
        int depth=editor.AssistantUndoDepth;
        Check(editor.SelectTextLayer(Center(SelectKind.Caption)),"select caption on canvas");
        editor.FinishCaptionPosition(Center(SelectKind.Caption)-new Vector(0,75));
        Check(editor.AssistantUndoDepth==depth+1&&editor.Document.Subtitles().All(c=>c.Appearance?.Caption.Margin>.14),
            "one grouped subtitle move");
        await WaitFor(()=>editor.VisibleTextLayers().Count()==2,"refresh hit testing");
        Check(editor.SelectTextLayer(Center(SelectKind.Caption)),"begin moving");
        editor.FinishCaptionPosition(cancel:true);
        Check(editor.AssistantUndoDepth==depth+1,"cancel without mutation");
        editor.Prefs.ShowKeys=false;
        Check(editor.SelectTextLayer(Center(SelectKind.Key))&&editor.Prefs.ShowKeys,"open hint track from canvas");
        SaveLayout(editor,Path.Combine(preview,"caption-dragged.png"));
        editor.Close();
        Console.WriteLine("PASS caption shelf, assistant, draft preview, focus, cancel, single undo, split, insert and remove");
    }
}
