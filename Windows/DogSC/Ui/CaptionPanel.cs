using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace DogSC.Windows;

public partial class MainWindow
{
    private Subtitle[] captions=[];
    private int editingCue=-1;
    private sealed class Choice(Suggestion suggestion)
    {
        public SpanTime Range {get;}=suggestion.Range;
        public string Label {get;}=suggestion.Display;
        public bool Selected {get; set;}
    }
    private Choice[] choices=[];

    private void UpdateModelLabel()
    {
        ModelName.Text=File.Exists(modelPath) ? "离线 · "+Path.GetFileName(modelPath):"未选择语音模型";
        ModelName.ToolTip=modelPath;
    }

    private void ChooseModel(object sender,RoutedEventArgs e) => PickModel();
    private bool PickModel()
    {
        var picker=new OpenFileDialog{Title="选择受信任的 whisper.cpp 多语言模型",Filter="GGML 语音识别模型|*.bin"};
        if(picker.ShowDialog(this)!=true)return false;
        modelPath=Prefs.SpeechModel=picker.FileName;Prefs.Save();
        UpdateModelLabel();
        return true;
    }

    private bool MayReplaceCaptions() => captions.Length==0 || MessageBox.Show(this,
        "用新字幕替换当前字幕？可按 Ctrl + Z 撤销。","DogSC",MessageBoxButton.OKCancel)==MessageBoxResult.OK;

    private async void Recognize(object sender,RoutedEventArgs e)
    {
        if(movie==null || !Idle)return;
        Pause();
        if(!File.Exists(modelPath) && !PickModel())return;
        if(!MayReplaceCaptions())return;
        await WorkAsync("本机语音识别",async ct=>
        {
            var lines=await Tools.RecognizeAsync(movie,modelPath,Languages[Math.Max(0,SpeechLanguage.SelectedIndex)],
                Translate.IsChecked==true,VoiceOnly.IsChecked==true,ProgressReporter(),ct);
            if(lines.Length==0){Notify("未识别到语音。请检查语言、音量或所选音轨。");return;}
            ReplaceCues(lines,$"已识别 {lines.Length} 条字幕。请逐句核对文字和时间，尤其是翻译。");
        });
    }

    private async void ImportCaptions(object sender,RoutedEventArgs e)
    {
        var dialog=new OpenFileDialog{Title="导入当前成片时间轴的字幕",Filter="SRT 字幕|*.srt"};
        if (dialog.ShowDialog(this)==true) await LoadSrtAsync(dialog.FileName);
    }

    internal async Task LoadSrtAsync(string path)
    {
        if(movie==null || !MayReplaceCaptions())return;
        await WorkAsync("导入字幕",async ct=>
        {
            var lines=await Subtitles.ReadAsync(path,ct);
            var valid=lines.Where(c=>c.Start<movie.Length && c.End>0).ToArray();
            if(valid.Length==0)throw new InvalidDataException("没有找到落在当前时间线内的有效 SRT 字幕。");
            ReplaceCues(valid,$"已导入 {valid.Length} 条字幕。");
        });
    }

    private void ReplaceCues(Subtitle[] lines,string status)
    {
        if(movie==null)return;
        var next=movie.WithSubtitles(lines);
        Apply(next with {View=next.View with {ShowCaptions=true}},position,status);
        ShowPage(DrawerPage.Subtitles);
    }

    private void ClearSuggestions()
    {
        choices=[];
        Suggestions.ItemsSource=null;
        SuggestionsBox.Visibility=Visibility.Collapsed;
    }

    private void ShowSuggestions(Suggestion[] suggestions)
    {
        ClearSuggestions();
        if(suggestions.Length==0){Notify("没有找到符合条件的片段。");return;}
        choices=suggestions.Select(item=>new Choice(item)).ToArray();
        SelectAllSuggestions.IsChecked=false;
        Suggestions.ItemsSource=choices;
        SuggestionsBox.Visibility=Visibility.Visible;
        UpdateSelection();
        SuggestionsBox.BringIntoView();
        Notify($"找到 {choices.Length} 段。单击一行试听，勾选后再删除。");
    }

    private async void FindSilence(object sender,RoutedEventArgs e)
    {
        if(movie==null)return;
        await WorkAsync("查找停顿",async ct=>
        {
            var spans=await Tools.FindSilenceAsync(movie,Pauses[PauseLength.SelectedIndex],Levels[QuietThreshold.SelectedIndex],
                VoiceSilence.IsChecked==true,ProgressReporter(),ct);
            ShowSuggestions(spans);
        });
    }

    private void FindPhrase(object sender,RoutedEventArgs e)
    {
        var text=Phrase.Text.Trim();
        if(text.Length==0){Notify("请先输入要定位的短语。");return;}
        if(captions.Length==0){Notify("请先识别或导入字幕。");return;}
        ShowSuggestions(captions.Where(c=>c.Text.Contains(text,StringComparison.CurrentCultureIgnoreCase))
            .Select(c=>new Suggestion(new(c.Start,c.End),c.Text.Split('\n')[0])).ToArray());
    }

    private void FindRetakes(object sender,RoutedEventArgs e)
    {
        if(captions.Length==0){Notify("请先识别或导入字幕。");return;}
        ShowSuggestions(MediaTools.RepeatedPhrases(captions));
    }

    private void ToggleSuggestions(object sender,RoutedEventArgs e)
    {
        foreach(var item in choices)item.Selected=SelectAllSuggestions.IsChecked==true;
        Suggestions.Items.Refresh();
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        int count=choices.Count(c=>c.Selected);
        SelectAllSuggestions.IsChecked=choices.Length>0 && count==choices.Length;
        AcceptSuggestions.IsEnabled=count>0;
        AcceptSuggestions.Content=count>0 ? $"剪掉已选的 {count} 段":"请先勾选";
    }

    private void PreviewSuggestion(object sender,SelectionChangedEventArgs e)
    {
        if(Idle && Suggestions.SelectedItem!=null)Audition(this,e);
    }
    private void SuggestionChanged(object sender,RoutedEventArgs e)
    {
        if(sender is CheckBox {DataContext:Choice item} box)
        {
            item.Selected=box.IsChecked==true;
            UpdateSelection();
            Suggestions.SelectedItem=item;
        }
    }

    private void Audition(object sender,RoutedEventArgs e)
    {
        if(movie==null || !Idle)return;
        var item=(Suggestions.SelectedItem as Choice)??choices.FirstOrDefault(c=>c.Selected)??choices.FirstOrDefault();
        if(item==null)return;
        Pause(); Rail.SetSelection(item.Range);
        Seek(Math.Max(0,item.Range.Start-.6));
        auditionEnd=Math.Min(movie.Length,item.Range.End+.6);
        StartPlayback();
    }

    private void RemoveSuggestions(object sender,RoutedEventArgs e)
    {
        var ranges=choices.Where(i=>i.Selected).Select(i=>i.Range).ToArray();
        if(ranges.Length==0)return;
        Change(m=>m.Remove(ranges),Math.Max(0,ranges[0].Start-.35),$"已剪掉 {ranges.Length} 个所选区间，可按 Ctrl + Z 撤销。");
    }
}
