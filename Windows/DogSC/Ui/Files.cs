using System.ComponentModel;
using System.Windows;
using Microsoft.Win32;

namespace DogSC.Windows;

public partial class MainWindow
{
    private static string SafeName(string text)
    {
        string clean=string.Concat(text.Where(ch=>!Path.GetInvalidFileNameChars().Contains(ch))).Trim(' ','.');
        return clean==""?"DogSC":clean[..Math.Min(clean.Length,105)];
    }
    private async void OpenVideo(object sender,RoutedEventArgs e)
    {
        if (!Idle) return;
        Pause();
        var dialog=new OpenFileDialog{Filter=OpenFiles,Title="打开视频、工程或中断的录制"};
        if (dialog.ShowDialog(this)==true) await LoadVideoAsync(dialog.FileName);
    }

    private async void DropVideo(object sender,DragEventArgs e)
    {
        if (!Idle || e.Data.GetData(DataFormats.FileDrop) is not string[] {Length:>0} files) return;
        if(e.Handled)return;
        var ext=Path.GetExtension(files[0]).ToLowerInvariant();
        if(movie!=null&&(Drawer.IsMouseOver||files.Length>1)&&
            files.All(f=>Path.GetExtension(f).Equals(ProjectFile.Extension,StringComparison.OrdinalIgnoreCase)))
        {e.Handled=true;await ImportProjectsAsync(files);return;}
        if (files.Length==1 && ext==".srt" && movie!=null) { await LoadSrtAsync(files[0]); return; }
        if (files.Length==1 && (movie==null || ext is ".dogscwin" or ".json")) {await LoadVideoAsync(files[0]);return;}
        if(movie!=null&&(Drawer.IsMouseOver||files.Any(f=>DogSC.Windows.Clip.Audio(f)||DogSC.Windows.Clip.Html(f))))
            await ImportIntoLibrary(files,audio:drawer!=DrawerPage.Media&&files.All(DogSC.Windows.Clip.Audio));
        else await AppendAsync(files);
    }

    private async Task<Footage> LoadMediaAsync(string path, CancellationToken token)
    {
        path=Path.GetFullPath(path);
        ProjectFile.ValidateMedia(path,false);
        var media=await Tools.ProbeAsync(path);
        IReadOnlyList<ClickPoint> recorded;
        try {recorded=await Task.Run(media.ReadClicks,token);}
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException or UnauthorizedAccessException or InvalidDataException)
        {
            if (MessageBox.Show(this,"无法读取点击文件。仍要打开原片吗？","DogSC",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)
                throw;
            recorded=[];
        }
        token.ThrowIfCancellationRequested();
        return new(media,recorded.ToArray(),Input:await Task.Run(()=>InputTrack.Read(path),token));
    }

    internal async Task LoadVideoAsync(string path)
    {
        if (!Idle || !await ConfirmReplaceAsync()) return;
        await WorkAsync("打开素材",async ct=>
        {
            if (path.EndsWith(ProjectFile.Extension,StringComparison.OrdinalIgnoreCase))
            {
                var project=await ProjectFile.OpenAsync(path,Tools,ct,missing=>
                {
                    var choose=new OpenFileDialog {Title="重新关联缺失素材 · "+Path.GetFileName(missing),
                        Filter="素材|*"+Path.GetExtension(missing),FileName=Path.GetFileName(missing)};
                    return choose.ShowDialog(this)==true ? choose.FileName:null;
                });
                ct.ThrowIfCancellationRequested();
                LoadMovie(project,path);
                Notify($"已打开工程    {Path.GetFileName(path)}");
            }
            else if (path.EndsWith(".recover.json",StringComparison.OrdinalIgnoreCase))
            {
                var take=await TakeFiles.RecoverAsync(path,Tools,ct);
                LoadMovie(NewFilm(new Movie([Scene.Full(take.Media,take.Markers)],new(),new()).WithRecordingSources()));
                Notify(take.Warning??"已恢复录制，请另存工程。",take.Media.Video.Path);
            }
            else
            {
                var media=await LoadMediaAsync(path,ct);
                LoadMovie(NewFilm(Movie.From(media)));
                Notify($"已打开原片，载入 {media.Clicks.Length} 个点击。单击画面可添加运镜焦点。");
            }
        });
    }

    private void LoadMovie(Movie next,string? file=null)
    {
        ClearDraft();
        Pause();
        ClosePlayers();
        projectPath=file;
        if(file!=null)Prefs.Remember(file);
        saved=next;
        movie=next;
        undo.Clear();redo.Clear();
        position=0;
        activePreset=null;snapshot=null;SceneName.Text="场景预设";
        ResetStudio();
        EnterEditor();
        RefreshMovie(0,true);
    }

    private async void AppendVideo(object sender,RoutedEventArgs e)
    {
        if (!Idle) return;
        Pause();
        var dialog=new OpenFileDialog{Filter=Videos,Multiselect=true,Title="选择要接到片尾的视频"};
        if (dialog.ShowDialog(this)==true) await AppendAsync(dialog.FileNames);
    }

    internal Task AppendAsync(IEnumerable<string> paths) => WorkAsync("正在追加素材",async ct=>
    {
        var list=new List<Scene>();
        foreach (string path in paths) list.Add(Scene.Full(await LoadMediaAsync(path,ct)));
        if (list.Count==0) return;
        if(movie==null)
        {
            LoadMovie(NewFilm(new(list.ToArray(),new(),new())));
            if(list.Count>1) saved=null;
        }
        else Apply(movie.Append(list.ToArray()),movie.Length,"已追加视频");
        Notify($"已追加 {list.Count} 段视频，可前移、后移或调整倍速。");
    });

    private async void SaveProject(object sender,RoutedEventArgs e) => await SaveAsync(false);
    private async void SaveProjectAs(object sender,RoutedEventArgs e) => await SaveAsync(true);
    internal async Task<bool> SaveAsync(bool saveAs)
    {
        if (movie==null || !Idle) return false;
        Pause();
        var dest=projectPath;
        if (dest==null || saveAs)
        {
            var first=movie.Scenes[0].Source.Video.Path;
            var dialog=new SaveFileDialog {Title="保存工程（引用原始素材）",DefaultExt=ProjectFile.Extension,
                Filter=ProjectFile.Picker, FileName=SafeName(ProjectName)+(saveAs?"-副本":"")+ProjectFile.Extension,
                InitialDirectory=Path.GetDirectoryName(dest??first), OverwritePrompt=true};
            if (dialog.ShowDialog(this)!=true) return false;
            dest=dialog.FileName;
        }
        bool ok=false;
        await WorkAsync("保存工程",async token=>
        {
            await ProjectFile.SaveAsync(movie,dest,token);
            projectPath=dest;saved=movie;Prefs.Remember(dest);ok=true;
            conversations?.Save(dest);
            Previews.Attach(movie,projectPath);
            preparation.Connect(projectPath);
            ClearDraft();RefreshState();
            Notify($"工程已保存    {dest}",dest);
        },false);
        return ok;
    }

    private async Task<bool> ConfirmReplaceAsync()
    {
        if (!Dirty) return true;
        Pause();
        var choice=MessageBox.Show(ActiveOwner,"当前工程有未保存的更改，是否先保存？","DogSC",
            MessageBoxButton.YesNoCancel,MessageBoxImage.Question);
        return choice==MessageBoxResult.No || (choice==MessageBoxResult.Yes && await SaveAsync(false));
    }

    private async void OnClosing(object? sender,CancelEventArgs e)
    {
        if (closingApproved) return;
        if(delivery?.Running==true&&(!Interactive||exiting))
        {
            e.Cancel=true;
            if(MessageBox.Show(ActiveOwner,"导出仍在进行。要停止导出并退出吗？","DogSC",
                MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)
            {exiting=false;return;}
            delivery.Cancel();await delivery.Completion;
            _=Dispatcher.InvokeAsync(Close);return;
        }
        if(voiceBusy)
        {
            e.Cancel=true;
            if(voiceRecording!=null&&!finishingVoice&&MessageBox.Show(this,"停止旁白并添加到工程，然后关闭？","DogSC",
                MessageBoxButton.OKCancel,MessageBoxImage.Question)==MessageBoxResult.OK)
            {
                await FinishVoiceAsync(true);
                _=Dispatcher.InvokeAsync(Close);
            }
            return;
        }
        if(Interactive && !exiting && !closeRequested && phase==Phase.Idle && IsVisible)
        {
            e.Cancel=true;
            await LeaveEditorAsync();return;
        }
        if (phase!=Phase.Idle)
        {
            e.Cancel=true;
            if (liveRequest!=null && phase is Phase.Recording or Phase.Paused)
            {
                if (MessageBox.Show(this,"停止录制并保存后退出？","DogSC",
                    MessageBoxButton.OKCancel,MessageBoxImage.Question)!=MessageBoxResult.OK) return;
                closeRequested=true;
                await EndCaptureAsync(false);
            }
            else
            {
                closeRequested=true;
                if(CancelButton.Visibility==Visibility.Visible || phase==Phase.Preparing) operation?.Cancel();
            }
            return;
        }
        if (!Dirty||Application.Current is not App) return;
        e.Cancel=true;
        closeRequested=false;
        if(await ConfirmReplaceAsync())
        {
            closingApproved=true;
            _ = Dispatcher.InvokeAsync(Close);
        }
        else exiting=false;
    }
}
