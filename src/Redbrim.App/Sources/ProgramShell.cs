using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace Redbrim.App.Sources;

internal static class ProgramShell
{
    // Read the raw target only. Resolve can perform network searches and repair shortcuts.
    public static string? Target(string path)
    {
        var link = (IShellLinkW)new ShellLink();
        try
        {
            ((IPersistFile)link).Load(path, 0);
            var buffer = new StringBuilder(4096);
            link.GetArguments(buffer, buffer.Capacity);
            if (buffer.Length != 0) return null;
            const uint rawPath = 4;
            link.GetPath(buffer, buffer.Capacity, IntPtr.Zero, rawPath);
            return Environment.ExpandEnvironmentVariables(buffer.ToString());
        }
        finally { Marshal.ReleaseComObject(link); }
    }

    public static bool Activate(string appId)
    {
        var manager = (IApplicationActivationManager)new ApplicationActivationManager();
        try
        {
            // The shell checks the registered AUMID at dispatch and returns the activated PID.
            manager.ActivateApplication(appId, null, 0, out var processId);
            return processId != 0;
        }
        finally { Marshal.ReleaseComObject(manager); }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder buffer, int size, IntPtr data, uint flags);
        void GetIDList(out IntPtr list);
        void SetIDList(IntPtr list);
        void GetDescription(IntPtr buffer, int size);
        void SetDescription(IntPtr value);
        void GetWorkingDirectory(IntPtr buffer, int size);
        void SetWorkingDirectory(IntPtr value);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder buffer, int size);
    }

    [ComImport, Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")]
    private class ApplicationActivationManager { }

    [ComImport, Guid("2E941141-7F97-4756-BA1D-9DECDE894A3D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IApplicationActivationManager
    {
        void ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string appId,
            [MarshalAs(UnmanagedType.LPWStr)] string? arguments, uint options, out uint processId);
    }
}
