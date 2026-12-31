using System.IO;
using static DogSC.Windows.Fixtures;

namespace DogSC.Windows;

internal static class ExportTests
{
    internal static async Task RunAsync(string folder)
    {
        string At(string name)=>Path.Combine(folder,name);
        var tools=MediaTools.Find();
        string video=At("clock.mp4"),tone=At("tone.m4a");
        await FF("-f","lavfi","-i","testsrc2=size=320x180:rate=30:duration=10.4","-c:v","libx264","-preset","ultrafast",video);
        await FF("-f","lavfi","-i","sine=frequency=600:sample_rate=48000:duration=0.65","-c:a","aac",tone);
        var movie=Movie.From(new(await tools.ProbeAsync(video),[])).Split(2.25).Split(4.5).Split(8);
        ExportOptions options=new(Encoder:EncoderKind.Software,Quality:18,FrameRate:30);
        movie=movie with {Sound=new(ExtraAudio:tone,ExtraStart:2.5),Output=options};
        var project=At("output.dogscwin");
        await ProjectFile.SaveAsync(movie,project);
        var reopened=await ProjectFile.OpenAsync(project,tools);
        Check(reopened.Output==options,"stored output");
        using var recovery=new RecoveryDraft(At("drafts"));
        _=recovery.WriteSoon(movie,"editing",2000);
        await recovery.WriteSoon(movie with{Name="已修改"},"editing",5);
        Check(!recovery.Pending().Any(),"active session lock");
        recovery.Dispose(); // Simulate loss of the process without its explicit Discard.
        using var nextSession=new RecoveryDraft(At("drafts"));
        var recovered=nextSession.Pending().Single();
        Check((await ProjectFile.OpenAsync(recovered.FullName,tools)).Name=="已修改","recovery of most recent edit");
        nextSession.Forget(recovered.FullName);
        Check(!nextSession.Pending().Any()&&File.Exists(project)&&File.Exists(video),"discard removes only draft");
        Console.WriteLine("PASS interrupted session recovery, isolation from active drafts and discard");
        Check(RenderPlan.Canvas(movie,1080)==(1920,1080)&&RenderPlan.Canvas(movie with{View=movie.View with {Aspect=9/16d}},1440)==(1440,2560),"target pixels");
        var trim=new ExportScope(1,2);
        var plan=RenderPlan.Create(movie,options,trim);
        Check(plan.Parts[0].FirstFrame==68&&plan.FrameCount==172&&plan.Parts[0].Index==1,"selection keeps project clock");
        var only=At("slice.mp4");
        using var prepared=new ExportCache();
        prepared.Connect(project);
        var delivery=new Delivery(movie,options,trim,only);
        delivery.Begin(prepared,false);
        await delivery.Completion;
        if(delivery.Error!=null)throw delivery.Error;
        Check(Math.Abs(delivery.Result!.Value.Duration-172/30d)<.0001,"scope duration");
        var samples=await DecodeAudio(only);
        Check(Level(samples,.05)<.002&&Level(samples,.4)>.015&&Level(samples,1.25)<.002,"selection offset audio");
        await prepared.PrepareAsync(movie,options,tools);
        Check(prepared.PreparedFor(movie,options)&&prepared.Bytes>0&&!prepared.PreparedFor(movie,options with{FrameRate=60}),"cache options");
        var all=At("entire.mp4");
        var copy=await tools.RenderAsync(movie,options,all,null,default,prepared:prepared);
        Check(copy.Encoder.Contains("已复用")&&Math.Abs(copy.Duration-10.4)<.001,"cache reuse");
        var want=await FF("-i",all,"-an","-vf","select='eq(n,68)+eq(n,135)+eq(n,238)'","-fps_mode","passthrough","-pix_fmt","rgb24","-f","rawvideo","pipe:1");
        var got=await FF("-i",only,"-an","-vf","select='eq(n,0)+eq(n,67)+eq(n,170)'","-fps_mode","passthrough","-pix_fmt","rgb24","-f","rawvideo","pipe:1");
        Check(got.Length==320*180*3*3&&got.SequenceEqual(want),"selected output preview pixel parity");
        using var persisted=new ExportCache();
        persisted.Connect(project);
        await persisted.PrepareAsync(reopened,options,tools,true);
        Check(persisted.PreparedFor(reopened,options)&&persisted.Bytes==prepared.Bytes,"reopen persistent export cache");
        RenderStorage.ClearOthers(project);
        Check(RenderStorage.Usage(project) is {Current:>0,Other:0},"cache cleanup keeps current project");
        using var other=new ExportCache();
        other.Connect(At("other.dogscwin"));
        await other.PrepareAsync(movie,options,tools,true);
        Check(!other.PreparedFor(movie,options),"isolate projects");
        persisted.Reset();
        var edited=reopened with {Sound=reopened.Sound with{Mute=true}};
        await persisted.PrepareAsync(edited,options,tools,true);
        Check(!persisted.PreparedFor(edited,options),"mix invalidates prepared export");
        File.SetLastWriteTimeUtc(tone,File.GetLastWriteTimeUtc(tone).AddSeconds(-5));
        Check(!prepared.PreparedFor(movie,options),"cache stale media");
        var stopFile=At("cancel.mp4");
        await File.WriteAllTextAsync(stopFile,"before");
        var stop=new Delivery(movie,options,null,stopFile);
        stop.Begin(prepared,true);
        stop.Cancel();await stop.Completion;
        Check(stop.Error is OperationCanceledException&&File.ReadAllText(stopFile)=="before","cancel preserves existing destination");
        prepared.Reset();
        Check(prepared.Bytes==0,"clear prepared output");
        Console.WriteLine("PASS project export profiles, selected frames, project audio clock, background reuse, invalidation and cancel");
    }
}
