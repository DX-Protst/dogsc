using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace DogSC.Windows;

public partial class MainWindow
{
    private static readonly double[] Speeds=[.25,.5,.75,1,1.25,1.5,1.75,2,3,4];
    private static readonly string[] Backgrounds=["152C4B","0F1219","FFFFFF","E8EEFA","4661B6","545077","B7DACA","E6B982"];
    private static readonly string[] TextColors=["FFFFFF","FFDE71","BBEDFF","A2FFCF","FFBAB4"];
    private static readonly string[] Languages=["zh","auto","en","ja"];
    private static readonly double[] Pauses=[.4,.6,.8,1,1.5,2,3];
    private static readonly int[] Levels=[-28,-32,-36,-40,-45,-50,-55];
    private string modelPath=MediaTools.BundledModel;
    private readonly record struct SceneItem(string Title,string Duration);
    private sealed record CaptionItem(string Time,string Text);

    private void SetupPanels()
    {
        Speed.ItemsSource=Speeds.Select(v=>v+"×").ToArray();
        BgColor.ItemsSource=new[] {"深海蓝","炭黑","白色","浅灰蓝","靛蓝","灰紫","薄荷绿","杏黄"};
        Anchor.ItemsSource=new[] {"右下角","左下角","右上角","左上角"};
        SubColor.ItemsSource=new[] {"白色","亮黄","浅蓝","青绿","浅红"};
        SpeechLanguage.ItemsSource=new[] {"中文","自动检测","英语","日语"};
        SpeechLanguage.SelectedIndex=0;
        PauseLength.ItemsSource=Pauses.Select(p=>p+" 秒").ToArray();
        PauseLength.SelectedIndex=2;
        QuietThreshold.ItemsSource=Levels.Select(v=>v+" dB").ToArray();
        QuietThreshold.SelectedIndex=3;
        UpdateModelLabel();
        foreach(var audio in new[] {sysPreview,micPreview,extraPreview}) audio.Failed+=s=>Notify(s);
    }

    private void SyncPanels()
    {
        if(movie==null)return;
        SceneList.ItemsSource=movie.Scenes.Select((s,i)=>new SceneItem($"{i+1:00}   {Path.GetFileName(s.Source.Video.Path)}",
            $"{s.Length:0.00}s · {s.Edit.Speed:0.##}×")).ToArray();
        ClipHeading.Text=$"主画面   ·   {movie.Scenes.Length} 段";
        var marks=movie.Markers().Select(m=>$"{Stamp(m.Marker.Time)}    {m.Marker.Label}").ToArray();
        MarkersList.ItemsSource=marks;
        NoMarkers.Visibility=Visible(marks.Length==0);
        SyncCaptions();
        var view=movie.View;
        foreach(RadioButton button in Lens.Children)
            button.IsChecked=Math.Abs(double.Parse((string)button.Tag,CultureInfo.InvariantCulture)-view.Zoom)<.01;
        DrawClicks.IsChecked=view.ClickRings;
        Inset.Value=view.Inset*100;
        InsetValue.Text=$"{Inset.Value:0}%";
        BgColor.SelectedIndex=Array.IndexOf(Backgrounds,view.Background);
        ShowPip.IsChecked=view.Camera;
        PipOptions.IsEnabled=movie.HasCamera && view.Camera;
        PipName.Text=view.Overlay!=null ? Path.GetFileName(view.Overlay) : movie.HasCamera ? "跟随录制摄像头轨道":"可选择视频作为画中画";
        PipName.ToolTip=view.Overlay;
        PipSize.Value=view.CameraWidth*100;
        PipSizeValue.Text=$"{PipSize.Value:0}%";
        Anchor.SelectedIndex=(int)view.CameraCorner;
        FlipPip.IsChecked=view.Mirror;
        ShowSubtitles.IsChecked=view.ShowCaptions;
        SubtitleBox.IsChecked=view.CaptionBox;
        FontSizeSlider.Value=view.CaptionSize*1000;
        SubColor.SelectedIndex=Array.IndexOf(TextColors,view.CaptionColor);
        var sound=movie.Sound;
        MuteAll.IsChecked=sound.Mute;
        SoundOptions.IsEnabled=!sound.Mute;
        SysVolume.Value=sound.SystemVolume*100;
        SysVolumeText.Text=$"{SysVolume.Value:0}%";
        MicVolume.Value=sound.MicVolume*100;
        MicVolumeText.Text=$"{MicVolume.Value:0}%";
        MicDelay.Value=sound.MicDelay*1000;
        DelayValue.Text=$"{MicDelay.Value:0} ms";
        MicDelay.IsEnabled=MicVolume.IsEnabled=movie.Scenes.Any(s=>s.Source.Microphone!=null);
        ExtraOptions.Visibility=Visible(sound.ExtraAudio!=null);
        ExtraName.Text=sound.ExtraAudio==null ? "可添加一条旁白或其他音频" : Path.GetFileName(sound.ExtraAudio);
        ExtraName.ToolTip=sound.ExtraAudio;
        ExtraOffset.Text="开始位置    "+Stamp(sound.ExtraStart);
        ExtraGain.Value=sound.ExtraVolume*100;
        ExtraValue.Text=$"{ExtraGain.Value:0}%";
    }

    private void SyncSelectedScene()
    {
        if(movie==null)return;
        bool before=updating;
        updating=true;
        try
        {
            var scene=movie.Scenes[cursor.Index];
            var cut=scene.Edit;
            currentPanelIndex=cursor.Index;
            SceneList.SelectedIndex=cursor.Index;
            if(SceneList.SelectedItem!=null) SceneList.ScrollIntoView(SceneList.SelectedItem);
            Speed.SelectedIndex=Array.FindIndex(Speeds,n=>Math.Abs(n-cut.Speed)<.001);
            CutGain.Value=cut.Volume*100;
            CutGainValue.Text=$"{CutGain.Value:0}%";
            IgnoreClicks.IsChecked=cut.SuppressClicks;
            Shots.Text=$"{plan.Count} 段运镜";
            VideoInfo.Text=$"{scene.Source.Video.Width} × {scene.Source.Video.Height}  ·  {scene.Source.Video.Fps} fps";
        }
        finally{updating=before;}
    }

    private void SpeedChanged(object sender,SelectionChangedEventArgs e)
    {
        if(!Idle || movie==null || Speed.SelectedIndex<0)return;
        var cut=movie.Scenes[cursor.Index].Edit with {Speed=Speeds[Speed.SelectedIndex]};
        Apply(movie.Update(cursor.Index,cut),cursor.Offset+cut.ToLocal(cursor.Source),"已同步调整片段、声音和字幕的速度。");
    }

    private void ChangeVolume(object sender,RoutedPropertyChangedEventArgs<double> e)
    {
        if(!Idle || movie==null)return;
        if(sender==CutGain)
        {
            var edit=movie.Scenes[cursor.Index].Edit with {Volume=CutGain.Value/100};
            Apply(movie.Update(cursor.Index,edit),position,"已调整当前片段音量。","volume"+cursor.Index);
        }
        else SetMix();
    }

    private void MixChanged(object sender,RoutedEventArgs e) {if(Idle) SetMix();}
    private void SetMix()
    {
        if(movie==null)return;
        Mix mix=movie.Sound with {SystemVolume=SysVolume.Value/100,MicVolume=MicVolume.Value/100,ExtraVolume=ExtraGain.Value/100,
            Mute=MuteAll.IsChecked==true,MicDelay=MicDelay.Value/1000};
        Apply(movie with {Sound=mix},position,"已更新混音。高于 100% 的增益以导出效果为准。","mix");
    }

    private void ScaleChanged(object sender,RoutedEventArgs e)
    {
        if(!Idle || movie==null)return;
        double zoom=double.Parse((string)((RadioButton)sender).Tag,CultureInfo.InvariantCulture);
        Apply(movie with {View=movie.View with {Zoom=zoom}},position,"已更新全片运镜倍率。");
    }

    private void SuppressChanged(object sender,RoutedEventArgs e)
    {
        if(!Idle || movie==null)return;
        var cut=movie.Scenes[cursor.Index].Edit with {SuppressClicks=IgnoreClicks.IsChecked==true};
        Apply(movie.Update(cursor.Index,cut),position,"已更新当前片段运镜来源。");
    }

    private void ClearFocus(object sender,RoutedEventArgs e)
    {
        if(!Idle || movie==null)return;
        var cut=movie.Scenes[cursor.Index].Edit with {Added=[]};
        Apply(movie.Update(cursor.Index,cut),position,"已移除当前片段的手动焦点。");
    }

    private void LookSlider(object sender,RoutedPropertyChangedEventArgs<double> e) => SetLook(((Slider)sender).Name);
    private void LookChanged(object sender,RoutedEventArgs e) => SetLook(null);
    private void LookSelected(object sender,SelectionChangedEventArgs e) => SetLook(null);
    private void SetLook(string? merge)
    {
        if(!Idle || movie==null)return;
        var view=movie.View with {ClickRings=DrawClicks.IsChecked==true,Inset=Inset.Value/100,
            Background=Backgrounds[Math.Max(0,BgColor.SelectedIndex)],
            Camera=ShowPip.IsChecked==true,CameraCorner=(Corner)Math.Max(0,Anchor.SelectedIndex),
            CameraWidth=PipSize.Value/100,Mirror=FlipPip.IsChecked==true,
            ShowCaptions=ShowSubtitles.IsChecked==true,CaptionSize=FontSizeSlider.Value/1000,
            CaptionColor=TextColors[Math.Max(0,SubColor.SelectedIndex)],CaptionBox=SubtitleBox.IsChecked==true};
        Apply(movie with {View=view},position,"已更新画面设置。",merge);
    }

    private async void AddOverlay(object sender,RoutedEventArgs e)
    {
        if(movie==null)return;
        var dialog=new OpenFileDialog{Filter=Videos,Title="从片头添加画中画，使用图像轨道"};
        if(dialog.ShowDialog(this)!=true)return;
        await WorkAsync("检查画中画",async ct=>
        {
            ProjectFile.ValidateMedia(dialog.FileName,false);
            await Tools.ProbeAsync(dialog.FileName);
            ct.ThrowIfCancellationRequested();
            Apply(movie with {View=movie.View with {Overlay=dialog.FileName,Camera=true}},position,"画中画从片头播放，不叠加其声音。");
        });
    }
    private void RemoveOverlay(object sender,RoutedEventArgs e)
    {
        if(movie!=null) Apply(movie with {View=movie.View with {Overlay=null}},position,"已移除外部画中画。");
    }

    private async void AddAudio(object sender,RoutedEventArgs e)
    {
        if(movie==null)return;
        var dialog=new OpenFileDialog{Filter="音频|*.wav;*.m4a;*.aac;*.mp3;*.flac;*.ogg",Title="选择旁白或其他音频"};
        if(dialog.ShowDialog(this)!=true)return;
        await WorkAsync("检查音轨",async ct=>
        {
            ProjectFile.ValidateMedia(dialog.FileName,true);
            await Tools.AudioDurationAsync(dialog.FileName,ct);
            Apply(movie with {Sound=movie.Sound with {ExtraAudio=dialog.FileName,ExtraStart=0}},position,"已添加附加音轨。");
        });
    }

    private void RemoveAudio(object sender,RoutedEventArgs e)
    {
        if(movie!=null) Apply(movie with {Sound=movie.Sound with {ExtraAudio=null,ExtraStart=0}},position,"已移除附加音轨。");
    }
    private void SetAudioPosition(object sender,RoutedEventArgs e)
    {
        if(movie!=null) Apply(movie with {Sound=movie.Sound with {ExtraStart=position}},position,"附加声音从播放头开始。");
    }
    private void ResetAudioPosition(object sender,RoutedEventArgs e)
    {
        if(movie!=null) Apply(movie with {Sound=movie.Sound with {ExtraStart=0}},position,"附加声音从片头开始。");
    }
}
