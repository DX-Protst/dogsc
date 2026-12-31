using System.IO;
using System.Diagnostics;
using System.Text.Json;
using SkiaSharp;
using static DogSC.Windows.Fixtures;

namespace DogSC.Windows;

internal static class AssistantTests
{
    // Simulate only local CLI wire formats. No credentials, browser or remote request.
    internal static int FakeCli(string[] args)
    {
        Console.InputEncoding=Console.OutputEncoding=new System.Text.UTF8Encoding(false);
        if(args.Contains("--version")){Console.WriteLine("mock 1.2.3");return 0;}
        AssistantKind kind=Enum.Parse<AssistantKind>(args[1]);
        if(args.Length<5)
        {
            Console.WriteLine(kind switch{AssistantKind.Codex=>"Logged in using a fixture",
                AssistantKind.Claude=>"{\"loggedIn\":true}",_=>"Gemini 1"});
            return 0;
        }
        string text=Console.In.ReadToEnd();
        if(text.Split("Current user request:").Last().Contains("wait-fixture")){Thread.Sleep(8000);return 3;}
        if(kind==AssistantKind.Antigravity)
        {
            if(!File.Exists(Path.Combine(".agents","mcp_config.json")))return 4;
            text=JsonSerializer.Deserialize<JsonElement>(text).Field("message").List("content")[0].Text("text");
        }
        if(!text.Contains("你好")||args.Any(a=>a.Contains("你好")))return 5;
        object answer=kind switch
        {
            AssistantKind.Codex=>new{type="item.completed",item=new{type="agent_message",text="收到编辑请求"}},
            AssistantKind.Claude=>new{type="result",result="收到编辑请求",is_error=false},
            _=>new{@event="result",result=new{status="SUCCESS",response="收到编辑请求"}}
        };
        Console.WriteLine(JsonSerializer.Serialize(answer));return 0;
    }
    private static async Task Cli(AssistantSession session)
    {
        foreach(var kind in AssistantCli.Providers)
        {
            var executable=new CliProgram(Path.Combine(AppContext.BaseDirectory,"Checks.exe"),["--fake-cli",kind.ToString()]);
            var cli=await AssistantCli.Check(kind,null,default,executable);
            Check(cli.Status==CliStatus.Ready&&cli.Version=="1.2.3",kind+" login detection");
            string answer=await AssistantCli.Ask(cli,session,"你好\n\" & %",[],"","",_=>{},default);
            Check(answer=="收到编辑请求",kind+" stdin and JSON response");
            using var timeout=new CancellationTokenSource(300);
            await Rejected(()=>AssistantCli.Ask(cli,session,"wait-fixture",[],"","",_=>{},timeout.Token),"interrupt CLI");
            Check(timeout.IsCancellationRequested,"stopped by user");
        }
        Console.WriteLine("PASS isolated mock CLI processes for Codex, Claude and Antigravity: status, Unicode stdin, JSON stream and cancellation");
    }
    private static async Task ChatUi(MainWindow editor,string project,string preview)
    {
        void Save(string name)=>UiChecks.SaveLayout(editor.Drawer,Path.Combine(preview,"chat-"+name+".png"),2);
        editor.Connections[AssistantKind.Codex]=new(AssistantKind.Codex,CliStatus.Ready,"1.2.3",
            new CliProgram(Path.Combine(AppContext.BaseDirectory,"Checks.exe"),["--fake-cli","Codex"]));
        editor.ShowPage(DrawerPage.Assistant);
        await Task.Delay(250);Save("setup");
        editor.Prefs.Assistant=AssistantKind.Codex;editor.ShowPage(DrawerPage.Assistant);
        await Task.Delay(100);Save("empty");
        var quick=editor.ShowQuickPrompt();
        UiChecks.SaveLayout(quick,Path.Combine(preview,"quick.png"),2);quick.Close();
        editor.AskAssistant("你好，wait-fixture");editor.AskAssistant("你好，第二条");
        Check(editor.AssistantWorking&&editor.QueueLength==1,"queue and keep first");
        editor.Rail.AssistantActivity(new("检查画面",[new(1.4,1.4)],Lane.Picture,3,5,true,Image:[1]));
        await Task.Delay(450);Save("waiting");
        UiChecks.SaveLayout(editor.Rail,Path.Combine(preview,"chat-rail.png"));
        editor.CancelAssistant();
        await UiChecks.WaitFor(()=>!editor.AssistantWorking,"stop mock work");
        Check(editor.QueueLength==0&&editor.Chat.Messages[^1].Text=="已停止","stop clears queue");
        editor.AskAssistant("你好，第三条");editor.AskAssistant("你好，第四条");
        await UiChecks.WaitFor(()=>editor.Chat.Messages.Count==6&&!editor.AssistantWorking,"continue queued turn");
        Check(editor.Chat.Messages[^1].Text=="收到编辑请求","mock chat result "+editor.Chat.Messages[^1].Text);
        editor.Prefs.Assistant=AssistantKind.Local;editor.ShowPage(DrawerPage.Assistant);
        editor.AskAssistant("添加标题 开头文字");
        await UiChecks.WaitFor(()=>!editor.AssistantWorking,"local turn");
        if(editor.Document!.Tracks.Locked.Contains(Lane.Title))
        {
            Check(editor.Chat.Messages[^1].Text.Contains("锁定"),"local error status");
            var film=editor.Document;
            editor.Apply(film with{Tracks=film.Tracks.Toggle(Lane.Title,true)},0,"");
            editor.AskAssistant("添加标题 开头文字");
            await UiChecks.WaitFor(()=>!editor.AssistantWorking,"editable turn");
        }
        Check(editor.Document.Items.Any(e=>e.Kind==ElementKind.Title&&e.Title.Text=="开头文字"),"local title committed");
        var line=editor.Chat.Messages[^1];
        Check(line.Session?.CanUndo==true&&line.Steps.Count>0,"review changes card");
        await Task.Delay(250);
        editor.ShelfScroll.ScrollToEnd();Save("result");
        Check(Conversations.Open(project).Current.Messages.Count==editor.Chat.Messages.Count,"saved chat history");
        editor.ConnectBridge();Check(editor.ExternalConfig!=null,"opt-in external access");
        editor.DisableBridge();Check(editor.ExternalConfig==null,"disconnect external");
        Console.WriteLine("PASS setup, quick prompt, cancel, queue, history on disk, local editing and result card");
    }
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
            "-af","volume=0:enable='between(t,.90,2.49)'","-c:v","libx264","-preset","ultrafast","-c:a","aac",media);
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
        var details=AgentJson.Data((await Call("audio_analyze_edits",new{analysisId,includeWaveform=true,includeWords=true})).Value);
        Check(details.Flag("reused")&&details.Field("waveform").List("dbFS",1000).Length==800&&
            details.List("pauseGroups").Length>=2&&details.List("joins").Length==1&&details.List("takeAnchors").Length>0,
            "speech windows, levels, joins and repeats");
        var take=AgentJson.Data((await Call("audio_analyze_edits",new{analysisId,speechReview=true,includeWords=true})).Value);
        Check(take.List("wordRows").Length==4&&take.List("edgeRows").Length>=3&&
            take.List("screenReview").Length==2&&take.List("screenReview").All(v=>v.List("changedPercent").Length==3),
            "retake review and four source frames per long pause");
        await Rejected(()=>Call("audio_analyze_edits",new{analysisId,refresh=true}),"pinned refresh");
        await Rejected(()=>Call("audio_preview_cuts",new{analysisId,wordRanges=new[]{new{from=.1,to=2}}}),"fractional id");
        await Rejected(()=>Call("audio_preview_cuts",new{analysisId,pauses=new[]{new{id=0},new{id=0}}}),"duplicate pause");
        await Rejected(()=>Call("subtitles_set_from_words",new{analysisId,cues=new[]{new{from=0,to=1,secondary="wrong span"}}}),
            "translated line across measured break");
        var pace=AgentJson.Data((await Call("audio_preview_cuts",new{analysisId,tightenPausesIn=new[]{new{start=0,end=4}}})).Value);
        Check(pace.List("pacing").Length>0&&pace.List("ranges").All(r=>r.Number("end")<=4)&&pace.List("cutReview").Length>0,
            "tighten in approved scope only");
        var group=AgentJson.Data((await Call("audio_preview_cuts",new{analysisId,pauseGroups=new[]{new{id=0,keep=.4}},
            tightenPausesIn=new[]{new{start=0,end=4}}})).Value);
        Check(group.List("ranges").Length==1&&group.List("remainingPauses").Any(r=>Math.Abs(r.Number("end")-r.Number("start")-.4)<.001),
            "manual keep honored after tightening");
        var cuts=new{analysisId,pauses=new[]{new{id=0,keep=.35}}};
        var review=AgentJson.Data((await Call("audio_preview_cuts",cuts)).Value);
        Check(review.Number("duration")<8&&editor.Document.Length==8,"read-only preview");
        var applied=AgentJson.Data((await Call("timeline_cut",cuts)).Value);
        Check(Math.Abs(editor.Document.Length-review.Number("duration"))<.0001,"applied range");
        Check(applied.List("appliedRanges").Length==1&&applied.List("cutReview").Length==1,"cut evidence returned");
        await Rejected(()=>Call("audio_preview_cuts",cuts),"stale token IDs after ripple");
        Check(editor.AssistantUndoDepth==1&&session.CanUndo&&session.Undo(),"one undo for turn");
        Check(editor.Document.Items.Length==0&&editor.Document.Length==8&&editor.Document.Subtitles()[0].Text=="你好","undo restores media");
        await SoundTools(editor,root);
        await RemoteTests.Run(editor,root,art);
        await OverlayTests.Run(editor,root,preview,media,art);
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
        var privateReview=AgentJson.Data((await locked.Call("audio_analyze_edits",AgentJson.Data(new{speechReview=true}),default)).Value);
        Check(!privateReview.Has("screenReview")&&privateReview.Has("screenReviewUnavailable"),"no frame permission");
        Check(editor.Document==manual,"no change on blocked operation");
        Console.WriteLine($"PASS {available.Length} tool schemas, scoped media, frames, voice, markers, graphics, transactional edits, one undo, stale data and locks");
        await Pipe(editor,root);
        await Cli(locked);
        await ChatUi(editor,project,preview);
        editor.Close();Sky.Reduce=prior;
    }

    private static async Task SoundTools(MainWindow editor,string root)
    {
        var voices=new HashSet<string>();
        foreach(var gesture in MotionFoley.Gestures)
        foreach(var finish in MotionFoley.Finishes)
        {
            var take=MotionFoley.Get(gesture+"."+finish);
            Check(take.Lead>0&&take.Lead<take.Samples.Length/2&&take.Samples.Max()>1000&&take.Samples[^1]==0,
                "gesture peak, accent and tail");
            voices.Add(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Runtime.InteropServices.MemoryMarshal.AsBytes(take.Samples.AsSpan()))));
        }
        Check(voices.Count==24,"distinct palette voices");
        foreach(var type in SoundSynth.Duration.Keys)
        {
            var fx=SoundSynth.Effect.Parse(AgentJson.Data(new{type,pan=-1}));
            var sound=SoundSynth.Mix([fx],default);
            Check(sound.All(x=>float.IsFinite(x)&&Math.Abs(x)<=1)&&sound.Max()>.001&&
                sound.Where((_,i)=>i%2!=0).All(x=>x==0)&&sound[^2]==0,"effect balance "+type);
        }
        var session=new AssistantSession(editor,Path.Combine(root,"声音工作区"),false);
        async Task<JsonElement> Call(string name,object args)=>AgentJson.Data((await session.Call(name,AgentJson.Data(args),default)).Value);
        await Call("timeline_get",new{});
        var before=editor.Document!;
        await Rejected(()=>Call("sound_create",new{name="bad",events=new[]{new{type="dock.soft",pitch=880}}}),"invalid palette pitch");
        await Rejected(()=>Call("sound_create",new{name="bad",events=new[]{new{type="click",rate=1}}}),"invalid synth rate");
        await Rejected(()=>Call("sound_create",new{name="bad",events=new[]{new{type="tick",at=60}}}),"limit length");
        var asset=await Call("sound_create",new{name="划入",start=1.2,volume=.42,events=new object[]{
            new{type="slide.clear",at=0,rate=1.2},new{type="click",at=.3,pan=-.7},new{type="dock.deep",at=.36}}});
        string file=editor.Document!.Items[^1].File!;
        Check(asset.Text("clipId")=="e1"&&File.Exists(file)&&editor.Document.Items[^1].Audio.Gain==.42&&
            Math.Abs(await MediaTools.Find().AudioDurationAsync(file,default)-asset.Number("duration"))<.04,"sound placement");
        var first=await Call("audio_export",new{});
        var second=await Call("audio_export",new{});
        Check(!first.Flag("reused")&&second.Flag("reused")&&second.Text("path")==first.Text("path"),"mix reuse");
        await Call("timeline_add_audio",new{path=asset.Text("path"),start=3});
        var third=await Call("audio_export",new{});
        Check(!third.Flag("reused")&&third.Text("path")!=second.Text("path"),"remix after changes");
        const string html="<meta name='dogsc-duration' content='1.2'><div>测试</div>";
        var added=await Call("html_create",new{html,start=.3,soundPath=asset.Text("path"),soundVolume=.36});
        var attached=editor.Document.Items[^1];
        Check(attached.AttachedSound==file&&attached.MotionGain==.36&&added.Text("clipId")=="e3","HTML attached sound");
        var probe=await Call("timeline_inspect",new{ids=new[]{added.Text("clipId")}});
        Check(probe.List("items").Single().Field("clip").Text("attachedSound")==asset.Text("path"),"opaque attachment handle");
        var main=await Call("html_create",new{html,start=0,placement="main",sound=new[]{new{type="glyph.soft"}}});
        Check(main.Text("segmentId")=="s1"&&editor.Document.PrimaryMotion(0)?.AttachedSound!=null,"main title SFX");
        Check(session.Undo()&&editor.Document!.Items.Length==before.Items.Length,"undo sound placement");
        Console.WriteLine("PASS 24 gesture samples, 13 synthesized effects, stereo layers, placement, re-export and undo");
    }
}
