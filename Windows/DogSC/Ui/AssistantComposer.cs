using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using static DogSC.Windows.StudioKit;

namespace DogSC.Windows;

public partial class MainWindow
{
    private Button? stopAlongside;
    private void UpdateSend()
    {
        if(send==null)return;
        bool stop=assistantRunning&&composeText.Trim().Length==0;
        if(stopAlongside!=null)stopAlongside.Visibility=Visible(!stop&&assistantRunning);
        var symbol=new Symbol(stop?"stop":"arrowRight",16,"Inverse");
        if(!stop)symbol.LayoutTransform=new RotateTransform(-90);
        send.Content=symbol;
        send.ToolTip=stop?"停止当前任务":assistantRunning?"排队发送（当前任务结束后发出）":"发送";
        send.IsEnabled=stop||composeText.Trim().Length>0;
    }
    private void UpdateComposer()
    {
        if(drawer!=DrawerPage.Assistant)return;
        bool focused=ask?.IsKeyboardFocusWithin==true;
        ShelfBar.Child=Composer();
        if(focused&&ask!=null){ask.Focus();ask.CaretIndex=ask.Text.Length;}
    }
    private FrameworkElement Composer()
    {
        var box=Sky.Column();
        readLatest=Sky.Button("有新进展",FollowConversation,"Tool","arrowDown",14);
        readLatest.HorizontalAlignment=HorizontalAlignment.Center;readLatest.Height=26;
        readLatest.Visibility=Visible(!followReply&&assistantRunning);
        box.Children.Add(readLatest);
        foreach(var item in queued)
        {
            var title=Sky.Label(item.Text,12,"Body");title.MaxWidth=176;
            var remove=Sky.Icon("close","取消这条",()=>{queued.Remove(item);UpdateComposer();},13,22);
            var interrupt=Sky.Button("立即打断并发送",()=>{queued.Remove(item);queued.Insert(0,item);agentRequest?.Cancel();},"Tool");
            interrupt.FontSize=11;interrupt.Height=23;interrupt.Padding=new(4,0,4,0);
            box.Children.Add(Sky.Pair(title,Sky.Row(interrupt,remove),26));
        }
        if(queued.Count>0)box.Children.Add(Sky.Hint("当前任务结束后自动发送").Space(3,0,0,5));
        var body=Sky.Column();
        foreach(var f in attached)
        {
            var file=AssistantLink(f);
            file.MaxWidth=225;
            body.Children.Add(Sky.Pair(file,Sky.Icon("close","移除附件",()=>{attached.Remove(f);UpdateComposer();},14,23),23));
        }
        var field=ask=new TextBox{Style=(Style)FindResource("EditorPrompt"),Text=composeText,TextWrapping=TextWrapping.Wrap,AcceptsReturn=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            MaxLength=16000,MaxLines=6,MinLines=2,MinHeight=50,VerticalContentAlignment=VerticalAlignment.Top,
            ToolTip="Enter 发送，Shift + Enter 换行",Background=Brushes.Transparent,BorderThickness=new(0),Padding=new(5,5,4,3),FontSize=13};
        var hint=Sky.Hint("让 AI 修改这个视频…",13).Space(6,5);hint.VerticalAlignment=VerticalAlignment.Top;
        hint.IsHitTestVisible=false;hint.Visibility=Visible(field.Text.Length==0);
        field.TextChanged+=(_,_)=>{composeText=field.Text;hint.Visibility=Visible(field.Text.Length==0);UpdateSend();};
        field.PreviewKeyDown+=(_,e)=>
        {
            if(e.Key==Key.Enter&&Keyboard.Modifiers==ModifierKeys.None){e.Handled=true;SendRequest();}
            if(e.Key==Key.Escape&&assistantRunning){e.Handled=true;StopAssistant();}
            if(e.Key==Key.V&&Keyboard.Modifiers==ModifierKeys.Control&&Clipboard.ContainsImage())
            {
                e.Handled=true;
                try
                {
                    Directory.CreateDirectory(Book.Workspace);
                    var path=Path.Combine(Book.Workspace,$"截图-{Guid.NewGuid():N}.png");
                    var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(Clipboard.GetImage()));
                    using(var stream=new FileStream(path,FileMode.CreateNew))encoder.Save(stream);
                    AttachReferences([path]);
                }
                catch(Exception ex){Notify(ex.Message);}
            }
        };
        var area=new Grid();area.Children.Add(field);area.Children.Add(hint);body.Children.Add(area);
        var plus=Sky.Icon("plus","添加图片或文件",PickReferences,16,28);
        var model=Sky.Button("",()=>{},"Tool");model.Click+=(_,_)=>ModelList(model);
        model.Height=27;model.Padding=new(6,0,6,0);
        string display=Prefs.CliModels.GetValueOrDefault(Prefs.Assistant)??"";
        if(display.Length==0)display=AssistantCli.Name(Prefs.Assistant);
        var tag=Sky.Label(display,12,"Muted",true);tag.MaxWidth=130;
        model.Content=Sky.Row(tag,new Symbol("chevronDown",11,"Muted").Space(6));
        var actions=Sky.Row();
        if(assistantRunning)
        {
            var stop=stopAlongside=Sky.Icon("stop","停止",StopAssistant,15,26).Tone("Accent");
            actions.Children.Add(stop.Space(0,0,5));
        }
        send=Sky.Icon("arrowRight","发送",SendRequest,16,28);send.Style=(Style)FindResource("Primary");
        send.Padding=new(0);send.Height=send.Width=28;send.MinWidth=send.MinHeight=0;
        actions.Children.Add(send);UpdateSend();
        body.Children.Add(Sky.Pair(Sky.Row(plus,model),actions,31));
        var card=new Border{CornerRadius=new(13),Child=body,Padding=new(6,4,7,6),BorderThickness=new(1),AllowDrop=true}.Paint("Raised");
        card.SetResourceReference(Border.BorderBrushProperty,"Rule");
        card.PreviewDragOver+=(_,e)=>
        {
            if(!e.Data.GetDataPresent(DataFormats.FileDrop))return;
            e.Effects=DragDropEffects.Copy;e.Handled=true;
        };
        card.PreviewDrop+=(_,e)=>
        {
            if(e.Data.GetData(DataFormats.FileDrop) is string[] paths){e.Handled=true;AttachReferences(paths);}
        };
        box.Children.Add(card);return box;
    }
    private void ModelList(FrameworkElement anchor)
    {
        var kind=Prefs.Assistant;
        if(kind==AssistantKind.Local){Settings(this,5);return;}
        floating?.Close();
        var sheet=floating=new FlyCard(anchor,276,true);
        sheet.Page(AssistantCli.Name(kind),s=>
        {
            s.Children.Add(Sky.Hint("模型名称留空时使用命令行默认值。").Space(0,0,0,6));
            var model=Input(Prefs.CliModels.GetValueOrDefault(kind)??"",v=>{Prefs.CliModels[kind]=v.Trim();Prefs.Save();},false,120);
            s.Children.Add(model);
            if(kind==AssistantKind.Claude)
            {
                var options=Sky.Row();
                foreach(var name in new[]{"sonnet","opus","haiku"})
                    options.Children.Add(Sky.Button(name,()=>{model.Text=Prefs.CliModels[kind]=name;Prefs.Save();}).Space(0,5,3));
                s.Children.Add(options);
            }
            s.Children.Add(Sky.Label("思考强度",12,"Muted").Space(0,12,0,5));
            string[] values=["","low","medium","high"];
            s.Children.Add(CaptureChoices.Choice("",["默认","低","中","高"],
                Math.Max(0,Array.IndexOf(values,Prefs.CliEfforts.GetValueOrDefault(kind))),i=>{Prefs.CliEfforts[kind]=values[i];Prefs.Save();},235));
            s.Children.Add(Sky.Button("完成",()=>{Prefs.CliModels[kind]=model.Text.Trim();Prefs.Save();sheet.Close();},"Primary").Space(0,11));
        });
        sheet.Closed+=(_,_)=>UpdateComposer();sheet.Present();
    }
    private void PickReferences()
    {
        var picker=new OpenFileDialog{Title="选择参考图片或文本文件",Multiselect=true,
            Filter="图片、字幕和文本|*.jpg;*.jpeg;*.png;*.webp;*.gif;*.txt;*.md;*.srt;*.json;*.html;*.htm;*.dmhtml"};
        if(picker.ShowDialog(this)==true)AttachReferences(picker.FileNames);
    }
    internal void AttachReferences(IEnumerable<string> paths)
    {
        foreach(var name in paths)
        {
            if(attached.Count>=12){Notify("一次最多添加 12 个附件。");break;}
            try
            {
                var file=new FileInfo(name);
                if(!file.Exists||file.Length>16*1024*1024||file.FullName.StartsWith('\\')||
                    Path.GetExtension(name).ToLowerInvariant() is not (".jpg" or ".jpeg" or ".png" or ".webp" or ".gif" or
                    ".txt" or ".md" or ".srt" or ".json" or ".html" or ".htm" or ".dmhtml"))
                {Notify("请选择不超过 16 MB 的本地图片或文本文件。");continue;}
                if(!attached.Any(f=>f.Path.Equals(file.FullName,StringComparison.OrdinalIgnoreCase)))attached.Add(new(file.FullName));
            }
            catch(Exception e){Notify(e.Message);}
        }
        UpdateComposer();
    }
    private void OpenAssistantFile(string name,bool select=false)
    {
        try
        {
            if(!Path.IsPathFullyQualified(name)||name.StartsWith('\\')||!Directory.Exists(name)&&!File.Exists(name))
                throw new IOException("找不到这个本地文件。");
            if(!Directory.Exists(name)&&Path.GetExtension(name).ToLowerInvariant() is not (".jpg" or ".jpeg" or ".png" or ".webp" or ".gif" or
                ".txt" or ".md" or ".srt" or ".json" or ".html" or ".htm" or ".dmhtml" or ".m4a" or ".mp4" or ".wav"))
                throw new IOException("不支持打开此文件类型。");
            if(select)
            {
                var start=new ProcessStartInfo("explorer.exe"){UseShellExecute=false};
                start.ArgumentList.Add("/select,");start.ArgumentList.Add(name);Process.Start(start)?.Dispose();
            }
            else Process.Start(new ProcessStartInfo(name){UseShellExecute=true})?.Dispose();
        }
        catch(Exception ex){Notify(ex.Message);}
    }
    private Button AssistantLink(AgentFile file)
    {
        var link=Sky.Button(file.Name,()=>OpenAssistantFile(file.Path),"Bare");
        link.Content=Sky.Label(file.Name,12,"Accent");link.HorizontalAlignment=HorizontalAlignment.Left;
        link.ToolTip=file.Path;link.Padding=new(2,0,2,0);link.Height=23;
        var menu=link.ContextMenu=new ContextMenu{FontFamily=Sky.Family};
        void Entry(string name,Action action)
        {
            var item=new MenuItem{Header=name};item.Click+=(_,_)=>action();menu.Items.Add(item);
        }
        Entry("打开文件",()=>OpenAssistantFile(file.Path));
        Entry("在文件资源管理器中显示",()=>OpenAssistantFile(file.Path,true));
        Entry("复制文件路径",()=>{try{Clipboard.SetText(file.Path);}catch(Exception ex){Notify(ex.Message);}});
        return link;
    }
}
