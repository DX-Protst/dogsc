using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using static DogSC.Windows.StudioKit;

namespace DogSC.Windows;

public partial class MainWindow
{
    private string composeText="";
    private TextBox? ask;
    private Conversations? conversations;
    private Conversations Book=>conversations??=Conversations.Open(projectPath??movie!.Scenes[0].Source.Video.Path);
    private readonly List<AgentFile> attached=[];
    private readonly List<UserQuestion> queued=[];
    private CancellationTokenSource? agentRequest;
    private ChatMessage? pendingReply;
    private bool assistantRunning=>agentRequest!=null;
    private bool followReply=true;
    private bool offlinePanel;
    private string assistantStatus="";
    private long questionAt,activityAt;
    private Button? send,readLatest;
    private TextBlock? workLabel,elapsedLabel;
    private ProgressBar? toolProgress;
    private AssistantEvent? latestEvent;
    private readonly DispatcherTimer activityTimer=new(){Interval=TimeSpan.FromMilliseconds(1000d/30)};
    private int chatGeneration;
    internal bool AssistantWorking=>assistantRunning;
    internal int QueueLength=>queued.Count;
    internal Conversation Chat=>Book.Current;

    private void ResetAssistant()
    {
        chatGeneration++;agentRequest?.Cancel();agentRequest=null;DisableBridge();
        conversations?.Save();conversations=null;
        attached.Clear();queued.Clear();composeText="";ask=null;pendingReply=null;
        latestEvent=null;activityTimer.Stop();activityTimer.Tick-=PulseAssistant;
        ShowAssistantControl(false);
        Rail.FinishAssistant();followReply=true;offlinePanel=false;
    }
    private void AssistantShelf()
    {
        ShelfTitle.Text=Prefs.Assistant==AssistantKind.None?"助手":Chat.Title;
        ShelfScroll.ScrollChanged-=ReadingChat;
        ask=null;workLabel=elapsedLabel=null;send=readLatest=null;toolProgress=null;
        var tools=ShelfTools.Children;
        if(Prefs.Assistant==AssistantKind.None)
        {
            tools.Add(Sky.Icon("sliders","助手设置",()=>Settings(this,5),16,28));
            Shelf.Children.Add(ConnectionPanel(this,false));
            return;
        }
        tools.Add(Sky.Icon("clock","对话记录",HistoryMenu,16,27));
        var add=Sky.Icon("plus","新对话",()=>{Book.New();followReply=true;ChatTranscript();},16,27);
        add.IsEnabled=!assistantRunning;tools.Add(add);
        tools.Add(Sky.Icon("ellipsis","更多",ConversationMenu,17,27));
        ShelfBar.Visibility=Visibility.Visible;ShelfBar.Padding=new(10,7,10,10);
        ShelfBar.Child=Composer();
        ShelfScroll.ScrollChanged+=ReadingChat;
        ChatTranscript();
    }
    private void ReadingChat(object sender,ScrollChangedEventArgs e)
    {
        if(drawer!=DrawerPage.Assistant)return;
        if(Math.Abs(e.VerticalChange)>.5&&Math.Abs(e.ExtentHeightChange)<.5)
            followReply=ShelfScroll.VerticalOffset+6>=ShelfScroll.ScrollableHeight;
        if(readLatest!=null)readLatest.Visibility=Visible(!followReply&&assistantRunning);
    }
    private void FollowConversation()
    {
        followReply=true;ShelfScroll.ScrollToBottom();
        if(readLatest!=null)readLatest.Visibility=Visibility.Collapsed;
    }
    private void HistoryMenu()
    {
        if(assistantRunning)return;
        var options=Book.Threads.OrderByDescending(c=>c.Updated).Select(c=>
            new OptionRow(c.Title,()=>{Book.Selected=c.Id;Book.Save();followReply=true;ChatTranscript();},
                "clock",c.Updated.ToString("MM-dd HH:mm"),Book.Current.Id==c.Id));
        Options((FrameworkElement)ShelfTools.Children[0],options,300);
    }
    private void ConversationMenu()
    {
        var options=new List<OptionRow>{
            new("打开 AI 工作区",()=>{Directory.CreateDirectory(Book.Workspace);OpenAssistantFile(Book.Workspace);},"folder"),
            new(ExternalConfig==null?"复制接入说明":"断开外部助手",()=>{if(ExternalConfig==null)CopyConnection(this);else DisableBridge();},"duplicate"),
            new("清空当前对话",()=>{Chat.Messages.Clear();Book.Save();ChatTranscript();},"trash",Enabled:!assistantRunning&&Chat.Messages.Count>0),
            new("切换助手",()=>{Prefs.Assistant=AssistantKind.None;Prefs.Save();RebuildShelf();},"refresh",Enabled:!assistantRunning),
            new("AI 助手设置…",()=>Settings(this,5),"sliders")};
        if(Prefs.Assistant==AssistantKind.Local)
            options.Insert(0,new(offlinePanel?"收起口播工具":"展开口播工具",()=>
            {
                offlinePanel=!offlinePanel;
                AssistPanel.Visibility=Visible(offlinePanel);
                if(offlinePanel)ShelfScroll.ScrollToEnd();
            },"waveform"));
        Options((FrameworkElement)ShelfTools.Children[^1],options,232);
    }
    private void QuickAsk()
    {
        if(movie==null||!Idle)return;
        if(assistantRunning||Prefs.Assistant==AssistantKind.None)
        {
            ShowPage(DrawerPage.Assistant);FollowConversation();return;
        }
        ShowQuickPrompt();
    }
    internal FloatingCard ShowQuickPrompt()
    {
        var card=new FloatingCard(520,48){Owner=this,Topmost=false};
        var query=new TextBox{Style=(Style)FindResource("EditorPrompt"),Text=composeText,MaxLength=6000,VerticalContentAlignment=VerticalAlignment.Center,
            Background=Brushes.Transparent,BorderThickness=new(0),Padding=new(3),FontSize=15};
        var hint=Sky.Label("让 AI 修改这个视频…",15,"Muted").Space(6);hint.IsHitTestVisible=false;
        hint.Visibility=Visible(query.Text.Length==0);
        query.TextChanged+=(_,_)=>hint.Visibility=Visible(query.Text.Length==0);
        var area=new Grid();area.Children.Add(query);area.Children.Add(hint);
        var icon=new Symbol("sparkle",15,"Accent").Space(13,0,8);
        DockPanel.SetDock(icon,Dock.Left);
        var row=Sky.Pair(area,Sky.Row(Sky.Label("↵ 发送",12,"Muted"),Sky.Icon("close","关闭",card.Close,15,24).Space(10,0,8)),46);
        row.Children.Insert(0,icon);card.Face.Child=row;
        card.PreviewKeyDown+=(_,e)=>
        {
            if(e.Key==Key.Escape){e.Handled=true;card.Close();}
            if(e.Key==Key.Enter&&!string.IsNullOrWhiteSpace(query.Text))
            {
                e.Handled=true;composeText=query.Text;card.Close();ShowPage(DrawerPage.Assistant);SendRequest();
            }
        };
        card.Deactivated+=(_,_)=>{if(card.IsVisible)card.Close();};
        card.DockTo(aiTool!,true);
        if(Interactive){card.Activate();query.Focus();query.SelectAll();}
        return card;
    }
    private void StopAssistant()
    {
        queued.Clear();agentRequest?.Cancel();UpdateSend();
    }
    internal void CancelAssistant()=>StopAssistant();
    internal void AskAssistant(string text)
    {
        if(movie==null||string.IsNullOrWhiteSpace(text))return;
        if(drawer!=DrawerPage.Assistant)ShowPage(DrawerPage.Assistant);
        composeText=text;SendRequest();
    }
    private void SendRequest()
    {
        if(movie==null||!Idle)return;
        string q=composeText.Trim();
        if(q.Length==0)
        {
            if(assistantRunning)StopAssistant();else ask?.Focus();
            return;
        }
        var request=new UserQuestion(q,attached.ToArray());
        composeText="";attached.Clear();
        if(ask!=null)ask.Clear();
        followReply=true;
        if(assistantRunning){queued.Add(request);UpdateComposer();return;}
        _=SubmitQuestion(request);
    }
    private async Task SubmitQuestion(UserQuestion request)
    {
        if(movie==null||assistantRunning)return;
        var kind=Prefs.Assistant;
        var chat=Chat;
        foreach(var message in chat.Messages)message.Session=null;
        var sent=new ChatMessage{User=true,Text=request.Text,Files=request.Attachments};
        var reply=new ChatMessage();
        pendingReply=reply;chat.Messages.Add(sent);chat.Messages.Add(reply);chat.Updated=DateTime.Now;
        using var control=agentRequest=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var token=control.Token;
        int generation=chatGeneration;
        activityAt=questionAt=Environment.TickCount64;
        assistantStatus=kind==AssistantKind.Local?"正在检查时间线":"正在检查助手连接";
        if(drawer==DrawerPage.Assistant){ChatTranscript();UpdateComposer();}
        activityTimer.Tick-=PulseAssistant;activityTimer.Tick+=PulseAssistant;activityTimer.Start();
        ShowAssistantControl(true);
        var session=new AssistantSession(this,Book.Workspace,Prefs.AssistantFrames,request.Attachments);
        reply.Session=session;
        session.Activity+=PresentActivity;
        try
        {
            if(kind==AssistantKind.Local)
                reply.Text=await LocalQuestion(request.Text,session,token);
            else
            {
                var client=Interactive?await AssistantCli.Check(kind,Prefs.CliPaths.GetValueOrDefault(kind),token):
                    Connections.GetValueOrDefault(kind)??new CliConnection(kind,CliStatus.Missing);
                token.ThrowIfCancellationRequested();
                Connections[kind]=client;
                if(client.Status!=CliStatus.Ready)throw new InvalidOperationException($"{client.Title} {client.Label}，请打开助手设置。");
                assistantStatus="等待助手回复";
                reply.Text=await AssistantCli.Ask(client,session,chat.Prompt(request.Text),request.Attachments,
                    Prefs.CliModels.GetValueOrDefault(kind)??"",Prefs.CliEfforts.GetValueOrDefault(kind)??"",
                    s=>{if(generation==chatGeneration){assistantStatus=s;activityAt=Environment.TickCount64;}},token);
            }
        }
        catch(OperationCanceledException){reply.Text=queued.Count==0?"已停止":"已打断，继续处理你的新消息";}
        catch(Exception ex){reply.Text="未能完成。"+ex.Message;}
        finally
        {
            session.Activity-=PresentActivity;
            if(generation==chatGeneration)
            {
                agentRequest=null;activityTimer.Stop();ShowAssistantControl(false);
                Rail.FinishAssistant();pendingReply=null;latestEvent=null;
                reply.Elapsed=(Environment.TickCount64-questionAt)*.001;
                reply.Count=session.Edits.Count;
                reply.Files=session.CreatedFiles.ToArray();
                var ranges=session.Edits.SelectMany(e=>e.Times).ToArray();
                if(ranges.Length!=0)reply.Preview=new(Math.Max(0,ranges.Min(r=>r.Start)-1),Math.Min(movie!.Length,ranges.Max(r=>r.End)+1));
                Book.Save();
                if(drawer==DrawerPage.Assistant){ChatTranscript();UpdateComposer();}
                else Notify(reply.Count>0?$"AI 剪辑已完成 {reply.Count} 项修改":"助手已回复。");
                if(queued.Count>0)
                {
                    var next=queued[0];queued.RemoveAt(0);
                    await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.Background);
                    if(generation==chatGeneration&&movie!=null)await SubmitQuestion(next);
                }
            }
        }
    }
    private async Task<string> LocalQuestion(string text,AssistantSession session,CancellationToken token)
    {
        Task<AgentReply> Call(string name,object args)=>session.Call(name,AgentJson.Data(args),token);
        await Call("timeline_get",new{});
        if(text.Contains("停顿")||text.Contains("静音段")||text.Contains("智能剪辑"))
        {
            var before=movie!;
            var suggestions=await Tools.FindSilenceAsync(before,Pauses[PauseLength.SelectedIndex],Levels[QuietThreshold.SelectedIndex],
                VoiceSilence.IsChecked==true,null,token);
            token.ThrowIfCancellationRequested();
            if(movie!=before)throw new InvalidOperationException("时间线已更改。");
            offlinePanel=true;AssistPanel.Visibility=Visibility.Visible;ShowSuggestions(suggestions);
            return $"找到 {suggestions.Length} 处停顿。可逐段试听，再选择要删除的部分。";
        }
        if(text.Contains("重复")||text.Contains("重说")){offlinePanel=true;AssistPanel.Visibility=Visibility.Visible;FindRetakes(this,new());return "已按现有字幕检查相邻重复句。";}
        if(text.Contains("字幕"))
        {
            var film=movie!;
            var model=File.Exists(Prefs.SpeechModel)?Prefs.SpeechModel:MediaTools.BundledModel;
            if(!File.Exists(model)){ShowPage(DrawerPage.Subtitles);SpeechOptions.Visibility=Visibility.Visible;return "先选择本地字幕模型。";}
            var words=await Tools.RecognizeAsync(film,model,"auto",text.Contains("双语")||text.Contains("中英"),true,null,token);
            if(words.Length==0)return "没有识别到人声。";
            await Call("subtitles_set",new{cues=words.Select(w=>new{w.Start,w.End,w.Text}).ToArray()});
            return $"已写入 {words.Length} 条字幕。";
        }
        if(text.Contains("标题"))
        {
            var label=text.StartsWith("添加标题")?text[4..].Trim(' ','：',':','「','」'):ProjectName;
            await Call("title_add",new{start=0,end=Math.Min(movie!.Length,2.5),text=label.Length==0?ProjectName:label});
            return "已在开头添加标题动画。";
        }
        if(text.Contains("背景音乐")||text.Contains("配乐"))
        {
            var result=AgentJson.Data((await Call("media_list",new{kind="audio"})).Value);
            var music=result.List("assets").First(m=>m.Text("name")=="wind.m4a");
            await Call("timeline_add_audio",new{path=music.Text("path"),start=0,volume=.25,kind="music",fadeIn=.5,fadeOut=1});
            return "已添加配乐「午后微风」。";
        }
        if(text.StartsWith("查找")&&text.Length>2){offlinePanel=true;AssistPanel.Visibility=Visibility.Visible;Phrase.Text=text[2..].Trim();FindPhrase(this,new());return "已按字幕查找整句。";}
        return "本机工具支持查找停顿、找出重复句、生成字幕、添加标题和配乐。其他要求可以在助手设置中连接 AI 处理。";
    }
}
