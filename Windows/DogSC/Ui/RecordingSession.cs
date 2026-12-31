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

    private TaskCompletionSource? skipDelay;
    private bool retryTake,discardTake,micBusy;
    private uint previousSleepState;
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);
    private void RecordingActivity(bool recording)
    {
        Dispatcher.VerifyAccess();
        if(recording&&previousSleepState==0)previousSleepState=SetThreadExecutionState(0x80000001);
        else if(!recording&&previousSleepState!=0)
        {
            SetThreadExecutionState(previousSleepState|0x80000000);
            previousSleepState=0;
        }
    }
    internal bool TestIsland {get;set;}
    internal bool TestReview {get;set;}
    internal void CancelStart()=>operation?.Cancel();
    internal void SkipCountdown()=>skipDelay?.TrySetResult();
    internal void TogglePause()=>PauseCapture(this,new());
    internal void FinishCapture()=>StopCapture(this,new());
    internal void AddLiveMark()=>MarkCapture(this,new());
    internal void RequestDiscard(bool retry)
    {
        if(phase is not (Phase.Paused or Phase.Recording))return;
        discardTake=true;retryTake=retry;
        FinishCapture();
    }
    internal async void LiveMicrophone()
    {
        if(run==null || micBusy || !IsCapturing)return;
        micBusy=true;
        try
        {
            var current=run;
            await current.ToggleMicrophoneAsync(Prefs.MicId,lifetime.Token);
            if(run==current && liveRequest!=null)liveRequest=liveRequest with{MicrophoneId=current.MicrophoneOn?Prefs.MicId:null};
        }
        catch(Exception ex){Problem(ex);}
        finally{micBusy=false;}
    }
    internal void RecordSelected()=>StartCapture(this,new());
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
                ReleaseShortcut();if(Interactive && studio==null)ShowRecorder();return;
            }
            retryTake=discardTake=false;
            string name=bar?.ProjectName?.Trim().TrimEnd('.')??"";
            if(name.IndexOfAny(Path.GetInvalidFileNameChars())>=0 || name.Length>100)
                throw new IOException("项目名含有 Windows 不可用的字符或超过 100 个字。");
            if(name.Length==0) name=$"DogSC-{DateTime.Now:yyyyMMdd-HHmmss}";
            sessionFolder=Path.Combine(folder,name);
            for(int i=2;Directory.Exists(sessionFolder)||File.Exists(sessionFolder);i++)
                sessionFolder=Path.Combine(folder,name+" "+i);
            sessionProject=Path.Combine(sessionFolder,Path.GetFileName(sessionFolder)+ProjectFile.Extension);
            if(FreeSpaceLow())throw new IOException("当前磁盘可用空间不足 256 MB，请更换保存位置。");
            restore=WindowState;
            sessionTakes.Clear();partNumber=0;beforePause=TimeSpan.Zero;interruption=null;
            liveRequest=config;
            if(Interactive||TestIsland)
            {
                if(!Island.Protect() && !config.Target.IsWindow && !config.Target.IsCamera)
                    throw new InvalidOperationException("系统无法从录屏中排除控制条，请切换到窗口模式或检查系统版本。");
                Island.Prepare("正在准备…");
            }
            await BeginTakeAsync(true);
        }
        catch(Exception ex)
        {
            ReleaseShortcut();
            liveRequest=null;
            SetBusy(Phase.Idle);
            if(Interactive && studio==null)ShowRecorder();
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
                if(Prefs.Countdown>0)
                {
                    skipDelay=new(TaskCreationOptions.RunContinuationsAsynchronously);
                    var start=Environment.TickCount64;
                    for(int i=Prefs.Countdown;i>=1 && !skipDelay.Task.IsCompleted;i--)
                    {
                        Activity.Text=$"即将录制    {i}";
                        bar?.Prepare($"{i} 秒后开始录制");
                        var next=(Prefs.Countdown-i+1)*1000-(int)(Environment.TickCount64-start);
                        await Task.WhenAny(skipDelay.Task,Task.Delay(Math.Max(0,next),cancel.Token));
                        cancel.Token.ThrowIfCancellationRequested();
                    }
                    skipDelay=null;
                }
                if(bar!=null)await bar.ReleaseMonitor();
                if(studio!=null)await studio.ReleaseForRecordingAsync();
            }
            cancel.Token.ThrowIfCancellationRequested();
            if(displayChanged)throw new OperationCanceledException();
            if(first && Directory.Exists(sessionFolder))throw new IOException("同名项目已在其他窗口创建，请重试。");
            Directory.CreateDirectory(sessionFolder);
            Activity.Text="正在启动设备";
            if(IsVisible)WindowState=WindowState.Minimized;
            if(first)bar?.Prepare("正在启动设备…");
            await Task.Delay(first?280:120,cancel.Token);
            run=await CaptureRun.StartAsync(liveRequest,new TakeFiles(sessionFolder,++partNumber),Tools,liveCodec,cancel.Token);
            operation=null;
            TaskbarItemInfo=new(){ProgressState=TaskbarItemProgressState.Error,ProgressValue=1};
            RecordingActivity(true);
            SetBusy(Phase.Recording,"正在录制",SessionHelp);
            if(Interactive||TestIsland)
            {
                Island.ShowLive(run.MicrophoneOn);
                Island.Watch(run.CameraMonitor);
                studio?.Close();
            }
            Notify("正在录制。"+SessionHelp);
            if(closeRequested || displayChanged || cancel.IsCancellationRequested)await EndCaptureAsync(false);
        }
        catch(Exception ex)
        {
            operation=null;
            skipDelay=null;
            RecordingActivity(false);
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
                ReleaseShortcut();bar?.Retreat();liveRequest=null;
                TaskbarItemInfo=null;WindowState=restore;
                SetBusy(Phase.Idle);
                if(studio!=null)studio.ResumePreview();
                else if(Interactive&&!closeRequested)ShowRecorder();
                if(ex is OperationCanceledException)Notify("录制已取消。");
                else Problem(ex);
            }
        }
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
        bar?.MarkAdded(count);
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
        RecordingActivity(false);
        SetBusy(Phase.Saving,pause?"暂停并保存这一段":"保存原片与工程","正在对齐分轨，原片无需重新编码。");
        bar?.Display(beforePause+(run?.Elapsed??TimeSpan.Zero),run,false,true);
        bar?.Watch(null);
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
                if(!Prefs.Recordings.Contains(sessionProject,StringComparer.OrdinalIgnoreCase))
                {
                    Prefs.Recordings.Insert(0,sessionProject);
                    if(Prefs.Recordings.Count>512)Prefs.Recordings.RemoveRange(512,Prefs.Recordings.Count-512);
                    Prefs.Save();
                }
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
        ReleaseShortcut();bar?.Retreat();TaskbarItemInfo=null;
        if(IsVisible)WindowState=restore;
        try
        {
            if(sessionTakes.Count>0)
            {
                var recorded=SessionMovie();
                if(File.Exists(sessionProject))Prefs.Remember(sessionProject);
                if(discardTake && problem==null && File.Exists(sessionProject))
                {
                    SendRecordingToTrash(sessionProject,recorded);
                    Prefs.Recents.Remove(sessionProject);Prefs.Save();
                }
                else if(!closeRequested && problem==null && (Interactive||TestReview) && (!Prefs.OpenEditor || movie!=null))
                    ShowReview(recorded,sessionProject);
                else if(!closeRequested)
                {
                    LoadMovie(recorded,problem==null?sessionProject:null);
                    if(problem!=null)saved=null;
                }
                string report=$"已录制 {recorded.Length:0.00} 秒，共 {sessionTakes.Count} 段。"+
                    (recorded.HasAudio?"已保存原片和独立音轨。":"已保存无声原片。");
                var notes=sessionTakes.Select(t=>t.Warning).Prepend(interruption).Where(n=>!string.IsNullOrWhiteSpace(n)).Distinct();
                string warning=string.Join("\n",notes);
                Notify(warning.Length>0?report+"  "+warning:report,sessionTakes[0].Media.Video.Path);
                if(warning.Length!=0 && !closeRequested && Application.Current is App)
                    MessageBox.Show(ActiveOwner,warning,"录制提示",MessageBoxButton.OK,MessageBoxImage.Information);
            }
            if(problem!=null)Problem(problem);
        }
        catch(Exception ex){Problem(ex);}
        finally
        {
            liveRequest=null;
            sessionTakes.Clear();
            SetBusy(Phase.Idle);
            if(Interactive&&!closeRequested && review==null && (movie==null||discardTake||problem!=null))
            {
                ShowRecorder();
                if(retryTake && problem==null)_ = Dispatcher.InvokeAsync(SelectAndRecord);
            }
        }
    }

    private Movie SessionMovie()
    {
        var film=NewFilm(new(sessionTakes.Select(t=>Scene.Full(t.Media,t.Markers)).ToArray(),new(),new()));
        bool enabled=Prefs.CollectPointer&&liveRequest?.TrackClicks!=false;
        var pip=film.View.Pip;
        if(liveRequest?.CameraInput!=null&&Prefs.Beauty)pip=pip with{Beauty=Prefs.BeautyStrength};
        return film.WithRecordingSources() with {View=film.View with {Zoom=enabled?film.View.Zoom:1,Mirror=Prefs.Mirror,Pip=pip,
            ClickRings=enabled&&Prefs.ShowPointer&&film.View.ClickRings,
            Pointer=film.View.Pointer with {Visible=enabled&&Prefs.ShowPointer}}};
    }

    internal ReviewWindow? LastReview=>review;
    private void ShowReview(Movie result,string file)
    {
        review=new ReviewWindow(result,file,async (action,seek)=>
        {
            if(review==null || !Idle)return;
            if(action==ReviewAction.Edit && Dirty && !await SaveAsync(false))return;
            review.Finish();review=null;
            try
            {
                if(action==ReviewAction.Trash)
                {
                    SendRecordingToTrash(file,result);
                    Prefs.Recents.Remove(file);Prefs.Save();
                }
                if(action==ReviewAction.Edit)
                {
                    LoadMovie(result,file);
                    Seek(seek,true);
                }
                else if(action==ReviewAction.Append && movie!=null)
                {
                    Apply(movie.Append(result.Scenes) with{Sources=[..movie.RecordingSources(),..result.RecordingSources()]},movie.Length,"已接到片尾。");Activate();
                }
                else if(Interactive)
                {
                    ShowRecorder();
                    if(action==ReviewAction.Again)_ = Dispatcher.InvokeAsync(SelectAndRecord);
                }
            }
            catch(Exception ex){Problem(ex);if(Interactive)ShowRecorder();}
        },movie!=null);
        if(!Interactive){review.WindowStartupLocation=WindowStartupLocation.Manual;review.Left=review.Top=-20000;review.ShowActivated=false;}
        review.Show();
    }

    private static void SendToTrash(string path)
    {
        if(Directory.Exists(path))
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(path,Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        else if(File.Exists(path))
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path,Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
    }
}
