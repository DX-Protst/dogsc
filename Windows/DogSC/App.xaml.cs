using System.Windows;

namespace DogSC.Windows;

public partial class App : Application
{
    protected override void OnExit(ExitEventArgs e)
    {
        MotionDocument.Close();
        base.OnExit(e);
    }
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if(e.Args is ["--mcp",var endpoint])
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;
            Shutdown(await AssistantBridge.Relay(endpoint));
            return;
        }
        if(e.Args is ["--export" or "--example" or "--transcribe",..])
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;
            try
            {
                // A GUI process can have redirected handles without an attached console.
                // Configure the streams themselves rather than changing a console code page.
                var utf8=new System.Text.UTF8Encoding(false);
                Console.SetOut(new StreamWriter(Console.OpenStandardOutput(),utf8){AutoFlush=true});
                Console.SetError(new StreamWriter(Console.OpenStandardError(),utf8){AutoFlush=true});
                var tools=MediaTools.Find();
                if(e.Args is ["--example",var root])
                    Console.WriteLine(await StudioExample.CreateAsync(Path.GetFullPath(root),tools,default));
                else if(e.Args is ["--export",var path,var target])
                {
                    var film=await ProjectFile.OpenAsync(Path.GetFullPath(path),tools);
                    var options=film.Output??new();
                    if(Path.GetExtension(target).Equals(".m4a",StringComparison.OrdinalIgnoreCase))
                        options=options with{Format=FormatKind.Audio};
                    await tools.RenderAsync(film,options,target,null,default);
                }
                else if(e.Args is ["--transcribe",var input,var output,..]&&e.Args.Length<=4)
                {
                    string source=Path.GetFullPath(input),srt=Path.GetFullPath(output);
                    if(!srt.EndsWith(".srt",StringComparison.OrdinalIgnoreCase)||File.Exists(srt))
                        throw new IOException("请选择尚不存在的 .srt 文件。");
                    Movie film;
                    if(source.EndsWith(ProjectFile.Extension,StringComparison.OrdinalIgnoreCase))
                        film=await ProjectFile.OpenAsync(source,tools);
                    else
                    {
                        ProjectFile.ValidateMedia(source,false);
                        film=Movie.From(new(await tools.ProbeAsync(source),[]));
                    }
                    var (transcript,_)=await tools.TranscribeAsync(film,MediaTools.BundledModel,
                        e.Args.Length==4?e.Args[3]:"auto",false,true,null,default);
                    if(transcript.Words.Length==0)throw new InvalidOperationException("未识别到口播。");
                    var cues=new SpeechCaptions(transcript,film).Automatic();
                    if(cues.Length==0)throw new InvalidOperationException("未生成可用字幕。");
                    await Subtitles.SaveAsync(srt,cues,replace:false);
                    Console.WriteLine($"{(transcript.WordTiming?"word":"segment")} timing, {transcript.Words.Length} units, {cues.Length} cues");
                }
                else throw new ArgumentException("DogSC.Windows.exe --example <folder> | --export <file.dogscwin> <output.mp4|output.m4a> | --transcribe <video|file.dogscwin> <output.srt> [auto|zh|en|ja]");
                Shutdown(0);
            }
            catch(Exception ex){Console.Error.WriteLine(ex.Message);Shutdown(1);}
            return;
        }
        var studio=new MainWindow();
        MainWindow=studio;
        if(!MediaTools.Available)new MediaSetup(true).ShowDialog();
        studio.StartShell(e.Args);
    }
}
