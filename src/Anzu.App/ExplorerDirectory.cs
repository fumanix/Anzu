using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Anzu.App;

internal static class ExplorerDirectory
{
    [DllImport("user32")] private static extern nint GetForegroundWindow();
    [DllImport("user32", CharSet=CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder name, int size);
    [DllImport("user32", CharSet=CharSet.Unicode)] private static extern nint FindWindowEx(nint parent, nint after, string type, string? title);
    [DllImport("user32")] private static extern bool IsWindowVisible(nint window);

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider
    {
        void QueryService(ref Guid service, ref Guid iid, out IShellBrowser browser);
    }

    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellBrowser
    {
        void GetWindow(out nint window); // First inherited IOleWindow method.
    }

    private static readonly Guid ShellWindows = new("9BA05972-F6A8-11CF-A442-00A0C90A8F39");

    // Only touch user32 before showing the launcher. Resolve on demand on a worker thread.
    internal static Func<string?>? CaptureResolver()
    {
        var window = GetForegroundWindow();
        var name = new StringBuilder(64);
        if (window == 0 || GetClassName(window, name, name.Capacity) == 0 ||
            name.ToString() is not ("CabinetWClass" or "ExploreWClass")) return null;
        var tab = ActiveTab(window);
        return tab.HasValue ? () => Resolve(window, tab.Value) : null;
    }

    // Older Explorer windows have no tab host. Require a unique visible host when present.
    private static nint? ActiveTab(nint window)
    {
        const string host = "ShellTabWindowClass";
        var first = FindWindowEx(window, 0, host, null);
        if (first == 0) return 0;
        nint? active = null;
        for (var child = first; child != 0; child = FindWindowEx(window, child, host, null))
        {
            if (!IsWindowVisible(child)) continue;
            if (active.HasValue) return null;
            active = child;
        }
        return active;
    }

    private static bool MatchesTab(object item, nint tab)
    {
        var id = typeof(IShellBrowser).GUID;
        ((IServiceProvider)item).QueryService(ref id, ref id, out var browser);
        try
        {
            browser.GetWindow(out var handle);
            return handle == tab;
        }
        finally { Marshal.ReleaseComObject(browser); }
    }

    private static string? Resolve(nint window, nint tab)
    {
        try
        {
            if (ActiveTab(window) != tab) return null;
            dynamic windows = Activator.CreateInstance(Type.GetTypeFromCLSID(ShellWindows, true)!)!;
            try
            {
                int count = windows.Count;
                string? url = null;
                for (int i = 0; i < count; i++)
                {
                    dynamic item = windows.Item(i);
                    if (item is null) continue;
                    try
                    {
                        if ((long)item.HWND != window.ToInt64() || (tab != 0 && !MatchesTab((object)item, tab))) continue;
                        if (url != null) return null;
                        url = item.LocationURL ?? "";
                        if (tab != 0) break;
                    }
                    finally { Marshal.ReleaseComObject(item); }
                }
                return ActiveTab(window) == tab ? LocalDirectory(url) : null;
            }
            finally { Marshal.ReleaseComObject(windows); }
        }
        catch (Exception) { return null; } // Shell automation may disconnect while enumerating.
    }

    internal static string? LocalDirectory(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !uri.IsFile || uri.IsUnc ||
            uri.Host.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0) return null;
        var path = uri.LocalPath;
        if (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\' ||
            path.AsSpan(2).Contains(':') || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return null;
        if (new DriveInfo(path[..3]).DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.Ram)) return null;
        return Directory.Exists(path) ? Path.TrimEndingDirectorySeparator(path) : null;
    }
}
