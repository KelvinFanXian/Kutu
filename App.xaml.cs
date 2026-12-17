using System.Windows;
using Kutu.Features.Updates;

namespace Kutu;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args is [UpdateInstaller.ApplyArgument, var target, var processId, ..] && e.Args.Length <= 4)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            try { UpdateInstaller.Apply(target, processId, e.Args.ElementAtOrDefault(3)); }
            catch (Exception ex) { MessageBox.Show($"更新未能完成：{ex.Message}", "Kutu", MessageBoxButton.OK, MessageBoxImage.Error); }
            Shutdown();
            return;
        }
        var resumeFolder = e.Args is [UpdateInstaller.ResumeFileShareArgument, var folder] ? folder : null;
        new MainWindow(resumeFolder).Show();
    }
}
