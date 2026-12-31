using System.IO;
using System.Windows.Controls;
using static DogSC.Windows.Fixtures;
using static DogSC.Windows.UiChecks;

namespace DogSC.Windows;

internal static class VideoAudioTests
{
    internal static async Task Run(string root,string? preview)
    {
        string P(string file)=>Path.Combine(root,file);
        string video=P("channel-test.mp4"),system=P("channel-system.wav"),mic=P("channel-mic.wav");
        await FF("-f","lavfi","-i","color=navy:r=30:d=4:s=192x108","-f","lavfi","-i","sine=f=510:d=4:r=48000",
            "-c:v","libx264","-c:a","aac",video);
        await FF("-f","lavfi","-i","sine=f=710:r=48000:d=4",system);
        await FF("-f","lavfi","-i","sine=f=1210:r=48000:d=4",mic);
        var asset=new Asset(mic,"麦克风",4){Duration=4,Start=1,End=2.8,Playhead=1.5};
        Check(MainWindow.AuditionSpan(asset,.4,false)==(.4,4d)&&MainWindow.AuditionSpan(asset,3.2,false)==(3.2,4d)
            &&MainWindow.AuditionSpan(asset,1.05,false)==(1.05,2.8)&&MainWindow.AuditionSpan(asset,null,false)==(1.5,2.8)
            &&asset.Start==1&&asset.End==2.8,"audition outside the selection keeps both trim handles");
        var tools=MediaTools.Find();
        var clip=await tools.ProbeAsync(video);
        var recording=Movie.From(new(clip,[],system,mic)) with{Sound=new(SystemVolume:.31,MicVolume:.85,MicDelay:.24)};
        var original=recording.Update(0,recording.Scenes[0].Edit with{Channels=new(.55,.67)});
        Pick first=new(SelectKind.Scene,0);
        var (film,focus)=original.Separate(first);
        Check(focus==new Pick(SelectKind.Element,0)&&film.Items.Length==2&&film.SoundItems.Length==2,"separate recording");
        var sys=film.Items[0];var voice=film.Items[1];Guid group=sys.Origin!.Group;
        Check(voice.Origin!.Group==group&&voice.Origin.Microphone&&voice.Audio.Voice&&!sys.Audio.Voice&&
            voice.Start==.24&&sys.Audio.Gain==.55&&voice.Audio.Gain==.67,"recording offsets and overrides");
        Check(MediaTools.SpeechSource(film,true).SoundItems.Single().File==mic&&
            MediaTools.SpeechSource(film,false).SoundItems.Length==2,"analysis chooses only requested channels");
        var normalized=film.Set(0,sys.Shift(.57)).Reconnect(group);
        Check(normalized.Film.Scenes[0].Edit==original.Scenes[0].Edit&&normalized.Film.Items.Length==0&&
            normalized.Target==first,"unchanged sound returns to native mixer");
        var pair=EditBundle.Capture(film,[first,focus,new(SelectKind.Element,1)]).Insert(film,film.Length);
        var id=pair.Scenes[1].Edit.VideoSound!.Detached!.Value;
        Check(group!=id&&pair.Reconnect(id).Film.Items.All(e=>e.Origin?.Group==group)&&
            pair.Duplicate(0).Scenes[1].Edit.VideoSound?.Detached!=group,"isolate copied groups");
        bool locked=false;
        try{(film with{Tracks=new([Lane.Audio],[])}).Reconnect(group);}
        catch(InvalidOperationException){locked=true;}
        Check(locked,"reconnect must respect track protection");
        async Task<Movie> Reopen(Movie m,string label)
        {
            var path=P("link-"+label+".dogscwin");
            await ProjectFile.SaveAsync(m,path);
            Check(!(await File.ReadAllTextAsync(path)).Contains("channel-test.mp4\\\\")&&
                !(await File.ReadAllTextAsync(path)).Contains(root.Replace("\\","\\\\")),"use relative sound paths");
            var reopened=await ProjectFile.OpenAsync(path,tools);
            Check(m.SoundItems.SequenceEqual(reopened.SoundItems),"linked clips changed on reopen");
            return reopened;
        }
        async Task<float[]> Audio(Movie m,string label)
        {
            string path=P("link-"+label+".m4a");
            await tools.RenderAsync(m,new(FormatKind.Audio),path,null,default);
            return await DecodeAudio(path);
        }
        var inspected=await Reopen(film,"separated");
        var a=await Audio(original,"native");
        var b=await Audio(inspected,"two");
        foreach(double at in new[]{.08,.31,1.9,3.25})
            Check(Math.Abs(Level(a,at)-Level(b,at))<.0015,"double audio after separating at "+at);
        var edited=inspected.Drop(0).Set(0,voice.Trim(.74,3.04).Shift(.21) with{Audio=voice.Audio with{Gain=.43,FadeIn=.4,FadeOut=.3}});
        var linked=edited.Split(1.65).Reconnect(group).Film;
        Check(linked.Items.Length==0&&linked.SoundItems.Length==2&&Math.Abs(linked.SoundItems[0].Start-.74)<1e-6&&
            linked.SoundItems[1].Start==1.65&&linked.SoundItems[1].Audio.FadeIn==0,"linked source-time sync after split");
        linked=await Reopen(linked,"split");
        var raw=await Audio(linked,"faded");
        double full=Level(raw,1.56);
        Check(full>.02&&Level(raw,.4)<.001&&Level(raw,.76)<full*.23&&Level(raw,1.67)>full*.93&&
            Level(raw,2.98)<full*.25&&Level(raw,3.11)<.001,"envelope over split without original channel leakage");
        var faster=linked.Update(0,linked.Scenes[0].Edit with{Speed=2});
        Check(Math.Abs(faster.SoundItems[0].Start-.37)<1e-5&&faster.SoundItems[0].Speed==2&&
            faster.SoundItems[0].Audio.FadeIn==.2,"retime linked clip");
        var external=Movie.From(new(clip,[]));
        var (separate,_)=external.Separate(first);
        Check((await Reopen(separate,"external")).Items.Single().File==video,"embedded audio uses existing file");
        var overlay=new Element(ElementKind.Video,.5,2.5,UnitRect.Full){Sound=true,File=video,SourceIn=.8,Speed=1.5};
        var layer=external.Add(overlay);
        var detached=layer.Separate(new(SelectKind.Element,0)).Film;
        var sound=detached.Items[1];
        var rejoined=detached.Set(1,sound.Trim(.8,2)).Reconnect(sound.Origin!.Group).Film;
        var shown=(await Reopen(rejoined,"overlay")).SoundItems.Single();
        Check(Math.Abs(shown.Start-.8)<1e-6&&Math.Abs(shown.SourceIn-1.25)<1e-6&&shown.Speed==1.5,"overlay source clock");
        var transfer=original.Split(2).TransferToOverlay(0,0,false);
        Check(transfer.SoundItems.Length==2&&transfer.SoundItems.Any(e=>e.File==mic&&e.Start==.24),"transfer independent recording channels");
        foreach(var source in new[]{linked,transfer})
        {
            string destination=Path.Combine(root,"独立声音副本");
            var gathered=await MediaCopy.CollectAsync(source,destination,default);
            Check(gathered.LinkedFiles.Any()&&gathered.LinkedFiles.All(file=>File.Exists(file)&&
                file.StartsWith(destination+Path.DirectorySeparatorChar)),"linked sound inside collected folder");
        }
        var editor=await OpenEditor();
        await editor.LoadVideoAsync(video);
        editor.Apply(original,.82,"");
        editor.PickObject(first);
        if(preview!=null)SaveLayout(editor.Details,Path.Combine(preview,"sound-channel.png"),2);
        Click(Named<Button>(editor.Details,"分离音频"));
        Check(editor.Document!.Items.Length==2,"split via inspector");
        if(preview!=null)SaveLayout(editor.Details,Path.Combine(preview,"sound-separated.png"),2);
        Click(Named<Button>(editor.Details,"音量"));
        editor.UpdateLayout();
        Check(!Children<CheckBox>(editor.Details).Any(),"fold levels independently");
        Click(Named<Button>(editor.Details,"音量"));
        Check(Named<CheckBox>(editor.Details,"有人说话时自动压低").IsEnabled,"expand levels");
        Click(Named<Button>(editor.Details,"重新关联到原视频"));
        Check(editor.Document.Items.Length==0&&editor.Document.Scenes[0].Edit.VideoSound==null,"reconnect via inspector");
        Click(editor.UndoButton);
        Check(editor.Document.Items.Length==2&&editor.Document.CanLink(editor.Document.Items[0].Origin!.Group),"reconnect is one undo");
        editor.Close();
        Console.WriteLine("PASS native and edited video audio, channel gain, mic clock, separation, split, trims, rate, lock, copy, overlay, portable reopen and undo");
    }
}
