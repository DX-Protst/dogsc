using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using static DogSC.Windows.Fixtures;
using static DogSC.Windows.UiChecks;

namespace DogSC.Windows;

internal static class PreviewRangeTests
{
    internal static async Task RunAsync(string root,string preview)
    {
        var tools=MediaTools.Find();
        string path=Path.Combine(root,"所选范围.dogscwin"),media=Path.ChangeExtension(path,"mp4");
        await FF("-f","lavfi","-i","testsrc2=size=640x360:rate=60:d=5","-pix_fmt","yuv420p","-c:v","libx264","-preset","ultrafast",media);
        var source=Movie.From(new(await tools.ProbeAsync(media),[]));
        var film=(source with{View=Looks.Default() with{Inset=.06,Zoom=1}}).Split(1.2).Split(2.4).Split(3.7);
        film=film.Add(new(ElementKind.Title,0,4,new(.25,.22,.5,.28))
            {Title=new(Text:"预渲染",Size:28),Transition=new(Animation.Pop,Animation.Fade)});
        Check(TimelinePreview.Size(film)==(640,360),"avoid upscaling");
        var big=source.Scenes[0].Source with{Video=source.Scenes[0].Source.Video with{Width=3840,Height=2160}};
        Check(TimelinePreview.Size(Movie.From(big))==(1920,1080),"1080 cap");
        SpanTime[] ranges=[new(2.4,3.7),new(0,.85),new(.55,1.2),new(0,0)];
        PreviewBand[] frames=[new(0,72),new(144,222)];
        Check(PreviewBand.Frames(ranges,film.Length).SequenceEqual(frames),"merge overlaps and preserve the 1.2 second hole");
        var html=film.Add(new(ElementKind.Html,0,4,UnitRect.Full));
        Check(PreviewBand.Pieces(html,frames).All(u=>u.Band.Count<=30),"HTML packets at most 1/2 second");
        await ProjectFile.SaveAsync(film,path);
        var editor=await OpenEditor();
        await editor.LoadVideoAsync(path);
        await WaitFor(()=>editor.Transport.IsEnabled,"video for pre-render");
        var cache=editor.Previews;
        string? error=null;
        cache.Failed+=s=>error=s;
        void Toggle()=>editor.PlayButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Pick[] chosen=[new(SelectKind.Scene,2),new(SelectKind.Scene,0)];
        editor.PickMany(chosen,chosen[0]);
        var actual=editor.SelectedTimes(chosen[1],.125);
        Check(PreviewBand.Frames(actual,5).SequenceEqual(frames),"mixed selection times");
        editor.Seek(.12);Toggle();
        var actions=editor.PreviewActions(actual,"预渲染所选范围");
        Check(actions.Length==1&&actions[0].Title=="预渲染所选范围","render selection action");
        actions[0].Handler();
        await Task.Delay(130);
        Check(editor.IsPlaying&&cache.Held&&cache.Busy&&cache.Ready.Length==0&&cache.Pending.SequenceEqual(frames),
            "nonblocking queue during playback");
        SaveLayout(editor.Rail,Path.Combine(preview,"preview-pending.png"));
        bool progress=false;
        void First()
        {
            if(cache.Writing is {Count:>0})progress=true;
            if(cache.Ready.Length>0&&cache.Busy)cache.Cancel();
        }
        cache.Changed+=First;
        Toggle();await cache.Completion.WaitAsync(TimeSpan.FromSeconds(30));
        cache.Changed-=First;
        Check(error==null&&progress&&cache.Ready.SequenceEqual(frames.Take(1))&&!cache.Busy,error??"cancel keeps full chunks only");
        await cache.Begin(tools,actual);
        Check(error==null&&cache.Ready.SequenceEqual(frames)&&cache.PieceCount==2,error??"fill only missing frames");
        Check(editor.PreviewActions(actual,"预渲染标记范围") is [{Title:"清除预渲染"}],"fully cached selection");
        SaveLayout(editor.Rail,Path.Combine(preview,"preview-ready.png"));
        Check(cache.Frame(1.6)==null,"live gap");
        const double t=2.85;
        await WaitFor(()=>cache.Frame(t)!=null,"random seek to JPEG");
        var bitmap=cache.Frame(t)!;
        var raw=await tools.ExactAsync(film,film.Locate(t),640,360,default);
        var composited=new byte[raw.Length];bitmap.CopyPixels(composited,640*4,0);
        var mae=raw.Zip(composited,(a,b)=>Math.Abs(a-b)).Average();
        Check(mae<5,"cached vs exact MAE "+mae);
        editor.Seek(.1);Toggle();
        await WaitFor(()=>editor.ShownPrepared>0,"prepared playback in WPF");
        Check(editor.CachedPanel.Source!=null&&editor.IsPlaying,"prepared picture active");
        Toggle();
        Check(editor.CachedPanel.Source==null&&!editor.IsPlaying&&editor.Composed.Source!=null,"paused original canvas");
        var before=editor.Document!;
        editor.Apply(before with{Sound=before.Sound with{SystemVolume=.45}},.1,"");
        Check(cache.Ready.SequenceEqual(frames),"audio edits keep video");
        cache.Clear([new(18,42)]);
        PreviewBand[] kept=[new(0,18),new(42,72),frames[1]];
        Check(cache.Ready.SequenceEqual(kept)&&cache.Frame(.4)==null,"partial clear preserves neighbours");
        editor.Close();
        var reopened=await ProjectFile.OpenAsync(path,tools);
        using var saved=new TimelinePreview();
        saved.Attach(reopened,path);
        await saved.Completion;
        Check(saved.Ready.SequenceEqual(kept),"saved project restore after restart");
        saved.Attach(reopened with{View=reopened.View with{Inset=.15}},path);
        await saved.Completion;
        Check(saved.Ready.Length==0,"invalidate visual edit");
        saved.Attach(reopened,path);
        await saved.Completion;
        File.SetLastWriteTimeUtc(media,DateTime.UtcNow.AddSeconds(12));
        saved.Validate();await saved.Completion;
        Check(saved.Ready.Length==0,"invalidate changed footage");
        Check(RenderStorage.Usage(path).Current>0,"persistent bytes");
        RenderStorage.Clear(path);
        Check(RenderStorage.Usage(path).Current==0,"per-project clear");
        Console.WriteLine($"PASS 60 fps timeline cache, disjoint selection, suspend, cancel, partial clear, restore and invalidation, playback MAE {mae:F2}");
    }
}
