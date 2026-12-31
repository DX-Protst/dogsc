using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace DogSC.Windows;

internal sealed class Delivery
{
    public Movie Film {get;}
    public ExportOptions Options {get;}
    public ExportScope? Scope {get;}
    public string Path {get;}
    public RenderResult? Result {get;private set;}
    public Exception? Error {get;private set;}
    public RenderProgress Status {get;private set;}
    public bool Running=>!Completion.IsCompleted;
    public Task Completion {get;private set;}=Task.CompletedTask;
    public event Action? Changed;
    public event Action? Finished;
    private readonly CancellationTokenSource stop=new();
    public Delivery(Movie movie,ExportOptions options,ExportScope? scope,string path)
    {Film=movie;Options=options;Scope=scope;Path=path;}
    public void Cancel(){if(Running)stop.Cancel();}
    public void Begin(ExportCache prepared,bool replace)
    {
        Completion=ProcessAsync(prepared,replace);
    }
    private async Task ProcessAsync(ExportCache prepared,bool replace)
    {
        await Task.Yield();
        try
        {
            await prepared.PauseAsync();
            var progress=new Progress<RenderProgress>(p=>{if(Running){Status=p;Changed?.Invoke();}});
            Result=await MediaTools.Find().RenderAsync(Film,Options,Path,progress,stop.Token,replace,Scope,prepared);
        }
        catch(Exception e){Error=e;}
        finally
        {
            stop.Dispose();
            Finished?.Invoke();
        }
    }
}

public partial class MainWindow
{
    private readonly ExportCache preparation=new();
    private readonly DispatcherTimer exportTimer=new(){Interval=TimeSpan.FromSeconds(1.1)};
    private long nextPreparation;
    private Delivery? delivery;
    internal string? CurrentProjectFile=>projectPath;
    internal string ExportDirectory=>Directory.Exists(Prefs.ExportFolder)?Prefs.ExportFolder:
        Path.GetDirectoryName(projectPath??movie?.Scenes[0].Source.Video.Path)??folder;
    internal void CacheChanged()
    {
        nextPreparation=Environment.TickCount64+30_000;
        Previews.Validate();
        if(movie!=null&&!preparation.PreparedFor(movie,CurrentOutput))preparation.Reset();
    }
    internal void ChangePreparation(bool enabled)
    {
        Prefs.PrepareExport=enabled;
        if(!enabled)preparation.Interrupt();
        nextPreparation=Environment.TickCount64+1000;Prefs.Save();
    }
    private void SetupDelivery()
    {
        RenderStorage.LimitGB=Prefs.CacheLimitGB;
        exportTimer.Tick+=(_,_)=>
        {
            if(!Prefs.PrepareExport||movie==null||delivery?.Running==true||!IsVisible)return;
            if(playing||!Idle||Previews.Busy||Rail.IsMouseCaptured||Forms.SystemInformation.PowerStatus.PowerLineStatus==Forms.PowerLineStatus.Offline)
            {preparation.Interrupt();nextPreparation=Environment.TickCount64+6000;return;}
            if(Environment.TickCount64<nextPreparation||preparation.Active)return;
            nextPreparation=Environment.TickCount64+18000;
            try{_=preparation.PrepareAsync(movie,CurrentOutput,Tools);}
            catch(Exception e){System.Diagnostics.Debug.WriteLine(e);}
        };
        if(Interactive)exportTimer.Start();
    }
    private void ExportVideo(object sender,RoutedEventArgs e)=>ShowExport(false);
    private void OnlyAudio(object sender,RoutedEventArgs e)=>ShowExport(true);
    internal ExportScope? SelectionScope
    {
        get
        {
            if(movie==null)return null;
            if(Rail.Range is {Length:>.0001} range)return ExportScope.At(movie,range);
            var selected=Targets.Where(p=>p.Kind==SelectKind.Scene).Select(p=>p.Index).Distinct().Order().ToArray();
            if(selected.Length==0||selected[^1]>=movie.Scenes.Length||selected[^1]-selected[0]+1!=selected.Length)return null;
            return new(selected[0],selected[^1]);
        }
    }
    private void ExportSelection()
    {
        if(SelectionScope is not {} scope){Notify("先选中主轨片段，按住 Shift 可连续选择多段。");return;}
        ShowExport(false,scope);
    }
    private void ShowExport(bool audio,ExportScope? scope=null)
    {
        if(!Idle||movie==null)return;
        EndLesson(true);
        Pause();floating?.Close();
        var active=delivery is {Running:true}?delivery:null;
        var dialog=new OutputDialog(active?.Film??movie,active?.Options??CurrentOutput,active?.Scope??scope,
            ExportDirectory,SafeName(ProjectName),audio,active){Owner=this};
        dialog.OptionsChanged+=v=>{if(v!=CurrentOutput)Apply(movie with{Output=v},position,"已更新项目导出规格。");};
        dialog.Requested+=(output,destination,replace)=>
        {
            var job=new Delivery(dialog.Source,output,dialog.Scope,destination);
            delivery=job;
            job.Changed+=()=>DeliverText.Text=job.Status.Fraction.ToString("P0");
            job.Finished+=()=>
            {
                DeliverText.Text="导出";
                if(job.Result is {} result)
                {
                    if(Interactive&&Prefs.ExportChime)ExportTone.Play();
                    Notify($"导出完成   ·   {result.Duration:0.00} 秒   ·   {result.Encoder}    {Path.GetFileName(job.Path)}",job.Path);
                }
                else if(job.Error is OperationCanceledException)Notify("已停止导出。");
                else if(job.Error!=null)Notify("导出失败    "+job.Error.Message);
                if(delivery==job)delivery=null;
                HoldPreviews();
            };
            job.Begin(preparation,replace);HoldPreviews();
            dialog.Connect(job);
        };
        Workspace.Opacity=.65;
        try{dialog.ShowDialog();}
        finally{Workspace.Opacity=1;}
    }
    private void OutputPrefs(object sender,RoutedEventArgs e)=>OutputPreferences();
    internal FlyCard? OutputPreferences()
    {
        if(movie==null)return null;
        Pause();
        var film=movie;
        var card=MenuAt(ExportPrefs,354);
        var draft=CurrentOutput;
        bool remember=false;
        var update=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(500)};
        TextBlock? line=null;
        Border? fill=null;
        void Status()
        {
            if(line==null||fill==null)return;
            bool cached=preparation.PreparedFor(film,draft);
            double progress=cached?1:preparation.Active&&draft==CurrentOutput?preparation.Progress:0;
            line.Text=film.Length<10?"不足 10 秒，按常规导出":cached?"应用后可直接保存成片":
                !Prefs.PrepareExport?"已关闭":film.HasHtml?"含 HTML 动效，按常规导出":
                preparation.Active&&draft==CurrentOutput?$"正在准备 {progress:P0}":"这组参数暂无缓存";
            fill.Width=progress*312;
        }
        void Layout()=>card.Page("",s=>
        {
            var factory=Sky.Button("套用默认",()=>{draft=Prefs.DefaultExport;remember=false;Layout();},"Tool");
            factory.FontSize=12;factory.Height=27;factory.IsEnabled=Prefs.DefaultExport!=draft;
            s.Children.Add(Sky.Pair(Sky.Label("导出偏好",16,"Ink",true),
                Sky.Row(factory,Sky.Icon("close","关闭导出偏好",card.Close,15,25).Paint("Hot").Space(8))));
            s.Children.Add(Sky.Rule(8));
            void Choose(ExportOptions v){draft=v;Layout();}
            foreach(var row in OutputDialog.Controls(draft,Choose))s.Children.Add(row);
            s.Children.Add(Sky.Rule(9));
            var cache=Sky.Button("缓存设置",()=>{card.Close();Settings(this,2);},"Bare");
            cache.FontSize=11.5;cache.Height=26;
            var title=Sky.Row(Sky.Label("后台预渲染",13,"Ink",true),cache.Space(12));
            s.Children.Add(Sky.Pair(title,Sky.Toggle(Prefs.PrepareExport,b=>{ChangePreparation(b);Status();},"后台预渲染")));
            line=Sky.Label("",11.5,"Muted");
            s.Children.Add(Sky.Pair(line,Sky.Label("所有项目共用",11,"Muted"),23));
            var strip=new System.Windows.Controls.Primitives.UniformGrid{Rows=1,Columns=7};
            for(int n=0;n<7;n++)
            {
                var pos=film.Locate(film.Length*((n+.5)/7));
                var clip=film.Scenes[pos.Index];
                strip.Children.Add(new Image{Source=Rail.Poster(clip.Source.Video.Path,pos.Source),
                    Stretch=Stretch.UniformToFill,Margin=new Thickness(.5,0,.5,0)});
            }
            fill=new Border{Height=4,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Bottom}.Paint("Accent");
            s.Children.Add(new Grid{Height=40,ClipToBounds=true,Children={strip,fill}}.Paint("Well").Space(0,5));
            Status();
            s.Children.Add(Sky.Rule(11));
            var confirm=Sky.Button(draft==CurrentOutput?"完成":"应用",()=>
            {
                card.Close();
                if(remember){Prefs.DefaultExport=draft;Prefs.Save();}
                if(CurrentOutput!=draft)Apply(movie with {Output=draft},position,"已应用导出偏好。");
            },"Primary");
            FrameworkElement toggle=draft==Prefs.DefaultExport?Sky.Label("已是新项目默认",12,"Muted"):
                Sky.Row(Sky.Toggle(remember,b=>remember=b,"设为新项目默认"),Sky.Label("设为新项目默认",12,"Ink").Space(8));
            s.Children.Add(Sky.Pair(toggle,confirm));
        });
        Layout();
        card.Closed+=(_,_)=>update.Stop();
        update.Tick+=(_,_)=>Status();
        card.Present();update.Start();
        return card;
    }
}
