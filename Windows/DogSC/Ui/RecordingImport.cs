using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DogSC.Windows;

internal sealed record ImportSource(string Name,Movie Movie);
internal sealed class RecordingImport:FloatingCard
{
    internal bool Copies {get;private set;}=true;
    internal bool IncludeOthers {get;private set;}
    internal bool Confirmed {get;private set;}
    private readonly CancellationTokenSource closed=new();
    private readonly TextBlock note=Sky.Hint("",12);
    private readonly StackPanel previews=new();
    private readonly ImportSource[] candidates;
    internal RecordingImport(ImportSource[] projects):base(472)
    {
        candidates=projects;
        Topmost=false;Title="导入录屏项目";WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var body=Sky.Column(Sky.Label(projects.Length==1?Title:$"导入 {projects.Length} 个录屏项目",17,"Ink",true),
            Sky.Hint("只导入录制和标记，来源项目的剪辑、字幕和其他素材保持独立。",12).Space(0,5,0,14),
            new ScrollViewer{Content=previews,MaxHeight=252,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        int count=projects.Sum(p=>p.Movie.RecordingSources(true).Count(s=>s.Imported));
        if(count>0)body.Children.Add(Sky.Option($"同时导入来源项目中的其他 {count} 段录制",false,b=>{IncludeOthers=b;Refresh();}));
        body.Children.Add(Sky.Segments(["独立保存","引用原文件"],0,i=>{Copies=i==0;Cost();},32).Space(0,12,0,9));
        body.Children.Add(note);
        var cancel=Sky.Button("取消",Close);
        var ok=Sky.Button("导入",()=>{Confirmed=true;Close();},"Primary");
        body.Children.Add(Sky.Pair(Sky.Hint("一步导入，Ctrl + Z 可撤销",11),Sky.Row(cancel,ok.Space(8)),32).Space(0,18));
        Face.Child=body.Space(22,22,22,22);
        Loaded+=(_,_)=>Refresh();
        PreviewKeyDown+=(_,e)=>
        {
            if(e.Key is not (Key.Escape or Key.Enter))return;
            e.Handled=true;Confirmed=e.Key==Key.Enter;Close();
        };
        Closed+=(_,_)=>{closed.Cancel();closed.Dispose();};
    }
    private void Cost()
    {
        if(!Copies){note.Text="不复制录制。移动、删除来源项目或断开磁盘后，素材将无法使用。";return;}
        long bytes=0;
        foreach(var path in candidates.SelectMany(p=>p.Movie.RecordingCopy(IncludeOthers).Files).Distinct(MediaIndex.Paths))
        {
            try{bytes+=new FileInfo(path).Length;}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
        }
        note.Text=$"移走来源项目也能用。将为本项目复制约 {bytes/1048576d:0.##} MB 的录制文件。";
    }
    private void Refresh()
    {
        previews.Children.Clear();
        foreach(var project in candidates)
        {
            var film=project.Movie.RecordingCopy(IncludeOthers);
            var clips=film.Sources.Select(s=>s.Source).ToArray();
            var first=clips[0].Video;
            var chips=Sky.Row();
            void Chip(string icon,string label)=>chips.Children.Add(Sky.Row(new Symbol(icon,13,"Muted"),Sky.Label(label,11,"Body").Space(4)).Space(0,0,10));
            if(clips.Any(c=>c.Clicks.Length>0||c.Input?.Pointer.Length>0))Chip("cursor","鼠标");
            if(clips.Any(c=>c.Microphone!=null))Chip("microphone","麦克风");
            if(clips.Any(c=>c.Camera!=null))Chip("camera","摄像头");
            if(clips.Any(c=>c.SystemAudio!=null||c.Video.HasAudio&&!c.HasSeparateAudio))Chip("speaker","原声");
            var image=new Image{Width=94,Height=58,Stretch=Stretch.UniformToFill};
            image.Clip=new RectangleGeometry(new(0,0,94,58),6,6);
            var row=new DockPanel();row.Children.Add(image.Space(0,0,12));
            var meta=$"{TimeSpan.FromSeconds(film.Length):mm\\:ss}   ·   {first.Width} × {first.Height}   ·   {first.Fps} fps";
            row.Children.Add(Sky.Column(Sky.Label(project.Name,13,"Ink",true),Sky.Label(meta,11,"Muted").Space(0,4,0,5),chips));
            previews.Children.Add(new Border{Child=row,Padding=new(10),CornerRadius=new(11)}.Paint("Well").Space(0,0,0,6));
            _=Preview(image,first,closed.Token);
        }
        Cost();
    }
    private static async Task Preview(Image image,Clip clip,CancellationToken ct)
    {
        try{image.Source=await MediaTools.Find().PosterAsync(clip.Path,Math.Min(.4,clip.Duration*.2),222,ct);}
        catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex.Message);}
    }
}

public partial class MainWindow
{
    private string CopyRoot(string kind)
    {
        string root=projectPath==null?Path.Combine(Interactive?Folder:Soundtrack.Root,"项目素材"):Path.GetDirectoryName(projectPath)!;
        return Path.Combine(root,SafeName(ProjectName)+".media",kind+"-"+Guid.NewGuid().ToString("N")[..10]);
    }
    internal Task ImportProjectAsync(string path)=>ImportProjectsAsync([path]);
    internal async Task ImportProjectsAsync(string[] paths,bool? copy=null,bool additional=false)
    {
        if(movie==null||!Idle)return;
        int inserted=0;
        await WorkAsync("检查录制素材",async token=>
        {
            var source=new List<ImportSource>();
            foreach(string path in paths.Distinct(MediaIndex.Paths))
            {
                if(MediaIndex.Paths.Equals(path,projectPath))continue;
                var film=await ProjectFile.OpenAsync(path,Tools,token,recordingsOnly:true);
                if(film.RecordingSources(true).Length==0)throw new InvalidOperationException("所选工程中没有录制。");
                source.Add(new(film.Name.Length>0?film.Name:Path.GetFileNameWithoutExtension(path),film));
            }
            if(source.Count==0){Notify("已经打开这个工程。");return;}
            if(copy==null&&Interactive)
            {
                var sheet=new RecordingImport(source.ToArray()){Owner=this};sheet.ShowDialog();
                if(!sheet.Confirmed)return;
                copy=sheet.Copies;additional=sheet.IncludeOthers;
            }
            var result=movie;
            Activity.Text=copy!=false?"正在复制录制素材…":"正在导入录制…";
            foreach(var candidate in source)
            {
                var original=candidate.Movie.RecordingCopy(additional);
                var ids=result.RecordingSources().Select(s=>s.OriginalId??s.Id).ToHashSet();
                if(original.Sources.All(s=>ids.Contains(s.OriginalId??s.Id)))continue;
                if(copy!=false)
                {
                    var report=new Progress<(int Done,int Total)>(n=>
                    {
                        if(phase!=Phase.Working)return;
                        Progress.IsIndeterminate=false;Progress.Value=n.Done/(double)Math.Max(1,n.Total);
                        Detail.Text=$"已复制 {n.Done} / {n.Total} 个文件";Detail.Visibility=Visibility.Visible;
                    });
                    original=await MediaCopy.CollectAsync(original,CopyRoot("录制"),token,report);
                }
                result=result.ImportRecordings(original,candidate.Name,additional);
            }
            token.ThrowIfCancellationRequested();
            inserted=result.RecordingSources().Length-movie.RecordingSources().Length;
            if(inserted>0)Apply(result,position,$"已导入 {inserted} 段录制。点按加号或拖动到主轨插入。");
            else Notify("素材箱里已经有这段录制。");
        });
        if(inserted>0)
        {
            mediaFilter=1;globalShelf=false;currentGroup=null;search="";
            ShowPage(DrawerPage.Media);
        }
    }
    private async Task CopyToProject(Asset[] files)
    {
        if(movie==null||!Idle)return;
        await WorkAsync("保存到本项目",async token=>
        {
            var dest=Directory.CreateDirectory(CopyRoot("素材")).FullName;
            var list=movie.Library.ToList();
            foreach(var file in files)
            {
                string name=MediaCopy.Unique(dest,file.File);
                await MediaCopy.OneAsync(file.File,name,token);
                list.Add(new(name,file.Title));
            }
            globalShelf=false;currentGroup=null;mediaFilter=0;search="";
            Apply(movie with{Library=list.ToArray()},position,"已保存独立副本。");
        });
    }
}
