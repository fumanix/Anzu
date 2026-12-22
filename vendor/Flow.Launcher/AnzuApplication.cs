using System;
using System.Windows;
using Flow.Launcher.Helper;

namespace Flow.Launcher.Anzu;

// Source-linked host for the four built-in providers. Never constructs legacy App,
// which would initialize the upstream stores, schedulers and plugin callbacks.
internal sealed class AnzuApplication : Application, ISingleInstanceApp
{
    public Action ShowLauncher { get; set; } = () => { };
    public void OnSecondAppStarted() => ShowLauncher();

    public static void RunSingle(Action<AnzuApplication> start, Action stop)
    {
        if (!SingleInstance<AnzuApplication>.InitializeAsFirstInstance()) return;
        try
        {
            var host = new AnzuApplication { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            host.Startup += (_,_) => start(host);
            host.Run();
        }
        finally
        {
            SingleInstance<AnzuApplication>.Cleanup();
            stop();
        }
    }
}
