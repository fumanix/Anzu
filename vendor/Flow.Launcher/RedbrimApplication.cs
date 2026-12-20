using System;
using System.Windows;
using Flow.Launcher.Helper;

namespace Flow.Launcher.Redbrim;

// Source-linked host for the four built-in providers. Never constructs legacy App,
// which would initialize the upstream stores, schedulers and plugin callbacks.
internal sealed class RedbrimApplication : Application, ISingleInstanceApp
{
    public Action ShowLauncher { get; set; } = () => { };
    public void OnSecondAppStarted() => ShowLauncher();

    public static void RunSingle(Action<RedbrimApplication> start, Action stop)
    {
        if (!SingleInstance<RedbrimApplication>.InitializeAsFirstInstance()) return;
        try
        {
            var host = new RedbrimApplication { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            host.Startup += (_,_) => start(host);
            host.Run();
        }
        finally
        {
            SingleInstance<RedbrimApplication>.Cleanup();
            stop();
        }
    }
}
