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
    private readonly List<float> voicePeaks=[];

    internal void VoiceMenu(FrameworkElement anchor)
    {
        if(movie==null||!Idle)return;
        if(!movie.Tracks.CanEdit(Lane.Narration)){Notify("旁白轨已锁定。");return;}
        if(position>=movie.Length-.08){Notify("请将播放头移到片尾之前，为旁白留出时间。");return;}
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
        Pause();CloseAssetPreview();effectPlayer.Close();
        voiceStart=position;voiceRate=viewRate;viewRate=1;voicePeaks.Clear();
        VoiceLabel.Text="准备麦克风";VoiceTime.Text=Stamp(0);VoiceControls(true);
        string? path=null;
        try
        {
            var dir=projectPath==null?Path.Combine(folder,"旁白"):Path.Combine(Path.GetDirectoryName(projectPath)!,"旁白");
            Directory.CreateDirectory(dir);
            path=Path.Combine(dir,$"旁白-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.wav");
            voiceRecording=await EndpointCapture.StartAsync(path,false,device,lifetime.Token);
            Rail.VoiceStart(voiceStart);
            VoiceLabel.Text="正在录制旁白";
            KeepVoice.IsEnabled=DiscardVoice.IsEnabled=true;
            Seek(voiceStart);voiceBegan=MediaClock.Now;StartPlayback();
        }
        catch(Exception ex)
        {
            if(voiceRecording!=null){await voiceRecording.DisposeAsync();voiceRecording=null;}
            if(path!=null)TakeFiles.TryDelete(path);
            viewRate=voiceRate;VoiceControls(false);Problem(ex);
        }
    }
    private void SampleVoice()
    {
        if(voiceRecording is not {} recording||movie==null||finishingVoice)return;
        double seconds=MediaClock.Now-voiceBegan;
        voicePeaks.Add(Math.Clamp(recording.Peak,0,1));
        VoiceLabel.Text=seconds>1.5&&!recording.HeardAudio?"未检测到声音":"正在录制旁白";
        VoiceTime.Text=Stamp(seconds);
        if(voicePeaks.Count%2==1)Rail.VoiceLevel(Math.Min(movie.Length,voiceStart+seconds),voicePeaks.ToArray());
        if(voiceStart+seconds>=movie.Length||recording.Ended||!playing){_=FinishVoiceAsync(true);return;}
        // The audio device keeps running during a video decoder switch. Keep the picture on its clock.
        if(ready&&MediaClock.Now>ignorePlayerUntil&&Math.Abs(position-voiceStart-seconds)>.18)Seek(voiceStart+seconds);
    }
    private async void DropDub(object sender,RoutedEventArgs e)=>await FinishVoiceAsync(false);
    private async void KeepDub(object sender,RoutedEventArgs e)=>await FinishVoiceAsync(true);
    private async Task FinishVoiceAsync(bool keep)
    {
        if(voiceRecording is not {} recording||movie==null||finishingVoice)return;
        finishingVoice=true;KeepVoice.IsEnabled=DiscardVoice.IsEnabled=false;
        Pause();VoiceLabel.Text="正在停止录音";
        try
        {
            await recording.FinishAsync();
            if(!keep){TakeFiles.TryDelete(recording.Path);Notify("已放弃本次录音。");return;}
            double start=Math.Max(0,voiceBegan-recording.Origin);
            double duration=await Tools.AudioDurationAsync(recording.Path,lifetime.Token);
            double len=Math.Min(movie.Length-voiceStart,duration-start);
            if(len<.034){TakeFiles.TryDelete(recording.Path);Notify("录音过短，未添加到时间线。");return;}
            var asset=GetAsset(recording.Path,"旁白");asset.Duration=asset.End=duration;
            AddItem(new(ElementKind.Narration,voiceStart,voiceStart+len,UnitRect.Full)
                {File=recording.Path,SourceIn=start,Name="旁白",Audio=AudioStyle.Defaults(ElementKind.Narration,0)});
            Rail.SetWave(recording.Path,voicePeaks.ToArray(),duration);
            if(!recording.HeardAudio)Notify("未检测到声音。请检查麦克风和系统权限。");
        }
        catch(Exception ex)
        {
            if(!keep)TakeFiles.TryDelete(recording.Path);
            Problem(ex);
            if(keep&&File.Exists(recording.Path))Notify("录音已留在旁白文件夹，可尝试重新导入。",recording.Path);
        }
        finally
        {
            await recording.DisposeAsync();voiceRecording=null;finishingVoice=false;
            viewRate=voiceRate;VoiceControls(false);Seek(voiceStart,true);
        }
    }
}
