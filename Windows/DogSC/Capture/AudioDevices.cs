using NAudio.CoreAudioApi;
using NAudio.Wave;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DogSC.Windows;

internal sealed record DeviceChoice(string Id, string Name)
{
    public override string ToString() => Name;
}

internal static class AudioDevices
{
    // Enumeration never starts an audio client. An empty ID means the current Windows default.
    public static IReadOnlyList<DeviceChoice> List(bool system)
    {
        var flow = system ? DataFlow.Render : DataFlow.Capture;
        var options = new List<DeviceChoice> { new("", system ? "默认播放设备" : "默认录音设备") };
        using var devices = new MMDeviceEnumerator();
        if (devices.HasDefaultAudioEndpoint(flow, Role.Multimedia))
        {
            using var current = devices.GetDefaultAudioEndpoint(flow, Role.Multimedia);
            options[0] = new("", "默认 · " + current.FriendlyName);
        }
        foreach (var device in devices.EnumerateAudioEndPoints(flow, DeviceState.Active))
        {
            using (device) options.Add(new(device.ID, device.FriendlyName));
        }
        return options;
    }
}

internal static class MediaClock
{
    public static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
}

/// <summary>One WASAPI endpoint, one owning MTA thread, one timeline of PCM samples.</summary>
internal sealed class EndpointCapture : IAsyncDisposable
{
    private readonly CancellationTokenSource stop = new();
    private readonly TaskCompletionSource initialized = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Task completed;
    private float peak;
    private readonly NarrationMeter? meter;
    internal string DeviceId {get;private set;}="";
    public volatile bool Muted;
    private int disposed;
    public string Path { get; }
    public double Origin { get; private set; }
    public float Peak => Volatile.Read(ref peak);
    public bool Ended => completed.IsCompleted;
    public bool HeardAudio { get; private set; }
    public Exception? Failure => completed.Exception?.GetBaseException();

    private EndpointCapture(string path, bool system, string deviceId,uint process,NarrationMeter? meter)
    {
        this.meter=meter;
        Path = path;
        completed = Task.Factory.StartNew(() =>
        {
            try { ReadEndpoint(system, deviceId,process); }
            catch (Exception e)
            {
                var cause = process!=0?new IOException("无法录制所选窗口 App 的声音。请检查窗口和 Windows 版本。\n"+e.Message,e):
                    new IOException($"无法录制{(system ? "系统声音" : "麦克风")}。请检查所选设备、隐私权限和共享模式。\n{e.Message}", e);
                initialized.TrySetException(cause);
                throw cause;
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    public static async Task<EndpointCapture> StartAsync(string path, bool system, string deviceId, CancellationToken ct,uint process=0,NarrationMeter? meter=null)
    {
        ct.ThrowIfCancellationRequested();
        if(process!=0&&!system)throw new ArgumentException("应用声音只适用于窗口录制。");
        var endpoint = new EndpointCapture(path, system, deviceId,process,meter);
        try
        {
            await endpoint.initialized.Task.WaitAsync(TimeSpan.FromSeconds(12), ct).ConfigureAwait(false);
            return endpoint;
        }
        catch
        {
            endpoint.stop.Cancel();
            _ = endpoint.DisposeAsync();
            throw;
        }
    }

    private void ReadEndpoint(bool system, string id,uint process)
    {
        if(process!=0)
        {
            using var app=ApplicationSound.Open(process,stop.Token);
            Capture(app,new WaveFormat(48000,16,2),true,true);
            return;
        }
        var flow = system ? DataFlow.Render : DataFlow.Capture;
        using var devices = new MMDeviceEnumerator();
        using var device = string.IsNullOrEmpty(id) ? devices.GetDefaultAudioEndpoint(flow, Role.Multimedia) : devices.GetDevice(id);
        if (device.DataFlow != flow) throw new InvalidOperationException("设备类型已改变。");
        DeviceId=device.ID;
        using var client = device.AudioClient;
        Capture(client,client.MixFormat,system,false);
    }
    private void Capture(AudioClient client,WaveFormat format,bool system,bool application)
    {
        var pcm = format is WaveFormatExtensible ext ? ext.ToStandardWaveFormat() : format;
        bool floating = pcm.Encoding == WaveFormatEncoding.IeeeFloat;
        if ((!floating && pcm.Encoding != WaveFormatEncoding.Pcm) || (floating && pcm.BitsPerSample != 32))
            throw new NotSupportedException($"不支持的音频格式 {format}");
        var flags = system ? AudioClientStreamFlags.Loopback : AudioClientStreamFlags.None;
        using var wake=application?new AutoResetEvent(false):null;
        if(application)flags|=AudioClientStreamFlags.EventCallback|AudioClientStreamFlags.AutoConvertPcm;
        client.Initialize(AudioClientShareMode.Shared, flags, application?0:2_000_000, 0, format, Guid.Empty);
        if(wake!=null)client.SetEventHandle(wake.SafeWaitHandle.DangerousGetHandle());
        var packets = client.AudioCaptureClient;
        var bytes = new byte[checked(client.BufferSize * format.BlockAlign)];
        using var target = new PcmTimeline(Path, format.SampleRate, format.Channels, format.BitsPerSample, floating, !system,meter);
        if (stop.IsCancellationRequested) return;
        Origin = MediaClock.Now;
        client.Start();
        initialized.TrySetResult();
        try
        {
            while (!stop.IsCancellationRequested)
            {
                while (!stop.IsCancellationRequested && packets.GetNextPacketSize() > 0)
                {
                    nint address = packets.GetBuffer(out var frames, out var status, out _, out long qpc);
                    if (frames == 0) break;
                    bool silent = (status & AudioClientBufferFlags.Silent) != 0;
                    int count = checked(frames * format.BlockAlign);
                    try
                    {
                        if (!silent) Marshal.Copy(address, bytes, 0, count);
                    }
                    finally { packets.ReleaseBuffer(frames); }
                    // WASAPI supplies the first sample's QPC timestamp in 100 ns units, even when
                    // Stopwatch.Frequency isn't 10 MHz. Some virtual drivers report invalid timestamps.
                    double now = MediaClock.Now;
                    double timestamp = qpc / 10_000_000d;
                    if ((status & AudioClientBufferFlags.TimestampError) != 0 ||
                        timestamp < now - 0.8 || timestamp > now + 0.2)
                        timestamp = now - frames / (double)format.SampleRate;
                    var level = target.Push(bytes.AsSpan(0, count), timestamp - Origin, silent || Muted);
                    if (level > 0.0003f) HeardAudio = true;
                    Volatile.Write(ref peak, Math.Max(level, peak * 0.90f));
                }
                // Loopback can deliver no packets at all during silence. Don't collapse the gap.
                target.Advance(MediaClock.Now - Origin - .25);
                Volatile.Write(ref peak, peak * 0.97f);
                if(wake!=null)wake.WaitOne(25);else stop.Token.WaitHandle.WaitOne(6);
            }
        }
        finally
        {
            try { client.Stop(); }
            finally { target.Advance(MediaClock.Now - Origin); }
        }
    }

    public async Task FinishAsync()
    {
        if (!completed.IsCompleted) stop.Cancel();
        await completed.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        try { await FinishAsync().ConfigureAwait(false); }
        catch (Exception) { /* The session reports failures from FinishAsync. */ }
        finally { if (completed.IsCompleted) stop.Dispose(); }
    }
}
