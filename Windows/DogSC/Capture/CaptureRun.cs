using System.Drawing;

namespace DogSC.Windows;

/// <summary>Null disables an input. An empty endpoint ID selects the Windows default.</summary>
internal sealed record CaptureRequest(CaptureTarget Target, int Fps, bool TrackClicks, EncoderKind Encoder,
    string? SystemId = null, string? MicrophoneId = null, string? CameraName = null, FormatKind Codec = FormatKind.H264,
    bool DeviceAudio=false,bool ApplicationOnly=false, int PipHeight=0, double PipBeauty=0, bool ShowCamera=false)
{
    public CaptureTarget? CameraInput=>string.IsNullOrWhiteSpace(CameraName)||CameraName==Target.Camera?null:
        new(default,Camera:CameraName,CameraHeight:PipHeight);
}

/// <summary>One uninterrupted take. Pausing closes all physical inputs and resuming creates a new take.</summary>
internal sealed class CaptureRun : IAsyncDisposable
{
    private readonly MediaTools tools;
    private readonly TakeFiles files;
    private readonly CaptureRequest request;
    private readonly List<Marker> markers = [];
    private ScreenRecording? video;
    private ScreenRecording? camera;
    internal CameraTap? CameraMonitor {get;private set;}
    private EndpointCapture? system, mic;
    private TakeClocks? clocks;
    private bool fallback;
    private Task<RecordedTake>? ended;
    private readonly object sync = new();

    public string Engine { get; private set; } = "";
    public TimeSpan Elapsed => video?.Elapsed ?? TimeSpan.Zero;
    public HintState HintState=>video?.HintState??HintState.Off;
    public float SystemLevel => system?.Peak ?? 0;
    public float MicrophoneLevel => mic?.Peak ?? 0;
    public bool Interrupted => video?.HasExited == true || camera?.HasExited == true ||
        mic?.Ended == true || system?.Ended == true || WindowChanged;
    private bool WindowChanged => request.Target.IsWindow && request.Target.CurrentBounds().Size != request.Target.Bounds.Size;
    public string RecoveryFolder => files.Folder;

    private CaptureRun(CaptureRequest request, TakeFiles files, MediaTools tools)
        => (this.request, this.files, this.tools) = (request, files, tools);

    public static async Task<VideoEncoding> ProbeAsync(CaptureRequest request, MediaTools tools, CancellationToken ct)
    {
        var size = request.Target.OutputSize();
        if (size.Width < 2 || size.Height < 2) throw new InvalidOperationException("请重新选择录制目标。");
        return await VideoEncoding.SelectAsync(tools, request.Encoder, request.Codec, size.Width, size.Height,
            request.Fps, true, ct).ConfigureAwait(false);
    }

    public static async Task<CaptureRun> StartAsync(CaptureRequest settings, TakeFiles files, MediaTools tools,
        VideoEncoding profile, CancellationToken ct)
    {
        var run = new CaptureRun(settings, files, tools);
        files.Mov = profile.Format == FormatKind.ProRes;
        if (File.Exists(files.RawVideo) || File.Exists(files.Original) || File.Exists(files.ResumeFile))
            throw new IOException("录制名称已存在，请另存新录制。");
        try
        {
            if (settings.CameraInput is {} source)
            {
                if(settings.ShowCamera)run.CameraMonitor=new();
                run.camera = await ScreenRecording.OpenAsync(tools.FFmpeg, files.RawCamera, 30,
                    source,false,new(EncoderKind.Software,FormatKind.H264),ct,run.CameraMonitor,settings.PipBeauty)
                    .ConfigureAwait(false);
            }
            else if(settings.ShowCamera&&settings.Target.IsCamera&&!settings.DeviceAudio)
                run.CameraMonitor=new();
            if (settings.SystemId != null)
                run.system = await EndpointCapture.StartAsync(files.RawSystem, !settings.DeviceAudio, settings.SystemId, ct,
                    settings.ApplicationOnly?settings.Target.AudioProcess():0).ConfigureAwait(false);
            if (settings.MicrophoneId != null)
                run.mic = await EndpointCapture.StartAsync(files.RawMic, false, settings.MicrophoneId, ct).ConfigureAwait(false);

            if (run.WindowChanged) throw new InvalidOperationException("录制窗口已关闭、最小化或改变大小，请重新选择。");
            Task<ScreenRecording> StartScreen(VideoEncoding encoding) => ScreenRecording.OpenAsync(
                tools.FFmpeg, files.RawVideo, settings.Fps, settings.Target, settings.TrackClicks, encoding, ct,
                run.camera==null?run.CameraMonitor:null,settings.Target.Beauty);
            try { run.video = await StartScreen(profile).ConfigureAwait(false); }
            catch (Exception e) when ((e is IOException or TimeoutException) && profile.Engine != EncoderKind.Software)
            {
                // The driver may lose its encoder between the probe and the first frame.
                ct.ThrowIfCancellationRequested();
                if (File.Exists(files.RawVideo) && new FileInfo(files.RawVideo).Length > 0) throw;
                TakeFiles.TryDelete(files.RawVideo);
                profile = new(EncoderKind.Software, profile.Format);
                run.video = await StartScreen(profile).ConfigureAwait(false);
            }
            run.fallback = settings.Encoder is not (EncoderKind.Software or EncoderKind.Automatic) &&
                profile.Engine == EncoderKind.Software;
            run.Engine = profile.Name;
            double zero = run.video.Origin;
            run.clocks = new(run.system?.Origin - zero, run.mic?.Origin - zero, run.camera?.Origin - zero,
                settings.TrackClicks && !settings.Target.IsCamera, files.Mov);
            await files.JournalAsync(run.clocks).ConfigureAwait(false);
            return run;
        }
        catch
        {
            await run.DisposeAsync().ConfigureAwait(false);
            // An aborted setup has no take. Remove only its own pre-roll files.
            if (run.video == null)
            {
                if (run.camera != null) TakeFiles.TryDelete(files.RawCamera);
                if (run.mic != null) TakeFiles.TryDelete(files.RawMic);
                if (run.system != null) TakeFiles.TryDelete(files.RawSystem);
            }
            throw;
        }
    }

    public bool MicrophoneOn => mic is { Muted:false };
    public async Task ToggleMicrophoneAsync(string id,CancellationToken ct)
    {
        if (mic!=null){mic.Muted=!mic.Muted;return;}
        if (clocks==null || ended!=null || video==null)return;
        var input=await EndpointCapture.StartAsync(files.RawMic,false,id,ct);
        if(ended!=null){await input.DisposeAsync();return;}
        mic=input;
        clocks=clocks with {MicStart=input.Origin-video.Origin};
        await files.UpdateJournalAsync(clocks);
    }

    public int Mark()
    {
        markers.Add(new(Elapsed.TotalSeconds, $"标记 {markers.Count + 1}"));
        return markers.Count;
    }

    public Task<RecordedTake> StopAsync()
    {
        lock (sync) return ended ??= FinishAsync();
    }

    private async Task<RecordedTake> FinishAsync()
    {
        if (video == null || clocks == null) throw new InvalidOperationException("录制未开始。");
        var messages = new List<string>();
        if (fallback) messages.Add("指定的硬件编码器不可用，已使用 CPU 完成录制。");
        if (WindowChanged) messages.Add("窗口状态或尺寸改变，已停止录制。");
        // All stop signals must be delivered before awaiting any of the potentially slow encoders.
        var screenTask = video.StopAsync();
        Task[] stops = [screenTask, camera?.StopAsync() ?? Task.CompletedTask, system?.FinishAsync() ?? Task.CompletedTask,
            mic?.FinishAsync() ?? Task.CompletedTask];
        try { await Task.WhenAll(stops).ConfigureAwait(false); }
        catch
        {
            foreach (var task in stops.Where(t => t.IsFaulted)) messages.Add(task.Exception!.GetBaseException().Message);
        }
        if (mic is { HeardAudio: false }) messages.Add("麦克风没有检测到声音。请检查输入设备与系统静音设置。");
        RecordedTake take;
        try
        {
            take = await files.FinalizeAsync(tools, clocks, screenTask.IsCompletedSuccessfully ? screenTask.Result : [],
                markers, CancellationToken.None,track:video.Track).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            throw new IOException($"录制收尾失败。原始文件位于 {files.Folder}，可在“打开”中选择恢复记录。\n{ex.Message}", ex);
        }
        if (take.Warning != null) messages.Add(take.Warning);
        return take with { Warning = messages.Count == 0 ? null : string.Join("\n", messages) };
    }

    public async ValueTask DisposeAsync()
    {
        foreach (IAsyncDisposable? stream in new IAsyncDisposable?[] { video, camera, system, mic })
        {
            if (stream == null) continue;
            try { await stream.DisposeAsync().ConfigureAwait(false); }
            catch (Exception) { /* A busy input must never prevent the next one from closing. */ }
        }
    }
}
