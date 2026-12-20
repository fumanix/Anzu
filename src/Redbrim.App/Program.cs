using Flow.Launcher.Redbrim;

namespace Redbrim.App;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Desktop.SetCurrentProcessExplicitAppUserModelID("Anzu.Launcher");
        LauncherWindow? window = null;
        RedbrimApplication.RunSingle(host =>
        {
            var options = LocalStore.Load<Options>();
            options.ApplyTheme();
            window = new LauncherWindow(options);
            host.MainWindow = window;
            host.ShowLauncher = window.Wake;
            window.Start(args.Contains("--silent"));
        }, () => window?.Dispose());
    }
}
