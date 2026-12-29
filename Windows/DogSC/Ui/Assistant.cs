using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using static DogSC.Windows.StudioKit;

namespace DogSC.Windows;

public partial class MainWindow
{
    private string composeText="";
    private TextBox? ask;
    private string assistantMessage="";
    private void AssistantShelf()
    {
        ShelfTools.Children.Add(Sky.Icon("sliders","助手设置",()=>Settings(this,5),16,28));
        Shelf.Children.Add(Sky.Row(new Symbol("sparkle",19,"Accent"),Sky.Label("AI 剪辑",15,"Ink",true).Space(8)).Space(0,3,0,11));
        if(assistantMessage.Length>0)Shelf.Children.Add(Sky.Hint(assistantMessage,13).Space(2,4,2,9));
        ask=new TextBox{Text=composeText,TextWrapping=TextWrapping.Wrap,AcceptsReturn=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            Height=85,MaxLength=6000,VerticalContentAlignment=VerticalAlignment.Top,ToolTip="输入剪辑要求，Enter 发送，Shift + Enter 换行"};
        ask.TextChanged+=(_,_)=>composeText=ask.Text;
        ask.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Enter&&Keyboard.Modifiers==ModifierKeys.None){e.Handled=true;SendRequest();}};
        Shelf.Children.Add(ask);
        var send=Sky.Button("发送",SendRequest,"Primary");send.Height=29;
        Shelf.Children.Add(Sky.Pair(Sky.Label("本机剪辑工具",12,"Muted"),send).Space(0,5));
        Shelf.Children.Add(Sky.Hint("可以输入「查找停顿」「找出重复句」「生成字幕」或「添加标题 作品展示」。").Space(0,6,0,9));
        Shelf.Children.Add(Sky.Rule());
    }
    private void QuickAsk()
    {
        ShowPage(DrawerPage.Assistant);
        Dispatcher.InvokeAsync(()=>{ask?.Focus();ask?.SelectAll();});
    }
    private void SendRequest()
    {
        if(movie==null||!Idle)return;
        string q=composeText.Trim();
        if(q.Length==0){ask?.Focus();return;}
        composeText="";assistantMessage="";
        if(q.Contains("停顿")||q.Contains("静音段")){FindSilence(this,new());}
        else if(q.Contains("重复")||q.Contains("重说")){FindRetakes(this,new());}
        else if(q.Contains("字幕")){ShowPage(DrawerPage.Subtitles);SpeechOptions.Visibility=Visibility.Visible;return;}
        else if(q.StartsWith("添加标题")&&q.Length>4)
        {
            var item=TitleItem(0);
            AddItem(item with {Title=item.Title with{Text=q[4..].Trim(' ','：',':','「','」'),Family="Microsoft YaHei UI"}});
            return;
        }
        else if(q.StartsWith("查找")&&q.Length>2){Phrase.Text=q[2..].Trim();FindPhrase(this,new());}
        else
        {
            composeText=q;
            assistantMessage="本机工具可以按静音和字幕查找剪辑位置。查找整句时，请输入「查找」加上口误的原文。";
        }
        RebuildShelf();
    }
}
