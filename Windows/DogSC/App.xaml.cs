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
        if(e.Args is ["--export" or "--example",..])
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;
            try
            {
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
                else throw new ArgumentException("DogSC.Windows.exe --example <folder> | --export <file.dogscwin> <output.mp4|output.m4a>");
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
