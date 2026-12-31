using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static DogSC.Windows.StudioKit;

namespace DogSC.Windows;

internal sealed class ActivityBars:FrameworkElement
{
    public ActivityBars(){Width=18;Height=18;IsHitTestVisible=false;}
    protected override void OnRender(DrawingContext g)
    {
        var time=Sky.Reduce?1:Environment.TickCount64/158d;
        for(int i=0;i<5;i++)
        {
            double h=4+Math.Abs(Math.Sin(time+i*1.45))*(i==2?12:i is 1 or 3?9:5);
            g.DrawRoundedRectangle(Sky.Ink("Accent"),null,new(i*3.5+1,(18-h)/2,2,h),1,1);
        }
    }
}

public partial class MainWindow
{
    private ActivityBars? waveHeader,waveTool;
    private StackPanel? workRecord;
    private void ChatTranscript()
    {
        if(drawer!=DrawerPage.Assistant||movie==null)return;
        double top=ShelfScroll.VerticalOffset;
        var chat=Chat;
        ShelfTitle.Text=chat.Title;
        if(ShelfTools.Children.Count>1)ShelfTools.Children[1].IsEnabled=!assistantRunning;
        Shelf.Children.Clear();workRecord=null;
        if(Prefs.Assistant==AssistantKind.Local&&ShelfTools.Children.Count==3)
            ShelfTools.Children.Insert(2,Sky.Icon("waveform","口播剪辑工具",()=>
            {
                offlinePanel=!offlinePanel;AssistPanel.Visibility=Visible(offlinePanel);
                if(offlinePanel)ShelfScroll.ScrollToEnd();
            },16,27));
        if(chat.Messages.Count==0)StartingPoints();
        for(int i=0;i<chat.Messages.Count;i++)
        {
            var line=chat.Messages[i];
            if(line.User)
            {
                var group=Sky.Column();
                foreach(var file in line.Files)group.Children.Add(AssistantLink(file));
                group.Children.Add(Sky.Hint(line.Text,13).Tone("Ink"));
                var bubble=new Border{CornerRadius=new(13),Child=group,HorizontalAlignment=HorizontalAlignment.Right,
                    Padding=new(12,9,12,9),MaxWidth=268}.Paint("InsetFill");
                Shelf.Children.Add(bubble.Space(18,3,0,14));
            }
            else
            {
                if(line==pendingReply)Working();
                var steps=Sky.Column();Shelf.Children.Add(steps);
                if(line==pendingReply)workRecord=steps;
                BuildRecord(line,steps);
                if(line.Text.Length!=0)
                {
                    var response=Sky.Hint(line.Text,13).Tone("Ink");
                    response.LineHeight=21;
                    Shelf.Children.Add(response.Space(2,4,0,4));
                }
                foreach(var file in line.Files)Shelf.Children.Add(AssistantLink(file));
                if(line.Count>0)
                {
                    var result=Sky.Column(Sky.Label(line.Reverted?"已撤销这些修改":$"已完成 {line.Count} 项修改",13,"Ink",true));
                    var buttons=Sky.Row();
                    if(!line.Reverted&&line.Preview is {} range)
                        buttons.Children.Add(IconText("play","预览",()=>PreviewResult(range)));
                    if(line.Session is {CanUndo:true} session&&!assistantRunning&&!line.Reverted)
                        buttons.Children.Add(IconText("undo","撤销本轮",()=>{
                            if(session.Undo()){line.Reverted=true;Book.Save();ChatTranscript();}
                            else Notify("时间线已变化，可使用 Ctrl + Z 依次撤销。");
                        }));
                    if(buttons.Children.Count!=0)result.Children.Add(buttons.Space(-4,6));
                    Shelf.Children.Add(new Border{Child=result,Padding=new(11,9,11,7),CornerRadius=new(11)}.Paint("Wash").Space(0,6,0,7));
                }
                if(line!=pendingReply)
                {
                    int index=i;
                    var copy=Sky.Icon("paste","复制",()=>{try{Clipboard.SetText(line.Text);}catch(Exception ex){Notify(ex.Message);}},14,25);
                    var retry=Sky.Icon("refresh","重新回答",()=>
                    {
                        if(index<=0||assistantRunning)return;
                        var previous=chat.Messages[index-1];
                        _=SubmitQuestion(new(previous.Text,previous.Files));
                    },14,25);
                    retry.IsEnabled=!assistantRunning;
                    Shelf.Children.Add(Sky.Row(copy,retry,Sky.Label($"用时 {line.Elapsed:0.#} 秒",11,"Mark").Space(6)).Space(-2,2,0,13));
                }
            }
        }
        Dispatcher.InvokeAsync(()=>
        {
            if(drawer!=DrawerPage.Assistant||movie==null||chat!=Chat)return;
            if(followReply&&chat.Messages.Count!=0)ShelfScroll.ScrollToEnd();
            else ShelfScroll.ScrollToVerticalOffset(top);
        },DispatcherPriority.Loaded);
    }
    private void StartingPoints()
    {
        var head=Sky.Column(new Symbol("dog",43){HorizontalAlignment=HorizontalAlignment.Center},
            Sky.Label("想怎么改这段视频？",16,"Ink",true).Space(0,12,0,6));
        head.HorizontalAlignment=HorizontalAlignment.Center;
        Shelf.Children.Add(head.Space(0,14));
        var hint=Sky.Hint(Prefs.Assistant==AssistantKind.Local?"本机工具支持口播检查、字幕、标题和配乐。":
            "助手会直接编辑当前项目。你可以预览结果，再决定是否撤销。",12);
        hint.TextAlignment=TextAlignment.Center;
        Shelf.Children.Add(hint.Space(23,3,23,16));
        foreach(var (icon,label) in new[]{("scissors","智能剪辑"),("subtitle","生成中英双语字幕"),
            ("sparkle","在开头做一个标题动画"),("waveform","加一段轻柔的背景音乐")})
        {
            var button=Wide(icon,label,()=>AskAssistant(label=="智能剪辑"?"帮我智能剪辑这个项目。":label));
            button.Height=36;
            Shelf.Children.Add(button.Space(3,2,3,4));
        }
        if(Prefs.Assistant==AssistantKind.Local)Shelf.Children.Add(Sky.Rule(14));
    }
    private void Working()
    {
        waveHeader=new();workLabel=Sky.Label(assistantStatus,12,"Ink",true);workLabel.MaxWidth=154;
        elapsedLabel=Sky.Label("",11,"Muted");
        Shelf.Children.Add(Sky.Pair(Sky.Row(waveHeader,workLabel.Space(6)),Sky.Row(elapsedLabel,Sky.Icon("stop","停止",StopAssistant,14,24).Space(5)),27));
        toolProgress=new ProgressBar{Height=3,Visibility=Visibility.Collapsed,Minimum=0,Maximum=1,Margin=new(2,2,2,6)};
        Shelf.Children.Add(toolProgress);
        PulseAssistant(null,EventArgs.Empty);
    }
    private void BuildRecord(ChatMessage message,StackPanel group)
    {
        group.Children.Clear();
        var lines=message.Steps;
        if(lines.Count==0)return;
        string title=message==pendingReply?"工作过程":"操作记录";
        var expand=IconText(message.Expanded?"chevronDown":"chevron",$"{title}   {lines.Count} 次",()=>
        {
            message.Expanded=!message.Expanded;BuildRecord(message,group);
        });
        expand.Height=26;
        group.Children.Add(expand.Space(-5,0,0,2));
        foreach(var operation in lines.TakeLast(message.Expanded?lines.Count:1))
        {
            var line=Sky.Hint(operation.Error??operation.Title,12).Tone(operation.Error==null?"Body":"Signal");
            var range=operation.Times.FirstOrDefault();
            var row=Sky.Pair(line,operation.Times.Length==0?Sky.Label(""):IconText("play",Stamp(range.Start),()=>PreviewResult(range)),25);
            group.Children.Add(row.Space(10));
            if(message.Expanded&&operation.Thumbnail is {} path&&File.Exists(path))
            {
                try
                {
                    var source=new BitmapImage();
                    source.BeginInit();source.CacheOption=BitmapCacheOption.OnLoad;source.UriSource=new Uri(path);source.DecodePixelWidth=336;source.EndInit();
                    var file=AssistantLink(new(path));
                    file.Content=new Image{Source=source,Height=92,MaxWidth=223,Stretch=Stretch.Uniform};
                    file.Height=96;group.Children.Add(file.Space(10,2,0,6));
                }
                catch(Exception e){System.Diagnostics.Debug.WriteLine(e);}
            }
        }
    }
    private void PreviewResult(SpanTime range)
    {
        if(movie==null||!Idle)return;
        Pause();Seek(Math.Min(movie.Length,range.Start));
        if(range.Length>.03){auditionEnd=Math.Min(movie.Length,range.End);StartPlayback();}
    }
    private void PresentActivity(AssistantEvent e)
    {
        activityAt=Environment.TickCount64;
        latestEvent=e;assistantStatus=e.Title;
        Rail.AssistantActivity(e);
        if(pendingReply is not {} answer)return;
        if(e.Finished||e.Image!=null||e.Title.StartsWith("复用"))
        {
            string? photo=null;
            if(e.Image!=null)
            {
                try
                {
                    Directory.CreateDirectory(Book.Workspace);
                    photo=Path.Combine(Book.Workspace,"画面-"+Guid.NewGuid().ToString("N")+(e.Image[0]==0x89?".png":".jpg"));
                    File.WriteAllBytes(photo,e.Image);
                }
                catch(Exception){photo=null;}
            }
            answer.Steps.Add(new(e.Title,e.Times,e.Lane,e.Error,photo));
            if(drawer==DrawerPage.Assistant&&workRecord!=null)
            {
                BuildRecord(answer,workRecord);
                if(followReply)ShelfScroll.ScrollToBottom();
            }
        }
    }
    private void ShowAssistantControl(bool working)
    {
        if(aiTool==null)return;
        if(working)
        {
            waveTool=new();
            aiTool.Content=aiTool.Width<50?waveTool:Sky.Row(waveTool,Sky.Label("AI 剪辑",13,"Ink",true).Space(6));
            aiTool.ToolTip="查看当前操作 · 右键停止";
            var menu=aiTool.ContextMenu=new ContextMenu{FontFamily=Sky.Family};
            var stop=new MenuItem{Header="停止当前任务"};stop.Click+=(_,_)=>StopAssistant();menu.Items.Add(stop);
        }
        else
        {
            aiTool.ContextMenu=null;aiTool.ToolTip="AI 剪辑   Ctrl + K";
            aiTool.Content=new Symbol("sparkle",18,"Accent");UpdateToolSpacing();
        }
    }
    private void PulseAssistant(object? sender,EventArgs e)
    {
        if(!assistantRunning||!IsVisible)return;
        if(!Sky.Reduce)
        {
            if(waveTool?.IsVisible==true)waveTool.InvalidateVisual();
            if(waveHeader?.IsVisible==true)waveHeader.InvalidateVisual();
        }
        if(drawer!=DrawerPage.Assistant||elapsedLabel==null||workLabel==null||toolProgress==null)return;
        long now=Environment.TickCount64;
        long elapsed=(now-questionAt)/1000,wait=(now-activityAt)/1000;
        elapsedLabel.Text=$"{elapsed}s"+(wait>=15?$" · 等待 {wait}s":"");
        workLabel.Text=assistantStatus;
        if(latestEvent is {Total:>0} report)
        {
            toolProgress.Value=Math.Clamp(report.Done/(double)report.Total,0,1);toolProgress.Visibility=Visibility.Visible;
            workLabel.Text+=$"   {report.Done}/{report.Total}";
        }
        else toolProgress.Visibility=Visibility.Collapsed;
    }
}
