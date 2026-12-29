using System.Windows;

namespace DogSC.Windows;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var studio=new MainWindow();
        MainWindow=studio;
        studio.StartShell(e.Args);
    }
}
