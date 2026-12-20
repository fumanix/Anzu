using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Anzu.Plugins.SystemTools;

internal static class ProcessAccess
{
    private const uint QueryLimited = 0x1000, Terminate = 1, Synchronize = 0x100000, TokenQuery = 8;
    private const int TokenSessionId = 12, TokenElevation = 20;
    private static readonly string WindowsRoot = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "system", "registry", "smss", "csrss", "wininit", "winlogon", "services", "lsass",
        "lsaiso", "svchost", "dwm", "explorer", "sihost", "taskhostw", "fontdrvhost",
        "startmenuexperiencehost", "shellexperiencehost", "searchhost", "runtimebroker",
        "securityhealthservice", "msmpeng", "conhost", "dllhost", "taskmgr", "redbrim.app"
    };

    internal static bool AllowedPath(int pid, string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        return pid > 4 && pid != Environment.ProcessId && Path.IsPathFullyQualified(path)
            && !path.StartsWith(@"\\", StringComparison.Ordinal)
            && !path.StartsWith(WindowsRoot, StringComparison.OrdinalIgnoreCase)
            && !path.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)
            && !name.StartsWith("Anzu", StringComparison.OrdinalIgnoreCase)
            && !Reserved.Contains(name);
    }

    internal static bool Unavailable(Exception ex) => ex is Win32Exception or InvalidOperationException
        or ArgumentException or UnauthorizedAccessException or IOException or InvalidDataException
        or System.Security.SecurityException;

    internal static ProcessTarget? Inspect(int pid)
    {
        try
        {
            using var handle = OpenProcess(QueryLimited, false, pid);
            return Read(handle, pid);
        }
        catch (Exception ex) when (Unavailable(ex)) { return null; }
    }

    private static ProcessTarget? Read(SafeProcessHandle handle, int pid)
    {
        int length = 32768;
        if (handle.IsInvalid || !IsProcessCritical(handle, out var critical) || critical ||
            !GetProcessTimes(handle, out long created, out _, out _, out _) ||
            !GetExitCodeProcess(handle, out var code) || code != 259) return null;
        var buffer = new StringBuilder(length);
        if (!QueryFullProcessImageNameW(handle, 0, buffer, ref length)) return null;
        var path = buffer.ToString();
        if (!AllowedPath(pid, path) || !OpenProcessToken(handle, TokenQuery, out var token)) return null;
        using (token)
        using (var current = WindowsIdentity.GetCurrent(TokenAccessLevels.Query))
        {
            if (!GetTokenInformation(token, TokenElevation, out int elevated, 4, out _) || elevated != 0 ||
                !GetTokenInformation(token, TokenSessionId, out int session, 4, out _) || session <= 0 ||
                !GetTokenInformation(current.AccessToken, TokenSessionId, out int ours, 4, out _) ||
                ours != session) return null;
            using var owner = new WindowsIdentity(token.DangerousGetHandle());
            if (owner.User == null || owner.User != current.User || owner.IsSystem) return null;
        }
        return new(pid, created, path);
    }

    internal static Task<PluginResult> Execute(ProcessTarget[] targets, LocalEndpoint? endpoint,
        bool force, CancellationToken token) => Task.Run(() =>
    {
        var handles = new List<SafeProcessHandle>();
        int sent = 0;
        PluginResult Changed() => new([], $"目标已变化或无法访问，已停止操作（已发送 {sent} 个请求）");
        try
        {
            // Keep each original process object open through the entire operation.
            foreach (var target in targets)
            {
                token.ThrowIfCancellationRequested();
                var handle = OpenProcess(QueryLimited | Synchronize | (force ? Terminate : 0), false, target.Pid);
                handles.Add(handle);
                if (Read(handle, target.Pid) != target) return Changed();
            }
            if (endpoint != null && !PortTable.Lookup(endpoint.Port, token).Contains(endpoint)) return Changed();
            for (int i = 0; i < targets.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var target = targets[i];
                if (Read(handles[i], target.Pid) != target) return Changed();
                if (force)
                {
                    if (!TerminateProcess(handles[i], 1)) return Changed();
                    sent++;
                }
                else
                {
                    using var process = Process.GetProcessById(target.Pid);
                    if (process.CloseMainWindow()) sent++;
                }
            }
            if (sent == 0) return new([], "没有可正常关闭的窗口。可刷新结果后按 Ctrl + K 查看其他操作。");
            // Use the retained handles, never a fresh lookup by PID. Bound the whole wait, not each process.
            var until = Environment.TickCount64 + 800;
            int exited = 0;
            foreach (var handle in handles)
            {
                token.ThrowIfCancellationRequested();
                if (WaitForSingleObject(handle, (uint)Math.Max(0,until-Environment.TickCount64)) == 0) exited++;
            }
            return new PluginResult([], exited == targets.Length ? $"已退出 {exited} 个进程" :
                $"已发送 {sent} 个{(force ? "强制结束" : "关闭")}请求，{exited} 个进程已退出。请刷新查看。");
        }
        catch (Exception ex) when (Unavailable(ex)) { return Changed(); }
        finally
        {
            foreach (var handle in handles) handle.Dispose();
        }
    }, token);

    [DllImport("kernel32.dll")]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")]
    private static extern bool IsProcessCritical(SafeProcessHandle process, out bool critical);
    [DllImport("kernel32.dll")]
    private static extern bool GetProcessTimes(SafeProcessHandle process, out long created,
        out long exited, out long kernel, out long user);
    [DllImport("kernel32.dll")]
    private static extern bool GetExitCodeProcess(SafeProcessHandle process, out uint code);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool QueryFullProcessImageNameW(SafeProcessHandle process, uint flags,
        StringBuilder name, ref int length);
    [DllImport("advapi32.dll")]
    private static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);
    [DllImport("advapi32.dll")]
    private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int type,
        out int value, int size, out int returned);
    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(SafeProcessHandle handle, uint milliseconds);
    [DllImport("kernel32.dll")]
    private static extern bool TerminateProcess(SafeProcessHandle process, uint code);
}
