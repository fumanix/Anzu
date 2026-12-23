using Flow.Launcher.Anzu;
using System.Diagnostics;
using System.IO;

namespace Anzu.App;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // The launcher's single-instance mutex is session-specific. Setup and
        // Uninstall also need a stable signal while the app or updater is alive.
        using var running=MarkRunning();
        if (args.FirstOrDefault()==UpdateInstaller.Mode)
        {
            Environment.ExitCode=UpdateInstaller.Apply(args);
            return;
        }
        Desktop.SetCurrentProcessExplicitAppUserModelID("Anzu.Launcher");
        LauncherWindow? window = null;
        AnzuApplication.RunSingle(host =>
        {
            var options = LocalStore.Load<Options>();
            options.ApplyTheme();
            window = new LauncherWindow(options);
            host.MainWindow = window;
            host.ShowLauncher = window.Wake;
            window.Start(args.Contains("--silent"));
        }, () => window?.Dispose());
        if (window?.RestartAfterUpdate==true)
        {
            // The original process has released its tray, hotkey and single-instance mutex.
            // Relaunch with this user's token, never from the elevated worker.
            try
            {
                using var restart=Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"Anzu.exe"))
                    { UseShellExecute=false,WorkingDirectory=AppContext.BaseDirectory });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
            {
                System.Windows.MessageBox.Show("更新已安装，请从开始菜单重新打开 Anzu。","Anzu");
            }
        }
    }

    private static Mutex? MarkRunning()
    {
        try { return new Mutex(false,@"Global\Anzu.Desktop.Running"); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
        {
            // Another session may own the signal. Do not prevent normal startup.
            return null;
        }
    }
}
