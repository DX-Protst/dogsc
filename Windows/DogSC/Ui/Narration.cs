using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DogSC.Windows;

public partial class MainWindow
{
    private EndpointCapture? voiceRecording;
    private bool voiceBusy,finishingVoice;
    private double voiceStart,voiceBegan,voiceRate;
    private string? dubEndpoint;
    private NarrationMeter? voiceMeter;
    private CancellationTokenSource? voicePreparing;
    private double voiceRefresh;

    internal void VoiceMenu(FrameworkElement anchor)
    {
        if(movie==null||!Idle)return;
        if(!movie.Tracks.CanEdit(Lane.Narration)){Notify("旁白轨已锁定。");return;}
        if(position>=movie.Length-.25){Notify("请将播放头移到片尾之前，为旁白留出时间。");return;}
        Pause();CloseAssetPreview();StopSkim();
        var panel=MenuAt(anchor,310,true);
        panel.Page("",stack=>
        {
            var title=Sky.Row(new Symbol("microphone",16,"Accent"),Sky.Label("录制旁白",14,"Ink",true).Space(9));
            var time=Sky.Label(Stamp(position),13,"Muted");time.FontFamily=new FontFamily("Consolas");
            stack.Children.Add(Sky.Pair(title,time,25));
            List<DeviceChoice> choices=[..Microphones];
            if(choices.Count==0)choices.Add(new("","系统默认"));else choices[0]=new("","系统默认");
            var selector=new ComboBox{ItemsSource=choices,SelectedIndex=Math.Max(0,choices.FindIndex(c=>c.Id==(dubEndpoint??Prefs.MicId))),
                Width=209,Height=31};
            stack.Children.Add(Sky.Pair(Sky.Label("麦克风",13,"Body",true),selector).Space(0,6,0,5));
            stack.Children.Add(Sky.Hint("画面静音播放，旁白录至独立音轨。",12));
            var start=Sky.Button("●  开始录音",()=>
            {
                dubEndpoint=((DeviceChoice)selector.SelectedItem).Id;
                panel.Close();_=BeginVoiceAsync(dubEndpoint);
            },"Primary");
            start.Height=31;
            var buttons=Sky.Row(Sky.Button("取消",panel.Close,"Bare"),start.Space(10));
            buttons.HorizontalAlignment=HorizontalAlignment.Right;
            stack.Children.Add(buttons.Space(0,12));
        });
        panel.Present();
    }
    private void VoiceControls(bool live)
    {
        voiceBusy=live;Header.IsEnabled=Bench.IsEnabled=Rail.IsEnabled=TimelineScroll.IsEnabled=!live;
        TrackToolbars.Visibility=Visible(!live);VoiceToolbar.Visibility=Visible(live);
        KeepVoice.IsEnabled=DiscardVoice.IsEnabled=false;
        if(!live){Rail.VoiceStart(null);RefreshState();}
    }
    private async Task BeginVoiceAsync(string device)
    {
        if(movie==null||!Idle||!Interactive)return;
        if(!ready){Notify("正在准备画面，请稍后再试。");return;}
        Pause();CloseAssetPreview();StopEffect();
        voiceStart=position;voiceRate=viewRate;viewRate=1;voiceRefresh=0;
        VoiceLabel.Text="准备麦克风";VoiceTime.Text=Stamp(0);VoiceControls(true);
        DiscardVoice.IsEnabled=true;
        using var preparing=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        voicePreparing=preparing;
        string? path=null;
        EndpointCapture? pending=null;
        try
        {
            var dir=projectPath==null?Path.Combine(folder,"旁白"):Path.Combine(Path.GetDirectoryName(projectPath)!,"旁白");
            Directory.CreateDirectory(dir);
            path=Path.Combine(dir,$"旁白-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.wav");
            var maximum=movie.Length-voiceStart+5;
            voiceMeter=new(maximum);
            pending=await EndpointCapture.StartAsync(path,false,device,preparing.Token,meter:voiceMeter);
            if(await voiceMeter.NeedsRetry(preparing.Token))
            {
                var original=pending.DeviceId;
                await pending.DisposeAsync();pending=null;
                preparing.Token.ThrowIfCancellationRequested();
                File.Delete(path);
                voiceMeter=new(maximum);
                pending=await EndpointCapture.StartAsync(path,false,original,preparing.Token,meter:voiceMeter);
            }
            preparing.Token.ThrowIfCancellationRequested();
            voiceRecording=pending;pending=null;
            Rail.VoiceStart(voiceStart);
            VoiceLabel.Text="正在录制旁白";
            KeepVoice.IsEnabled=DiscardVoice.IsEnabled=true;
            Seek(voiceStart);voiceBegan=MediaClock.Now;StartPlayback();
        }
        catch(Exception ex)
        {
            if(pending!=null)await pending.DisposeAsync();
            if(voiceRecording!=null){await voiceRecording.DisposeAsync();voiceRecording=null;}
            if(path!=null)TakeFiles.TryDelete(path);
            voiceMeter=null;viewRate=voiceRate;VoiceControls(false);
            if(ex is OperationCanceledException)Notify("已放弃本次录音。");else Problem(ex);
        }
        finally{voicePreparing=null;}
    }
    private void SampleVoice()
    {
        if(voiceRecording is not {} recording||movie==null||finishingVoice)return;
        double seconds=MediaClock.Now-voiceBegan;
        var meter=voiceMeter!;
        double trim=Math.Max(0,voiceBegan-recording.Origin);
        VoiceLabel.Text=seconds-Math.Max(0,meter.LastSignal-trim)>1.5?"未检测到声音":"正在录制旁白";
        VoiceTime.Text=Stamp(seconds);
        if(seconds>=voiceRefresh)
        {
            voiceRefresh=seconds+.04;
            Rail.VoiceLevel(Math.Min(movie.Length,voiceStart+seconds),meter,trim);
        }
        if(voiceStart+seconds>=movie.Length||recording.Ended||!playing){_=FinishVoiceAsync(true);return;}
        // The audio device keeps running during a video decoder switch. Keep the picture on its clock.
        if(ready&&MediaClock.Now>ignorePlayerUntil&&Math.Abs(position-voiceStart-seconds)>.18)Seek(voiceStart+seconds);
    }
    private async void DropDub(object sender,RoutedEventArgs e)=>await FinishVoiceAsync(false);
    private async void KeepDub(object sender,RoutedEventArgs e)=>await FinishVoiceAsync(true);
    private async Task FinishVoiceAsync(bool keep)
    {
        if(!keep&&voicePreparing!=null){voicePreparing.Cancel();return;}
        if(voiceRecording is not {} recording||movie==null||finishingVoice)return;
        double spoken=Math.Max(0,MediaClock.Now-voiceBegan);
        finishingVoice=true;KeepVoice.IsEnabled=DiscardVoice.IsEnabled=false;
        Pause();VoiceLabel.Text="正在停止录音";
        try
        {
            await recording.FinishAsync();
            if(!keep){TakeFiles.TryDelete(recording.Path);Notify("已放弃本次录音。");return;}
            double start=Math.Max(0,voiceBegan-recording.Origin);
            double duration=await Tools.AudioDurationAsync(recording.Path,lifetime.Token);
            double len=Math.Min(spoken,Math.Min(movie.Length-voiceStart,duration-start));
            if(len<.25){TakeFiles.TryDelete(recording.Path);Notify("录音过短，未添加到时间线。");return;}
            if(!await Task.Run(()=>NarrationMeter.HasSignal(recording.Path,start,len,lifetime.Token),lifetime.Token))
            {
                TakeFiles.TryDelete(recording.Path);
                Notify("麦克风没有收到声音，未添加旁白。请检查麦克风是否静音，或换一个输入设备。");
                return;
            }
            var asset=GetAsset(recording.Path,"旁白");asset.Duration=asset.End=duration;
            AddItem(new(ElementKind.Narration,voiceStart,voiceStart+len,UnitRect.Full)
                {File=recording.Path,SourceIn=start,Name="旁白",Audio=AudioStyle.Defaults(ElementKind.Narration,0)});
            Rail.SetWave(recording.Path,voiceMeter!.Read(0,duration),duration);
        }
        catch(Exception ex)
        {
            if(!keep)TakeFiles.TryDelete(recording.Path);
            Problem(ex);
            if(keep&&File.Exists(recording.Path))Notify("录音已留在旁白文件夹，可尝试重新导入。",recording.Path);
        }
        finally
        {
            await recording.DisposeAsync();voiceRecording=null;voiceMeter=null;finishingVoice=false;
            viewRate=voiceRate;VoiceControls(false);Seek(voiceStart,true);
        }
    }
}
