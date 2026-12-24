using System;
using System.Windows;

namespace Ray.App.Internal.Hosting;

// Source-linked host for the four built-in providers. Never constructs legacy App,
// which would initialize the upstream stores, schedulers and plugin callbacks.
internal sealed class RayApplication : Application, ISingleInstanceApp
{
    public Action ShowLauncher { get; set; } = () => { };
    public void OnSecondAppStarted() => ShowLauncher();

    public static void RunSingle(Action<RayApplication> start, Action stop)
    {
        if (!SingleInstance<RayApplication>.InitializeAsFirstInstance()) return;
        try
        {
            var host = new RayApplication { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            host.Startup += (_,_) => start(host);
            host.Run();
        }
        finally
        {
            SingleInstance<RayApplication>.Cleanup();
            stop();
        }
    }
}
