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

    private void SyncCaptions()
    {
        if(movie==null)return;
        var previous=editingCue>=0&&editingCue<captions.Length?captions[editingCue]:(Subtitle?)null;
        captions=movie.Subtitles();
        CaptionList.ItemsSource=captions.Select(c=>new CaptionItem($"{Stamp(c.Start)} – {Stamp(c.End)}",c.Text)).ToArray();
        if(previous is {} before&&picked.Kind==SelectKind.Caption&&picked.Index==editingCue&&editingCue<captions.Length&&
            before with {Appearance=null}==captions[editingCue] with{Appearance=null})return;
        editingCue=-1;
        CaptionEdit.Visibility=Visibility.Collapsed;
    }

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

    private async void SaveCaptions(object sender,RoutedEventArgs e)
    {
        if(movie==null || captions.Length==0){Notify("没有可导出的字幕。");return;}
        var dialog=new SaveFileDialog {Title="保存 SRT 字幕",Filter="SRT 字幕|*.srt", DefaultExt=".srt",
            FileName=Path.GetFileNameWithoutExtension(projectPath??movie.Scenes[0].Source.Video.Path)+".srt"};
        if(dialog.ShowDialog(this)!=true)return;
        await WorkAsync("保存字幕",async ct=>
        {
            await Subtitles.SaveAsync(dialog.FileName,captions,ct);
            Notify("已导出 SRT 字幕。",dialog.FileName);
        });
    }

    private void EditCue(int index, Subtitle cue)
    {
        ForgetMany();
        picked=index<0?default:new(SelectKind.Caption,index);
        Inspect(Pane.Caption);
        editingCue=index;
        CaptionEdit.Visibility=Visibility.Visible;
        var lines=cue.Text.ReplaceLineEndings("\n").Split('\n',2);
        CueText.Text=lines[0];SecondText.Text=lines.Length>1?lines[1]:"";
        CueStart.Text=Subtitles.Stamp(cue.Start);
        CueEnd.Text=Subtitles.Stamp(cue.End);
        CaptionEdit.BringIntoView();
    }

    private void SelectCaption(object sender,SelectionChangedEventArgs e)
    {
        if(!Idle || CaptionList.SelectedIndex<0)return;
        var index=CaptionList.SelectedIndex;
        Pause();Seek(captions[index].Start+.001);
        EditCue(index,captions[index]);
    }

    private void NewCaption(object sender,RoutedEventArgs e)
    {
        if(movie==null)return;
        Pause();
        CaptionList.SelectedIndex=-1;
        double start=Math.Min(position,Math.Max(0,movie.Length-.1));
        double end=Math.Min(movie.Length,start+2);
        var following=captions.FirstOrDefault(c=>c.Start>start+.1);
        if(following.Start>0)end=Math.Min(end,following.Start);
        EditCue(-1,new(start,end,""));
        CueText.Focus();
    }

    private void ApplyCaption(object sender,RoutedEventArgs e)
    {
        if(movie==null)return;
        if(!Subtitles.TryTime(CueStart.Text,out double start) || !Subtitles.TryTime(CueEnd.Text,out double end) ||
            end<=start || end>movie.Length+.001 || CueText.Text.Trim().Length==0)
        {
            Notify("请填写字幕，起止时间可用秒数或 00:00:00,000，终点须晚于起点且不能超出全片。");
            return;
        }
        string text=CueText.Text.Trim().ReplaceLineEndings("\n");
        if(!string.IsNullOrWhiteSpace(SecondText.Text))text+="\n"+SecondText.Text.Trim().ReplaceLineEndings("\n");
        var appearance=editingCue>=0&&editingCue<captions.Length?captions[editingCue].Appearance:null;
        var updated=captions.Where((_,i)=>i!=editingCue).Append(new(start,Math.Min(movie.Length,end),text,appearance));
        Apply(movie.WithSubtitles(updated),start+.001,"字幕已更新。");
    }

    private void DeleteCaption(object sender,RoutedEventArgs e)
    {
        if(movie==null)return;
        if(editingCue<0){CaptionEdit.Visibility=Visibility.Collapsed;return;}
        Apply(movie.WithSubtitles(captions.Where((_,i)=>i!=editingCue)),position,"已删除字幕，画面时长不变。");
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
