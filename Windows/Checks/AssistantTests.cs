using System.IO;
using System.Diagnostics;
using System.Text.Json;
using SkiaSharp;
using static DogSC.Windows.Fixtures;

namespace DogSC.Windows;

internal static class AssistantTests
{
    private static async Task Pipe(MainWindow editor,string root)
    {
        var session=new AssistantSession(editor,root,true,external:true);
        using var server=new AssistantBridge(session);
        var start=new ProcessStartInfo(AssistantBridge.Executable){CreateNoWindow=true,UseShellExecute=false,RedirectStandardInput=true,
            RedirectStandardOutput=true,RedirectStandardError=true,StandardInputEncoding=new System.Text.UTF8Encoding(false),
            StandardOutputEncoding=new System.Text.UTF8Encoding(false)};
        foreach(var arg in server.Args)start.ArgumentList.Add(arg);
        using var client=Process.Start(start)!;
        int key=0;
        async Task<JsonElement> Send(string method,object args)
        {
            int id=++key;
            await client.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new{jsonrpc="2.0",id,method,@params=args}));
            await client.StandardInput.FlushAsync();
            var text=await client.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(12));
            if(text==null)throw new Exception("MCP disconnected "+await client.StandardError.ReadToEndAsync());
            var result=JsonSerializer.Deserialize<JsonElement>(text);
            Check(result.Number("id")==id,"request id");return result.Field("result");
        }
        try
        {
            var init=await Send("initialize",new{protocolVersion="2025-06-18"});
            Check(init.Text("protocolVersion")=="2025-06-18","MCP version");
            await client.StandardInput.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}");
            Check((await Send("tools/list",new{})).List("tools").Length==ToolCatalog.All.Length,"MCP tool list");
            var status=await Send("tools/call",new{name="timeline_get",arguments=new{}});
            Check(status.List("content")[0].Text("text",max:65536).Contains("revision"),"MCP timeline");
            int count=editor.Document!.AllBookmarks().Length;
            var result=await Send("tools/call",new{name="marker_add",arguments=new{start=2.6,end=2.9,name="通过命名管道添加"}});
            Check(!result.Flag("isError")&&editor.Document.AllBookmarks().Length==count+1,"MCP marker");
            var view=await Send("tools/call",new{name="canvas_snapshot",arguments=new{time=.5}});
            Check(view.List("content")[1].Text("mimeType")=="image/jpeg","MCP frame");
            var failure=await Send("tools/call",new{name="media_import",arguments=new{paths=new[]{"notAnAsset"}}});
            Check(failure.Flag("isError")&&session.Undo(),"MCP failure isolated from undo");
            client.StandardInput.Close();
            await client.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
            Check(client.ExitCode==0,"MCP relay exited");
        }
        finally{if(!client.HasExited)client.Kill(true);}
        Console.WriteLine("PASS real Windows stdio and named pipe, handshake, tool results, marker transaction, JPEG and disconnect");
    }
    private static async Task Rejected(Func<Task> run,string message)
    {
        try{await run();}
        catch(Exception e)when(e is InvalidDataException or InvalidOperationException or OperationCanceledException){return;}
        throw new InvalidOperationException("expected failure: "+message);
    }
    internal static async Task RunAsync(string root,string preview)
    {
        bool prior=Sky.Reduce;Sky.Reduce=true;
        string media=Path.Combine(root,"现场.mp4"),project=Path.Combine(root,"助手.dogscwin"),art=Path.Combine(root,"附件.png");
        await FF("-f","lavfi","-i","testsrc2=s=640x360:r=30:d=4","-f","lavfi","-i","sine=frequency=660:duration=4",
            "-af","volume=0:enable='between(t,1,2.4)'","-c:v","libx264","-preset","ultrafast","-c:a","aac",media);
        await FF("-f","lavfi","-i","color=green:s=320x200:d=1","-frames:v","1",art);
        var film=Movie.From(new(await MediaTools.Find().ProbeAsync(media),[new(.4,.3,.4)]))
            .WithSubtitles([new(.1,.86,"你好"),new(2.5,3.8,"这是演示")]).PlaceMark(.6,.2,name:"开头").Duplicate(0);
        await ProjectFile.SaveAsync(film,project);
        var editor=await UiChecks.OpenEditor();
        await editor.LoadVideoAsync(project);
        await UiChecks.WaitFor(()=>editor.Transport.IsEnabled,"agent fixture");
        var available=ToolCatalog.All.Select(t=>AgentJson.Data(t.Schema())).ToArray();
        Check(available.Length>=35&&available.All(t=>t.Field("inputSchema").Text("type")=="object"),"tool catalog");
        var session=new AssistantSession(editor,Path.Combine(root,"助手工作区"),true,[new(art)]);
        var events=new List<AssistantEvent>();session.Activity+=events.Add;
        Task<AgentReply> Call(string name,object args)=>session.Call(name,AgentJson.Data(args),default);
        var first=editor.Document!;
        await Rejected(()=>Call("marker_add",new{start=.6}),"write before read");
        var info=AgentJson.Data((await Call("timeline_get",new{})).Value);
        Check(info.List("main").Length==2&&info.Field("project").List("markers").Length==2&&
            !info.GetRawText().Contains("Users"),"multiple use, anonymous handles");
        string revision=info.Text("revision");
        await Call("marker_add",new{start=1.2,end=1.9,name="示范",revision});
        await Rejected(()=>Call("marker_add",new{start=.6,revision}),"stale revision");
        await Call("zoom_add",new{start=.3,end=1.5,x=.25,y=.3,scale=2});
        await Call("motion3d_add",new{start=1.5,end=3.4,rotationY=30});
        await Call("title_add",new{start=1.5,end=2.2,text="演示标题"});
        await Call("highlight_add",new{start=.75,end=1.1,x=.2,y=.2,width=.5,height=.35,style="blur"});
        var frames=await Call("canvas_review",new{times=new[]{2.4,.82}});
        Check(frames.Images?.Length==2&&events.Where(e=>e.Image!=null).Select(e=>e.Times[0].Start).SequenceEqual([.82,2.4]),
            "read real frames in order");
        using(var decoded=SKBitmap.Decode(frames.Images![0]))Check(decoded.Width==640,"encoded frame");
        await Call("subtitles_update_text",new{cues=new[]{new{id="c1",text="您好",secondary="Hello"}}});
        await Call("timeline_update",new{changes=new[]{new{id="e3",patch=new{text="更新标题",opacity=.92}}}});
        var beforeError=editor.Document!;
        await Rejected(()=>Call("timeline_update",new{changes=new object[]{new{id="e3",patch=new{opacity=.1}},new{id="e4",patch=new{file=art}}}}),"cannot write paths");
        Check(ReferenceEquals(beforeError,editor.Document),"transactional failure");
        await Rejected(()=>Call("timeline_add_sticker",new{path=art,start=2.0,end=2.6}),"raw file not accepted");
        await Call("timeline_add_sticker",new{path="asset1",start=2.0,end=2.6});
        const string html="<html><meta name='dogsc-duration' content='1'><body style='background:#2424ff'>DogSC</body></html>";
        await Call("html_create",new{html,name="动效",start=1.75});
        var old=editor.Document!.Items[5].File!;
        await Call("html_update",new{id="e6",html=html.Replace("DogSC","Windows")});
        Check(File.Exists(old)&&File.ReadAllText(old)==html&&editor.Document.Items[5].File!=old,"original HTML preserved");
        var speech=AgentJson.Data((await Call("audio_analyze_edits",new{})).Value);
        Check(speech.List("pauses").Length>=2&&speech.List("words").Length==4,"voice analysis");
        var analysisId=speech.Text("analysisId");
        var cuts=new{analysisId,pauses=new[]{new{id=0,keep=.35}}};
        var review=AgentJson.Data((await Call("audio_preview_cuts",cuts)).Value);
        Check(review.Number("duration")<8&&editor.Document.Length==8,"read-only preview");
        await Call("timeline_cut",cuts);
        Check(Math.Abs(editor.Document.Length-review.Number("duration"))<.0001,"applied range");
        Check(editor.AssistantUndoDepth==1&&session.CanUndo&&session.Undo(),"one undo for turn");
        Check(editor.Document.Items.Length==0&&editor.Document.Length==8&&editor.Document.Subtitles()[0].Text=="你好","undo restores media");
        await Call("timeline_get",new{});
        var manual=editor.Document with{Tracks=editor.Document.Tracks.Toggle(Lane.Title,true)};
        editor.Apply(manual,0,"");
        await Rejected(()=>Call("marker_add",new{start=.9}),"manual edit invalidates writes");
        await Call("timeline_get",new{});
        await Rejected(()=>Call("title_add",new{start=.5,end=1.25,text="锁定"}),"respect track lock");
        using var stop=new CancellationTokenSource();stop.Cancel();
        await Rejected(()=>session.Call("timeline_cut",AgentJson.Data(new{ranges=new[]{new{start=.5,end=1.25}}}),stop.Token),"cancel");
        var locked=new AssistantSession(editor,root,false);
        await Rejected(()=>locked.Call("canvas_snapshot",AgentJson.Data(new{time=.2}),default),"opt-in for frames");
        Check(editor.Document==manual,"no change on blocked operation");
        Console.WriteLine($"PASS {available.Length} tool schemas, scoped media, frames, voice, markers, graphics, transactional edits, one undo, stale data and locks");
        await Pipe(editor,root);
        editor.Close();Sky.Reduce=prior;
    }
}
