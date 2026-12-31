using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace DogSC.Windows;

internal sealed class ProviderLogo:FrameworkElement
{
    private readonly AssistantKind kind;
    internal ProviderLogo(AssistantKind value){kind=value;Width=Height=32;IsHitTestVisible=false;}
    protected override void OnRender(DrawingContext g)
    {
        g.DrawRoundedRectangle(Sky.Ink("InsetFill"),null,new(0,0,32,32),8,8);
        var ink=Sky.Ink("Ink");
        var pen=new Pen(ink,kind==AssistantKind.Codex?1.67:1.98){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round};
        Point At(double a,double r,double along=0)=>new(16+r*Math.Cos(a)-along*Math.Sin(a),16+r*Math.Sin(a)+along*Math.Cos(a));
        var path=new StreamGeometry();
        using(var p=path.Open())
        {
            if(kind==AssistantKind.Codex)
            {
                for(int i=0;i<6;i++)
                {
                    double a=i*Math.PI/3-Math.PI/2,b=a+Math.PI/3;
                    p.BeginFigure(At(a,3.32),false,false);
                    p.BezierTo(At(a,7.9,1.56),At(b,7.9,-1.56),At(b,3.32),true,true);
                }
            }
            else if(kind==AssistantKind.Claude)
            {
                for(int i=0;i<10;i++)
                {
                    double a=i*Math.PI/5-Math.PI/2;
                    var tip=At(a,i%2==0?8.7:7.3);
                    if(i==0)p.BeginFigure(tip,true,true);else p.LineTo(tip,true,true);
                    p.LineTo(At(a+Math.PI/10,3.6),true,true);
                }
            }
            else
            {
                p.BeginFigure(new(9.5,22.5),false,false);p.BezierTo(new(15.5,6),new(16.5,6),new(22.5,22.5),true,true);
                p.BeginFigure(new(8,19),false,false);p.BezierTo(new(13,16),new(19,16),new(24,19),true,true);
            }
        }
        if(kind==AssistantKind.Claude)g.DrawGeometry(ink,null,path);else g.DrawGeometry(null,pen,path);
    }
}

public partial class MainWindow
{
    internal readonly Dictionary<AssistantKind,CliConnection> Connections=[];
    private AssistantBridge? externalAccess;
    internal string? ExternalConfig=>externalAccess?.Config;
    internal void DisableBridge()
    {
        externalAccess?.Dispose();externalAccess=null;
    }
    internal void ConnectBridge()
    {
        if(movie==null||externalAccess!=null)return;
        var control=new AssistantSession(this,Book.Workspace,Prefs.AssistantFrames,external:true);
        control.Activity+=PresentActivity;
        externalAccess=new(control);
    }
    private void CopyConnection(Window owner)
    {
        if(movie==null){Notify("请先打开项目。");return;}
        if(externalAccess==null)
        {
            if(MessageBox.Show(owner,"允许本机外部助手读取并编辑当前项目？连接信息只在本次打开期间有效。请仅提供给你信任的助手。",
                "从其他应用编辑 DogSC",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
            ConnectBridge();
        }
        try
        {
            Clipboard.SetText("将下列设置用于支持标准输入输出的 MCP 客户端，调用 dogsc 的 timeline_get 阅读项目后再编辑。仅限当前 Windows 用户和本次打开的工程。\n"+ExternalConfig);
            Notify("已复制接入说明。");
        }
        catch(Exception ex){Notify(ex.Message);}
    }
    internal StackPanel ConnectionPanel(Window owner,bool settings,Action? refresh=null)
    {
        var result=Sky.Column();
        if(!settings)
        {
            result.Children.Add(Sky.Row(new Symbol("dog",44)).Space(0,8,0,9));
            result.Children.Add(Sky.Label("连接剪辑助手",17,"Ink",true));
            result.Children.Add(Sky.Hint("选择本机助手，剪辑、加字幕或做动效。",12).Space(0,5,0,13));
        }
        var list=Sky.Column();
        result.Children.Add(list);
        var consent=Sky.Hint("使用后，会把请求、对话和所选附件交给助手。助手可读取时间线、字幕和口播，直接修改当前项目。请留意所选服务的数据处理方式。",11);
        result.Children.Add(consent.Space(0,10,0,5));
        result.Children.Add(Sky.Option("允许查看画面",Prefs.AssistantFrames,b=>
        {
            Prefs.AssistantFrames=b;Prefs.Save();DisableBridge();
            if(!b)StopAssistant();
        },"仅在需要时提取项目画面。不会抓取其他窗口。"));
        result.Children.Add(Sky.Rule());
        var tools=Sky.Column();
        result.Children.Add(tools);
        void External()
        {
            tools.Children.Clear();
            var copy=Sky.Button(externalAccess==null?"复制接入说明":"再次复制说明",()=>{CopyConnection(owner);External();},"Tool","duplicate",14);
            copy.IsEnabled=movie!=null;copy.Height=29;
            tools.Children.Add(Sky.Label("从其他应用编辑 DogSC",13,"Ink",true).Space(0,2,0,6));
            tools.Children.Add(Sky.Row(copy,externalAccess==null?Sky.Hint(""):Sky.Button("断开",()=>{DisableBridge();External();}).Space(5)));
            tools.Children.Add(Sky.Hint(movie==null?"打开项目后即可连接。":externalAccess==null?"把说明发给支持 MCP 的助手，连接当前剪辑台。":"连接仅对当前工程有效。").Space(0,5,0,8));
        }
        External();
        void Select(AssistantKind kind)
        {
            if(assistantRunning){Notify("请先停止当前任务。");return;}
            Prefs.Assistant=kind;Prefs.Save();
            if(settings)refresh?.Invoke();else RebuildShelf();
        }
        result.Children.Add(Sky.Rule());
        result.Children.Add(Sky.LinkRow(Prefs.Assistant==AssistantKind.Local?"已使用本机剪辑工具":"使用本机剪辑工具","离线","scissors",()=>Select(AssistantKind.Local)));
        foreach(var provider in AssistantCli.Providers)
        {
            var line=Sky.Column();
            list.Children.Add(line);
            void Display(CliConnection state)
            {
                line.Children.Clear();
                var detail=Sky.Hint("");
                var actions=Sky.Row();
                void Info(string text)=>detail.Text=text;
                var label=Sky.Label(state.Title,13,"Ink",true);
                Info(state.Label+(state.Version.Length!=0?"  ·  v"+state.Version:""));
                detail.MaxWidth=settings?193:160;
                var title=Sky.Row(new ProviderLogo(provider),Sky.Column(label,detail.Space(0,3)).Space(9));
                title.VerticalAlignment=VerticalAlignment.Center;
                void Button(string text,Action click,bool primary=false)
                {
                    var b=Sky.Button(text,click,primary?"Primary":"Tool");
                    b.Height=27;b.Padding=new(8,0,8,0);b.FontSize=12;
                    actions.Children.Add(b.Space(3));
                }
                void Help()
                {
                    try{Process.Start(new ProcessStartInfo(AssistantCli.Guide(provider)){UseShellExecute=true})?.Dispose();}
                    catch(Exception ex){Info(ex.Message);}
                }
                if(state.Status==CliStatus.Ready)
                {
                    if(settings)Button("更新",Help);
                    if(Prefs.Assistant==provider)actions.Children.Add(Sky.Label("使用中",12,"Accent",true).Space(9));
                    else Button("使用",()=>Select(provider),true);
                }
                else if(state.Status==CliStatus.Missing)Button("安装",Help);
                else if(state.Status==CliStatus.SignIn)
                    Button("登录",()=>{
                        try
                        {
                            AssistantCli.Login(state);
                            Info(provider==AssistantKind.Codex?"在浏览器中完成登录":"在终端中完成登录");
                            actions.Children.Clear();Button("检查登录",()=>_=Scan());
                        }
                        catch(Exception e){Info(e.Message);}
                    });
                else if(state.Status==CliStatus.Unknown)Button("检查",()=>_=Scan());
                if(settings)
                {
                    var pick=Sky.Icon("folder","手动选择命令行工具",()=>
                    {
                        var dialog=new OpenFileDialog{Title="选择 "+state.Title+" 命令行程序",Filter="应用程序|*.exe"};
                        if(dialog.ShowDialog(owner)!=true)return;
                        Prefs.CliPaths[provider]=dialog.FileName;Prefs.Save();_=Scan();
                    },15,26);
                    actions.Children.Add(pick.Space(4));
                    if(Prefs.CliPaths.ContainsKey(provider))
                        actions.Children.Add(Sky.Icon("close","恢复自动查找",()=>{Prefs.CliPaths.Remove(provider);Prefs.Save();_=Scan();},14,24));
                }
                if(state.Status!=CliStatus.Checking&&state.Status!=CliStatus.Unknown)
                    actions.Children.Add(Sky.Icon("refresh","重新检测",()=>_=Scan(),14,24));
                line.Children.Add(Sky.Pair(title,actions,54));
            }
            async Task Scan()
            {
                Display(new(provider,CliStatus.Checking));
                try
                {
                    var selected=Prefs.CliPaths.GetValueOrDefault(provider);
                    var state=Interactive?await AssistantCli.Check(provider,selected,lifetime.Token):
                        Connections.GetValueOrDefault(provider)??new(provider,CliStatus.Missing);
                    if(lifetime.IsCancellationRequested||Prefs.CliPaths.GetValueOrDefault(provider)!=selected)return;
                    Connections[provider]=state;
                    Display(state);
                }
                catch(OperationCanceledException){}
            }
            _=Scan();
        }
        return result;
    }
}
