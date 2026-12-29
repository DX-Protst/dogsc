using System.Windows;
using System.Windows.Shell;

namespace DogSC.Windows;

public partial class MainWindow
{
    internal bool IsCapturing=>phase==Phase.Recording;
    internal bool IsPaused=>phase==Phase.Paused;
    internal bool IsIdle=>Idle;
    internal string? ActiveProjectPath=>projectPath;
    private string StopText=>registered ? "Ctrl + Shift + F9 停止录制":"从任务栏恢复窗口，单击停止";
    private string SessionHelp=>string.Join("    ·    ",new[]{StopText, pauseKey?"Ctrl + Shift + F10 暂停或继续":null,
        markKey?"Ctrl + Alt + M 标记":null}.Where(s=>s!=null));

    private async void StartCapture(object sender,RoutedEventArgs e)
    {
        if(!Idle)return;
        Pause();
        try
        {
            var config=ReadInputs();
            _=Tools;
            if(!RegisterShortcut() && MessageBox.Show(this,
                "Ctrl + Shift + F9 已被占用。仍可使用悬浮条或从任务栏恢复 DogSC 停止录制。继续吗？","DogSC",
                MessageBoxButton.OKCancel,MessageBoxImage.Information)!=MessageBoxResult.OK)
            {
                ReleaseShortcut();return;
            }
            sessionFolder=Path.Combine(folder,$"DogSC-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..4]}");
            sessionProject=Path.Combine(sessionFolder,Path.GetFileName(sessionFolder)+ProjectFile.Extension);
            if(FreeSpaceLow())throw new IOException("当前磁盘可用空间不足 256 MB，请更换保存位置。");
            restore=WindowState;
            sessionTakes.Clear();partNumber=0;beforePause=TimeSpan.Zero;interruption=null;
            liveRequest=config;
            StopHint.Text=StopText;
            await BeginTakeAsync(true);
        }
        catch(Exception ex)
        {
            ReleaseShortcut();
            liveRequest=null;
            SetBusy(Phase.Idle);
            Problem(ex);
        }
    }

    private async Task BeginTakeAsync(bool first)
    {
        if(liveRequest==null)return;
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        operation=cancel;
        SetBusy(Phase.Preparing,"正在检查编码器",SessionHelp,true);
        try
        {
            if(first)
            {
                liveCodec=await CaptureRun.ProbeAsync(liveRequest,Tools,cancel.Token);
                if(CountdownOn.IsChecked==true)
                {
                    for(int i=3;i>=1;i--)
                    {
                        Activity.Text=$"即将录制    {i}";
                        await Task.Delay(1000,cancel.Token);
                    }
                }
            }
            cancel.Token.ThrowIfCancellationRequested();
            if(displayChanged)throw new OperationCanceledException();
            Directory.CreateDirectory(sessionFolder);
            Activity.Text="正在启动设备";
            WindowState=WindowState.Minimized;
            await Task.Delay(first?280:120,cancel.Token);
            run=await CaptureRun.StartAsync(liveRequest,new TakeFiles(sessionFolder,++partNumber),Tools,liveCodec,cancel.Token);
            operation=null;
            TaskbarItemInfo=new(){ProgressState=TaskbarItemProgressState.Error,ProgressValue=1};
            SetBusy(Phase.Recording,"正在录制",SessionHelp);
            OpenBar();
            Notify("正在录制。"+SessionHelp);
            if(closeRequested || displayChanged || cancel.IsCancellationRequested)await EndCaptureAsync(false);
        }
        catch(Exception ex)
        {
            operation=null;
            if(run!=null){await run.DisposeAsync();run=null;}
            if(!first && sessionTakes.Count>0)
            {
                SetBusy(Phase.Paused,"录制已暂停",SessionHelp);
                if(!closeRequested && !displayChanged)WindowState=restore;
                if(ex is not OperationCanceledException)Problem(ex);
                if(closeRequested || displayChanged) await EndCaptureAsync(false);
            }
            else
            {
                ReleaseShortcut();CloseBar();liveRequest=null;
                TaskbarItemInfo=null;WindowState=restore;
                SetBusy(Phase.Idle);
                if(ex is OperationCanceledException)Notify("录制已取消。");
                else Problem(ex);
            }
        }
    }

    private void OpenBar()
    {
        if(FloatCheck.IsChecked!=true || bar!=null)return;
        try
        {
            bar=new RecordingBar();
            bar.StopClicked+=()=>StopCapture(this,new());
            bar.PauseClicked+=()=>PauseCapture(this,new());
            bar.MarkClicked+=()=>MarkCapture(this,new());
            bar.Closed+=(_,_)=>bar=null;
            if(!bar.TryShow())CloseBar();
        }
        catch(Exception){CloseBar();}
    }

    private void CloseBar()
    {
        var old=bar;
        bar=null;
        old?.Close();
    }

    private async void PauseCapture(object sender,RoutedEventArgs e)
    {
        if(phase==Phase.Recording)await EndCaptureAsync(true);
        else if(phase==Phase.Paused)await BeginTakeAsync(false);
    }
    private async void StopCapture(object sender,RoutedEventArgs e)
    {
        if(phase is Phase.Recording or Phase.Paused)await EndCaptureAsync(false);
    }
    private void MarkCapture(object sender,RoutedEventArgs e)
    {
        if (phase!=Phase.Recording || run==null)return;
        int count=run.Mark();
        Notify($"已添加标记 {count}，停止后可在「剪辑」定位。");
        if(bar!=null)bar.Marker.Content=$"✓ {count}";
    }

    private bool FreeSpaceLow()
    {
        try
        {
            string? root=Path.GetPathRoot(sessionFolder);
            return root!=null && !root.StartsWith('\\') && new DriveInfo(root).AvailableFreeSpace<256L*1024*1024;
        }
        catch(IOException){return false;}
        catch(UnauthorizedAccessException){return false;}
    }

    private void RecordingTick()
    {
        bool paused=phase==Phase.Paused;
        bool timed=Environment.TickCount64>=nextDiskCheck;
        if(timed)nextDiskCheck=Environment.TickCount64+3000;
        if(!paused && run!=null && (run.Interrupted || (timed && FreeSpaceLow())))
        {
            interruption=run.Interrupted?"录制窗口或设备状态改变，已停止录制。":"磁盘剩余空间不足，已提前停止录制。";
            _=EndCaptureAsync(false);
            return;
        }
        TimeSpan elapsed=beforePause+(run?.Elapsed??TimeSpan.Zero);
        string time=elapsed.ToString(@"hh\:mm\:ss");
        string state=paused?"已暂停":"正在录制";
        bar?.Display(elapsed,run,paused,false);
        Activity.Text=$"{state}    {time}";
        Title=$"●  {time}  {state}    ·    {StopText}";
    }

    private async Task EndCaptureAsync(bool pause)
    {
        if(phase is not (Phase.Recording or Phase.Paused))return;
        SetBusy(Phase.Saving,pause?"暂停并保存这一段":"保存原片与工程","正在对齐分轨，原片无需重新编码。");
        bar?.Display(beforePause+(run?.Elapsed??TimeSpan.Zero),run,false,true);
        Exception? problem=null;
        if(run!=null)
        {
            var current=run;
            run=null;
            try
            {
                var take=await current.StopAsync();
                sessionTakes.Add(take);
                beforePause+=TimeSpan.FromSeconds(take.Media.Video.Duration);
                await ProjectFile.SaveAsync(SessionMovie(),sessionProject);
            }
            catch(Exception ex){problem=ex;pause=false;}
            finally{await current.DisposeAsync();}
        }
        if(pause && !closeRequested && !displayChanged && problem==null)
        {
            TaskbarItemInfo=new(){ProgressState=TaskbarItemProgressState.Paused,ProgressValue=1};
            SetBusy(Phase.Paused,"录制已暂停",SessionHelp);
            bar?.Display(beforePause,null,true,false);
            Notify("录制已暂停。设备已关闭，继续时将创建新片段。");
            return;
        }
        ReleaseShortcut();CloseBar();liveRequest=null;TaskbarItemInfo=null;
        WindowState=restore;
        if(!closeRequested)Activate();
        try
        {
            if(sessionTakes.Count>0)
            {
                var recorded=SessionMovie();
                if(movie==null)
                {
                    LoadMovie(recorded,problem==null?sessionProject:null);
                    if(problem!=null)saved=null;
                }
                else
                {
                    Apply(movie.Append(recorded.Scenes),movie.Length,"录制已接到片尾。");
                    EditTab.IsChecked=true;
                }
                string report=$"已录制 {recorded.Length:0.00} 秒，共 {sessionTakes.Count} 段。"+
                    (recorded.HasAudio?"已保存原片和独立音轨。":"已保存无声原片。");
                var notes=sessionTakes.Select(t=>t.Warning).Prepend(interruption).Where(n=>!string.IsNullOrWhiteSpace(n)).Distinct();
                string warning=string.Join("\n",notes);
                Notify(warning.Length>0?report+"  "+warning:report,sessionTakes[0].Media.Video.Path);
                if(warning.Length!=0 && !closeRequested && Application.Current is App)
                    MessageBox.Show(this,warning,"录制提示",MessageBoxButton.OK,MessageBoxImage.Information);
            }
            if(problem!=null)Problem(problem);
        }
        catch(Exception ex){Problem(ex);}
        finally
        {
            sessionTakes.Clear();StopHint.Text="Ctrl + Shift + F9  停止录制";
            SetBusy(Phase.Idle);
        }
    }

    private Movie SessionMovie() => new(sessionTakes.Select(t=>Scene.Full(t.Media,t.Markers)).ToArray(),
        new(Zoom:liveRequest?.TrackClicks==false?1:1.6),new());
}
