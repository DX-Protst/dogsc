using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wasapi.CoreAudioApi.Interfaces;

namespace DogSC.Windows;

/// <summary>Windows application loopback, INCLUDE_TARGET_PROCESS_TREE only.
/// The activation parameters are those of audioclientactivationparams.h, not an endpoint id.</summary>
internal static class ApplicationSound
{
    internal static bool Supported=>OperatingSystem.IsWindowsVersionAtLeast(10,0,20348);
    private const string Device=@"VAD\Process_Loopback";
    [StructLayout(LayoutKind.Sequential)]
    private struct Activation
    {
        public uint Type;
        public uint ProcessId;
        public uint Mode;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Blob
    {
        public uint Length;
        public nint Address;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Variant
    {
        public ushort Type,Reserved1,Reserved2,Reserved3;
        public Blob Data;
    }
    [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
    private sealed class Complete:IActivateAudioInterfaceCompletionHandler
    {
        internal readonly TaskCompletionSource<IAudioClient> Ready=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation)
        {
            try
            {
                operation.GetActivateResult(out int result,out object audio);
                Marshal.ThrowExceptionForHR(result);
                if(audio is not IAudioClient client)throw new IOException("未获得应用声音接口。");
                Ready.TrySetResult(client);
            }
            catch(Exception e){Ready.TrySetException(e);}
        }
    }
    [DllImport("Mmdevapi.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    private static extern int ActivateAudioInterfaceAsync(string path,ref Guid iid,ref Variant options,
        IActivateAudioInterfaceCompletionHandler callback,out IActivateAudioInterfaceAsyncOperation operation);

    // EndpointCapture runs this synchronously on its dedicated MTA thread.
    internal static AudioClient Open(uint process,CancellationToken token)
    {
        if(process==0)throw new InvalidOperationException("没有选定窗口所属进程。");
        if(!Supported)throw new PlatformNotSupportedException("应用声音需要 Windows 版本 20348 或更高。");
        var size=Marshal.SizeOf<Activation>();
        nint memory=Marshal.AllocCoTaskMem(size);
        var complete=new Complete();
        try
        {
            Marshal.StructureToPtr(new Activation{Type=1,ProcessId=process,Mode=0},memory,false);
            var prop=new Variant{Type=65,Data=new Blob{Length=(uint)size,Address=memory}};
            Guid iid=typeof(IAudioClient).GUID;
            token.ThrowIfCancellationRequested();
            Marshal.ThrowExceptionForHR(ActivateAudioInterfaceAsync(Device,ref iid,ref prop,complete,out var op));
            try
            {
                var client=complete.Ready.Task.WaitAsync(TimeSpan.FromSeconds(9),token).GetAwaiter().GetResult();
                return new AudioClient(client);
            }
            finally{GC.KeepAlive(op);GC.KeepAlive(complete);}
        }
        finally{Marshal.FreeCoTaskMem(memory);}
    }
}
