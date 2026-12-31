using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace DogSC.Windows;

public partial class MainWindow
{
    private void CaptionMenu(object sender,RoutedEventArgs e)=>CaptionOptions().Present();
    internal FlyCard CaptionOptions()
    {
        var panel=MenuAt(CueMenu,210,true);
        panel.ContentInset=new Thickness(6,4,6,4);
        panel.Page("",stack=>
        {
            void Add(string icon,string label,Action action,string detail="",bool enabled=true)
            {
                var button=Sky.Button(label,()=>{panel.Close();action();},"Bare");
                button.IsEnabled=enabled;
                button.Height=detail.Length==0?27:37;
                button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                button.Padding=new Thickness(7,0,3,0);
                var text=Sky.Column(Sky.Label(label,12,"Ink"));
                if(detail.Length>0)text.Children.Add(Sky.Label(detail,10,"Muted").Space(0,1));
                text.VerticalAlignment=VerticalAlignment.Center;
                button.Content=Sky.Row(new Symbol(icon,15,"Muted").Space(0,0,9),text);
                stack.Children.Add(button);
            }
            bool writable=movie!=null&&movie.Tracks.CanEdit(Lane.Caption);
            Add("sparkle","用 AI 生成字幕",GenerateCaptions,enabled:writable);
            Add("wand","整理字幕",TidyCaptions,"整理文字，保留字幕时间",writable&&captions.Length>0);
            Add("waveform","对齐语音",AlignCaptions,"微调字幕两端的短暂静音",writable&&captions.Length>0);
            stack.Children.Add(Sky.Rule(5));
            Add("download","导入 SRT…",()=>ImportCaptions(this,new()),enabled:writable);
            Add("export","导出 SRT…",SaveCaptions,enabled:captions.Length>0);
        });
        return panel;
    }
    private void GenerateCaptions()
    {
        if(Prefs.Assistant==AssistantKind.Local)
        {
            SpeechOptions.Visibility=Visible(!SpeechOptions.IsVisible);
            return;
        }
        // A connected CLI always requires an explicit send by the person editing the project.
        if(string.IsNullOrWhiteSpace(composeText))composeText="请根据口播生成字幕，并按语音停顿校准时间。";
        ShowPage(DrawerPage.Assistant);
        ask?.Focus();
    }
    private void TidyCaptions()
    {
        if(movie==null||captions.Length==0||!Idle)return;
        var cleaned=CaptionText.Normalize(captions);
        if(cleaned.SequenceEqual(captions)){Notify("字幕文字已经整理好。");return;}
        Apply(movie.WithSubtitles(cleaned),position,"已整理字幕，保留原有时间。");
    }
    private async void AlignCaptions()
    {
        if(movie==null||!Idle||captions.Length==0)return;
        var source=movie;
        Pause();
        await WorkAsync("对齐语音",async ct=>
        {
            var lines=await Tools.AlignCaptionsAsync(source,true,ProgressReporter(),ct);
            ct.ThrowIfCancellationRequested();
            if(!ReferenceEquals(movie,source))throw new InvalidOperationException("时间线已更改，请重新对齐。");
            int changes=lines.Where((c,i)=>c!=captions[i]).Count();
            if(changes==0){Notify("没有发现需要调整的字幕静音。");return;}
            Apply(source.WithSubtitles(lines),position,$"已微调 {changes} 条字幕的起止时间。");
        });
    }
    private async void SaveCaptions()
    {
        if(movie==null||captions.Length==0)return;
        var dialog=new SaveFileDialog {Title="导出 SRT 字幕",Filter="SRT 字幕|*.srt",DefaultExt=".srt",
            FileName=Path.GetFileNameWithoutExtension(projectPath??movie.Scenes[0].Source.Video.Path)+".srt"};
        if(dialog.ShowDialog(this)!=true)return;
        string path=dialog.FileName,secondary=Path.ChangeExtension(path,"secondary.srt");
        var lines=captions;
        bool bilingual=lines.Any(c=>CaptionText.Lines(c.Text).secondary.Length>0);
        if(bilingual&&File.Exists(secondary)&&MessageBox.Show(this,"第二语言文件已存在。要替换它吗？\n"+secondary,
            "DogSC",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        await WorkAsync("保存字幕",async ct=>
        {
            await Subtitles.SaveLanguagesAsync(path,lines,ct);
            Notify(bilingual?"已分别导出原文和第二语言的 SRT 字幕。":"已导出 SRT 字幕。",path);
        });
    }
}
