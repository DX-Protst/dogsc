using System.IO;
using System.Windows;
using System.Windows.Controls;
using static DogSC.Windows.UiChecks;
using static DogSC.Windows.Fixtures;

namespace DogSC.Windows;

internal static class EngineTests
{
    internal static async Task Dialog(string preview)
    {
        Sky.SetTheme(false);
        var menu=new MediaSetup(true){WindowStartupLocation=WindowStartupLocation.Manual,Left=-20000,Top=-20000,
            ShowActivated=false,ShowInTaskbar=false};
        menu.Show();
        await Task.Delay(50);
        Check(Named<Button>(menu,"选择 ZIP…").IsEnabled&&Named<Button>(menu,"下载并准备").IsEnabled,"media tools dialog");
        SaveLayout(menu,Path.Combine(preview,"engine.png"),2);
        Click(Named<Button>(menu,"稍后再说"));
        Check(!menu.IsVisible,"dismiss without networking");
    }

    internal static async Task Install(string root,string zip)
    {
        string folder=Path.Combine(root,"组件 录屏");
        string target=MediaEnginePackage.Target(folder);
        Check(MediaTools.Locate([target])==null,"test cannot use existing system tools");
        string invalid=Path.Combine(root,"incomplete.zip");
        using(var stream=File.Create(invalid))stream.SetLength(MediaEnginePackage.ArchiveLength);
        bool rejected=false;
        try{await MediaEnginePackage.PrepareAsync(invalid,folder,null,default);}
        catch(InvalidDataException){rejected=true;}
        Check(rejected&&!Directory.EnumerateFileSystemEntries(folder).Any(),"reject wrong digest before extracting");
        using var stop=new CancellationTokenSource();
        stop.Cancel();bool cancelled=false;
        try{await MediaEnginePackage.PrepareAsync(null,folder,null,stop.Token);}
        catch(OperationCanceledException){cancelled=true;}
        Check(cancelled&&!Directory.EnumerateFileSystemEntries(folder).Any(),"cancel before network");
        var progress=new Progress<RenderProgress>(value=>{
            if(value.Fraction>=.77)Console.WriteLine(value.Message);
        });
        await MediaEnginePackage.PrepareAsync(zip=="online"?null:zip,folder,progress,default);
        var tools=MediaTools.Locate([target]);
        Check(tools!=null&&Directory.GetFiles(target).Length==4&&File.Exists(Path.Combine(target,"LICENSE"))&&
            Directory.GetFileSystemEntries(folder).Length==1,"installed package and cleanup");
        string test=Path.Combine(root,"engine-test.mp4");
        await FF("-f","lavfi","-i","color=navy:r=30:d=1:s=192x108","-f","lavfi","-i","sine=f=440:d=1:r=48000",
            "-c:v","libx264","-c:a","aac",test);
        var movie=Movie.From(new(await tools!.ProbeAsync(test),[]));
        string output=Path.Combine(root,"engine-result.mp4");
        await tools.RenderAsync(movie,new(Encoder:EncoderKind.Software),output,null,default);
        var clip=await tools.ProbeAsync(output);
        Check(clip.Duration is >.96 and <1.04&&clip.HasAudio,"independent setup rendering");
        Check((await tools.MeasureSourceAsync(output,default)).Peak>.01,"installed executable");
        Console.WriteLine("PASS component "+(zip=="online"?"network":"offline")+" setup, checksum rejection, cancellation, cleanup, probe, export and decode");
    }
}
