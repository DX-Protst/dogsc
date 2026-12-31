using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DogSC.Windows;

/// <summary>A project that shares a directory with unrelated content must never trash that directory.
/// A folder is eligible only when this machine created it as a recording and every entry belongs to
/// a take still referenced by the project. A project file cannot grant that status to its own folder.</summary>
internal static class RecordingTrash
{
    public static string Target(string file,Movie movie,Preferences preferences)
    {
        string project=Path.GetFullPath(file);
        if(!Path.GetExtension(project).Equals(ProjectFile.Extension,StringComparison.OrdinalIgnoreCase)||!File.Exists(project))
            throw new FileNotFoundException("找不到当前项目。");
        if(!preferences.Recordings.Contains(project,StringComparer.OrdinalIgnoreCase))return project;
        var dir=new DirectoryInfo(Path.GetDirectoryName(project)!);
        if(dir.Parent==null||dir.Attributes.HasFlag(FileAttributes.ReparsePoint)||
            !string.Equals(Path.GetFileNameWithoutExtension(project),dir.Name,StringComparison.OrdinalIgnoreCase))return project;
        var allowed=new HashSet<string>(StringComparer.OrdinalIgnoreCase){project};
        foreach(var source in movie.Scenes.Select(s=>s.Source).Distinct())
        {
            string path=source.Video.Path;
            if(!string.Equals(Path.GetDirectoryName(path),dir.FullName,StringComparison.OrdinalIgnoreCase))continue;
            var match=Regex.Match(Path.GetFileName(path),@"^录屏-([0-9]{3,4})\.(mp4|mov)$");
            if(!match.Success||!int.TryParse(match.Groups[1].Value,out int n)||n<=0)continue;
            var take=new TakeFiles(dir.FullName,n){Mov=match.Groups[2].Value=="mov"};
            if(!take.Original.Equals(path,StringComparison.OrdinalIgnoreCase))continue;
            allowed.Add(path);allowed.Add(InputTrack.FileFor(path));allowed.Add(Clip.Sidecar(path));
            if(take.Camera==source.Camera)allowed.Add(take.Camera);
            if(take.Microphone==source.Microphone)allowed.Add(take.Microphone);
            if(take.SystemAudio==source.SystemAudio)allowed.Add(take.SystemAudio);
        }
        if(allowed.Count==1||dir.EnumerateFileSystemInfos().Any(f=>f is not FileInfo||
            f.Attributes.HasFlag(FileAttributes.ReparsePoint)||!allowed.Contains(f.FullName)))return project;
        return dir.FullName;
    }
}
internal sealed class TrashPrompt:FloatingCard
{
    internal bool Accepted {get;private set;}
    internal TrashPrompt(string text,bool all,bool dirty):base(336)
    {
        Topmost=false;Title="删除当前项目";
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        string title=text.Length>22?text[..10]+"…"+text[^10..]:text;
        var identity=Sky.Label(title,13,"Ink",true);identity.MaxWidth=257;identity.ToolTip=text;
        var file=Sky.Row(new Symbol("folder",20,"Muted").Space(0,0,8),identity);
        var cancel=Sky.Button("取消",Close,"Tool");
        var submit=Sky.Button("移到回收站",()=>{Accepted=true;Close();},"Primary");
        var row=Sky.Row(cancel,submit.Space(8));row.HorizontalAlignment=HorizontalAlignment.Right;
        string reason=all?"录制目录、项目和其中的原片将一起移到回收站。":"仅将当前工程文件移到回收站，保留所有素材。";
        Face.Child=Sky.Column(Sky.Label("删除当前项目？",16,"Ink",true),file.Space(0,16,0,11),
            Sky.Hint(reason+(dirty?" 未保存的修改将丢失。":""),12),row.Space(0,19)).Space(19,19,19,17);
        PreviewKeyDown+=(_,e)=>{if(e.Key is Key.Enter or Key.Escape){e.Handled=true;Close();}};
        Loaded+=(_,_)=>cancel.Focus();
    }
}
public partial class MainWindow
{
    private void FitProjectName(object sender,TextChangedEventArgs e)=>ResizeProjectField();
    private void ResizeProjectField()
    {
        double WidthOf(string s)=>new FormattedText(s,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,
            new Typeface(Sky.Family,FontStyles.Normal,FontWeights.Medium,FontStretches.Normal),13,Sky.Ink("Ink"),
            VisualTreeHelper.GetDpi(this).PixelsPerDip).WidthIncludingTrailingWhitespace;
        ProjectRename.Width=Math.Clamp(Math.Max(WidthOf(ProjectName),WidthOf(ProjectRename.Text))+23,96,ActualWidth<1030?145:240);
    }
    private void RenameKey(object sender,KeyEventArgs e)
    {
        if(e.Key is not (Key.Enter or Key.Escape))return;
        e.Handled=true;FinishRename(e.Key==Key.Enter);Rail.Focus();
    }
    private void EndRename(object sender,KeyboardFocusChangedEventArgs e)=>FinishRename(true);
    private void FinishRename(bool apply)
    {
        if(ProjectRename.Visibility!=Visibility.Visible)return;
        string value=ProjectRename.Text.Trim();
        ProjectRename.Visibility=Visibility.Collapsed;
        ProjectPicker.Visibility=RenameButton.Visibility=Visibility.Visible;
        if(apply&&movie!=null&&value.Length>0&&value!=ProjectName)
            Apply(movie with{Name=value},position,"已更新项目名称。");
    }
    private void OpenExportFolder()
    {
        try
        {
            if(!Directory.Exists(ExportDirectory))throw new IOException("请在「体验设置 → 编辑与导出」中设置导出位置。");
            Process.Start(new ProcessStartInfo(ExportDirectory){UseShellExecute=true});
        }
        catch(Exception ex){Problem(ex);}
    }
    private void SendRecordingToTrash(string file,Movie recorded)
    {
        var target=RecordingTrash.Target(file,recorded,Prefs);
        if(target.Equals(file,StringComparison.OrdinalIgnoreCase))
            throw new IOException("录制目录中还有其他文件。为保留它们，录制目录已保留，可从最近项目打开。");
        SendToTrash(target);Prefs.Recordings.Remove(file);
    }
    private async void TrashProject(object sender,RoutedEventArgs e)
    {
        if(!Idle||movie==null||projectPath==null)return;
        EndLesson(false);
        Pause();
        var current=movie;
        var file=Path.GetFullPath(projectPath);
        try
        {
            if(delivery?.Running==true){Notify("导出完成后可以移除项目。");return;}
            var target=RecordingTrash.Target(file,current,Prefs);
            var dialog=new TrashPrompt(ProjectName,target!=file,Dirty){Owner=this};
            Workspace.Opacity=.66;
            try{dialog.ShowDialog();}finally{Workspace.Opacity=1;}
            if(!dialog.Accepted)return;
            await preparation.PauseAsync();
            Previews.Cancel();await Previews.Completion;
            if(current!=movie||!Idle||target!=RecordingTrash.Target(file,current,Prefs))return;
            ClosePlayers();
            SendToTrash(target);
            if(File.Exists(file))throw new IOException("项目未移到回收站。");
            Prefs.Recordings.Remove(file);Prefs.Recents.RemoveAll(f=>file.Equals(f,StringComparison.OrdinalIgnoreCase));
            Prefs.Save();preparation.Reset();ClearDraft();
            try{RenderStorage.Clear(file);}catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex);}
            projectPath=null;movie=saved=null;undo.Clear();redo.Clear();position=0;
            ResetStudio();RefreshState();Hide();Home();
        }
        catch(Exception ex){if(movie!=null&&!ready)RefreshMovie(position,true);Problem(ex);}
    }
}
