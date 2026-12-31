using System.Diagnostics;
using System.IO;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using static DogSC.Windows.Fixtures;

namespace DogSC.Windows;

/// Uses two dedicated low-level PCM generators. Only the first child is a capture target.
/// No ordinary desktop loopback or microphone is ever opened by this test.
internal static class ApplicationAudioTests
{
    internal static int Signal(int hz)
    {
        using var output=new WasapiOut(AudioClientShareMode.Shared,false,70);
        byte[] signal=new byte[4*48000*2];
        for(int n=0;n<signal.Length/4;n++)
        {
            short sample=(short)Math.Round(18*Math.Sin((2*Math.PI*hz*n)/48000));
            BitConverter.TryWriteBytes(signal.AsSpan(4*n,2),sample);
            BitConverter.TryWriteBytes(signal.AsSpan(4*n+2,2),sample);
        }
        using var stream=new RawSourceWaveStream(new MemoryStream(signal),new WaveFormat(48000,16,2));
        output.Init(stream);
        Console.WriteLine("ready");
        if(Console.ReadLine()!="start")return 1;
        output.Play();
        while(output.PlaybackState==PlaybackState.Playing)Thread.Sleep(40);
        return 0;
    }
    private static async Task<Process> Generator(int hz)
    {
        var info=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"Checks.exe"))
        {
            CreateNoWindow=true,UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true
        };
        info.ArgumentList.Add("--signal");info.ArgumentList.Add(hz.ToString());
        var proc=Process.Start(info)!;
        if(await proc.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10))!="ready")
            throw new IOException("signal generator could not start. "+await proc.StandardError.ReadToEndAsync());
        return proc;
    }
    private static double Amplitude(byte[] pcm,double hz)
    {
        int count=pcm.Length/4;
        double best=0;
        for(int start=0;start+4800<=count;start+=4800)
        {
            double x=0,y=0;
            for(int i=0;i<4800;i++)
            {
                double a=2*Math.PI*hz*i/48000;
                double sample=BitConverter.ToInt16(pcm,4*(start+i));
                x+=sample*Math.Cos(a);y+=sample*Math.Sin(a);
            }
            best=Math.Max(best,Math.Sqrt(x*x+y*y)/2400);
        }
        return best;
    }
    internal static async Task RunAsync(string root,string folder)
    {
        if(!ApplicationSound.Supported){Console.WriteLine("SKIP application audio before build 20348");return;}
        string path=Path.Combine(root,"selected.wav");
        using var player=await Generator(710);
        using var other=await Generator(1630);
        try
        {
            await using var input=await EndpointCapture.StartAsync(path,true,"",default,(uint)player.Id);
            await Task.WhenAll(player.StandardInput.WriteLineAsync("start"),other.StandardInput.WriteLineAsync("start"));
            await Task.WhenAll(player.WaitForExitAsync(),other.WaitForExitAsync()).WaitAsync(TimeSpan.FromSeconds(8));
            Check(player.ExitCode==0&&other.ExitCode==0,"two independent test sources");
            await Task.Delay(90);
            await input.FinishAsync();
            var decoded=await FF("-i",path,"-f","s16le","-ar","48000","-ac","2","pipe:1");
            double wanted=Amplitude(decoded,710),excluded=Amplitude(decoded,1630);
            Console.WriteLine($"Process loopback peak magnitude in PCM units: selected {wanted:F2}, unrelated {excluded:F2}.");
            Check(wanted>2&&excluded<1&&wanted>excluded*10,"target selection");
        }
        finally
        {
            player.StandardInput.Close();other.StandardInput.Close();
            if(!player.HasExited)player.Kill();if(!other.HasExited)other.Kill();
        }
        var editor=await UiChecks.OpenEditor();
        editor.Prefs.Mode=SourceMode.Window;editor.Prefs.ApplicationSound=true;editor.Prefs.SystemSound=true;
        editor.Prefs.Mic=editor.Prefs.Cam=false;
        var bar=editor.Island;
        bar.Left=bar.Top=-20000;bar.ShowActivated=false;bar.ShowInTaskbar=false;bar.Show();
        bar.Input(2);UiChecks.SaveLayout(bar.Panel!,Path.Combine(folder,"app-sound.png"),2);bar.Panel!.Close();
        var handle=new System.Windows.Interop.WindowInteropHelper(editor).Handle;
        var target=new CaptureTarget(default,handle,ProcessId:(uint)Environment.ProcessId);
        editor.UseWindow(target,"private test");
        var settings=editor.ReadInputs();
        Check(settings.ApplicationOnly&&settings.Target.AudioProcess()==Environment.ProcessId,"recording configuration");
        try{(target with{ProcessId=uint.MaxValue}).AudioProcess();throw new Exception("reused HWND accepted");}
        catch(InvalidOperationException){}
        bar.Hide();editor.Close();
        Console.WriteLine("PASS selected-window audio configuration, PID validation and application-only WASAPI sample");
    }
}
