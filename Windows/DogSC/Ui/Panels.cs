using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace DogSC.Windows;

public partial class MainWindow
{
    private static readonly double[] Speeds=[.25,.5,.75,1,1.25,1.5,1.75,2,3,4];
    private static readonly string[] Languages=["zh","auto","en","ja"];
    private static readonly double[] Pauses=[.4,.6,.8,1,1.5,2,3];
    private static readonly int[] Levels=[-28,-32,-36,-40,-45,-50,-55];
    private string modelPath=MediaTools.BundledModel;

    private void SetupPanels()
    {
        CaptionList.ItemsSource=captionRows;
        void LayoutLines()
        {
            if(!TextPanel.IsVisible)return;
            CaptionList.MaxHeight=Math.Max(144,ShelfScroll.ViewportHeight-115-AllCueControls.ActualHeight-
                (SpeechOptions.IsVisible?SpeechOptions.ActualHeight:0));
        }
        AllCueControls.SizeChanged+=(_,_)=>LayoutLines();
        SpeechOptions.IsVisibleChanged+=(_,_)=>LayoutLines();
        TextPanel.IsVisibleChanged+=(_,_)=>LayoutLines();
        ShelfScroll.SizeChanged+=(_,_)=>LayoutLines();
        LoadModel();
        SpeechLanguage.ItemsSource=new[] {"中文","自动检测","英语","日语"};
        SpeechLanguage.SelectedIndex=0;
        PauseLength.ItemsSource=Pauses.Select(p=>p+" 秒").ToArray();
        PauseLength.SelectedIndex=2;
        QuietThreshold.ItemsSource=Levels.Select(v=>v+" dB").ToArray();
        QuietThreshold.SelectedIndex=3;
        UpdateModelLabel();
        foreach(var audio in new[] {sysPreview,micPreview,extraPreview}) audio.Failed+=s=>Notify(s);
    }

    private void LoadModel()
    {
        modelPath=File.Exists(Prefs.SpeechModel)?Prefs.SpeechModel:MediaTools.BundledModel;
        UpdateModelLabel();
    }
    private void SyncPanels()
    {
        if(movie==null)return;
        if(adjusting)return;
        SyncCaptions();UpdateMonitor();
        RebuildShelf();
    }
    private void SyncSelectedScene()
    {
        if(movie==null)return;
        RebuildInspector();
    }

    private void SetSpeed(double speed,string? key=null)
    {
        if(movie==null||!movie.Tracks.CanEdit(Lane.Picture))return;
        var cut=movie.Scenes[cursor.Index].Edit with {Speed=Math.Clamp(speed,.25,4)};
        Refine(movie.Update(cursor.Index,cut),key,"已同步调整片段、声音和字幕的速度。",cursor.Offset+cut.ToLocal(cursor.Source));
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
