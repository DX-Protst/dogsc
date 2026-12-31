using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace DogSC.Windows;

internal sealed class MediaSetup : FloatingCard
{
    private readonly Button download,local,later;
    private readonly TextBlock status=Sky.Hint("",12);
    private readonly ProgressBar progress=new(){Minimum=0,Maximum=1,Height=5};
    private CancellationTokenSource? pending;
    private bool exitAfterStop;

    internal MediaSetup(bool missing):base(429)
    {
        Title="准备录制与剪辑组件";
        ShowInTaskbar=missing;Topmost=false;
        WindowStartupLocation=missing?WindowStartupLocation.CenterScreen:WindowStartupLocation.CenterOwner;
        Face.MouseLeftButtonDown+=(_,e)=>Sky.Drag(this,e);
        var title=Sky.Label(missing?"准备录制与剪辑组件":"录制与剪辑组件",18,"Ink",true);
        var close=Sky.Icon("close","关闭",Close,15,25);
        var header=Sky.Pair(Sky.Row(new Symbol("dogSmall",30),title.Space(10)),close,36);
        var note=Sky.Hint(missing||!MediaTools.Available?
            "DogSC 需要 FFmpeg 和 ffprobe 才能录制、编辑和导出。可以从 GitHub 下载一次，或选择已下载的原始 ZIP 包。":
            "本机已找到 FFmpeg 和 ffprobe。若当前版本缺少所需功能，可以为 DogSC 单独准备完整版本。",13);
        var package=Sky.Column(
            Sky.Pair(Sky.Label("Gyan FFmpeg  "+MediaEnginePackage.Version,13,"Ink",true),Sky.Label("约 258 MB",12,"Muted"),25),
            Sky.Label("Windows x64   ·   full_build   ·   GPLv3",12,"Muted"),
            Sky.Hint("保存在当前用户的 DogSC 文件夹，无需管理员权限。系统 PATH 保持不变。",12).Space(0,6));
        var card=new Border{CornerRadius=new(11),Padding=new(13,10,13,13),Child=package}.Paint("Well");
        card.ToolTip=MediaEnginePackage.Url+"\nSHA-256  "+MediaEnginePackage.Sha256;
        download=Sky.Button("下载并准备",()=>Begin(null),"Primary");
        local=Sky.Button("选择 ZIP…",Choose,"Soft","folder");
        later=Sky.Button(missing?"稍后再说":"关闭",()=>{if(pending!=null)pending.Cancel();else Close();},"Tool");
        status.Visibility=progress.Visibility=Visibility.Collapsed;
        progress.Foreground=Sky.Ink("Accent");progress.Background=Sky.Ink("Rail");
        var bottom=Sky.Pair(later,Sky.Row(local,download.Space(9)));
        later.HorizontalAlignment=HorizontalAlignment.Left;
        Face.Child=Sky.Column(header,note.Space(0,13,0,14),card,status.Space(0,12),progress.Space(0,8),bottom.Space(0,17)).Space(22,18,22,19);
        PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){e.Handled=true;Close();}};
        Closing+=(_,e)=>
        {
            if(pending==null)return;
            e.Cancel=true;exitAfterStop=true;pending.Cancel();
        };
    }

    private void Choose()
    {
        var dialog=new OpenFileDialog{Title="选择 "+MediaEnginePackage.FileName,Filter="FFmpeg 原始 ZIP 包|*.zip"};
        if(dialog.ShowDialog(this)==true)Begin(dialog.FileName);
    }

    private async void Begin(string? zip)
    {
        if(pending!=null)return;
        using var cts=new CancellationTokenSource();
        pending=cts;
        status.Visibility=progress.Visibility=Visibility.Visible;
        status.Tone("Muted");status.Text=zip==null?"正在连接 GitHub…":"正在读取本地组件包…";
        progress.Value=0;download.IsEnabled=local.IsEnabled=false;
        var normal=later.Content;later.Content="取消";
        var update=new Progress<RenderProgress>(p=>
        {
            if(pending!=cts)return;
            status.Text=p.Message;progress.Value=p.Fraction;
        });
        bool success=false;
        try
        {
            await Task.Run(()=>MediaEnginePackage.PrepareAsync(zip,MediaEnginePackage.Root,update,cts.Token),cts.Token);
            _=MediaTools.Find();
            success=true;
        }
        catch(OperationCanceledException)
        {
            status.Text=cts.IsCancellationRequested?"已取消准备。":"连接超时。可重试或选择已下载的 ZIP。";
        }
        catch(Exception ex)
        {
            status.Text="准备失败。"+ex.Message;
            status.Tone("Signal");
        }
        finally
        {
            pending=null;download.IsEnabled=local.IsEnabled=true;later.Content=normal;
            progress.Visibility=Visibility.Collapsed;
        }
        if(success||exitAfterStop)Close();
    }
}
