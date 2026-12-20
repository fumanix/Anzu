using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Interop;

namespace Redbrim.App.Sources;

internal sealed partial class FileSources
{
    private const int WmCopyData = 0x004A;

    internal static bool IsEverythingRunning() => FindEverything()!=0;

    private static nint FindEverything()
    {
        foreach (var name in new[] { "EVERYTHING_TASKBAR_NOTIFICATION", "EVERYTHING_TASKBAR_NOTIFICATION_(1.5a)" })
        {
            var hwnd = FindWindowW(name, null);
            if (hwnd == 0 || GetWindowThreadProcessId(hwnd, out var id) == 0) continue;
            try
            {
                using var process = Process.GetProcessById(id);
                if (process.ProcessName.Equals("Everything", StringComparison.OrdinalIgnoreCase) ||
                    process.ProcessName.Equals("Everything64", StringComparison.OrdinalIgnoreCase)) return hwnd;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
        return 0;
    }

    // Everything v1 Unicode IPC. A per-request message-only window isolates late replies.
    private static async Task<FileBatch?> QueryEverythingAsync(string text, CancellationToken token)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.HasShutdownStarted) return null;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(550);
        var ct = deadline.Token;
        var reply = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var nonce = System.Security.Cryptography.RandomNumberGenerator.GetInt32(1, int.MaxValue);
        var target = FindEverything();
        if (target == 0 || GetWindowThreadProcessId(target, out var expectedPid) == 0) return null;
        nint Receive(nint hwnd, int message, nint sender, nint data, ref bool handled)
        {
            if (message != WmCopyData || data == 0) return 0;
            // Some Everything versions leave wParam empty. A nonzero sender must belong to the queried process.
            if (GetWindowThreadProcessId(target, out var pid) == 0 || pid != expectedPid ||
                (sender != 0 && (GetWindowThreadProcessId(sender, out var from) == 0 || from != pid))) return 0;
            var packet = Marshal.PtrToStructure<CopyData>(data);
            if (packet.Id != nonce || packet.Buffer == 0 || packet.Length is < 28 or > 4_000_000) return 0;
            var bytes = new byte[packet.Length];
            Marshal.Copy(packet.Buffer, bytes, 0, bytes.Length);
            reply.TrySetResult(bytes);
            handled = true;
            return 1;
        }

        HwndSource? window = null;
        try
        {
            var handle = await dispatcher.InvokeAsync(() =>
            {
                window = new HwndSource(new HwndSourceParameters("Anzu.FileQuery")
                {
                    ParentWindow = new IntPtr(-3), WindowStyle = 0, HwndSourceHook = Receive
                });
                return window.Handle;
            }, System.Windows.Threading.DispatcherPriority.Normal, ct).Task.ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            // Regex mode treats the input as a literal name fragment, never as Everything commands.
            var pattern = Encoding.Unicode.GetBytes(Regex.Escape(text) + "\0");
            var buffer = Marshal.AllocHGlobal(20 + pattern.Length);
            try
            {
                Marshal.WriteInt32(buffer, 0, unchecked((int)handle));
                Marshal.WriteInt32(buffer, 4, nonce);
                Marshal.WriteInt32(buffer, 8, 8); // EVERYTHING_IPC_REGEX
                Marshal.WriteInt32(buffer, 12, 0);
                Marshal.WriteInt32(buffer, 16, MaxHits);
                Marshal.Copy(pattern, 0, buffer + 20, pattern.Length);
                var query = new CopyData { Id = 2, Length = 20 + pattern.Length, Buffer = buffer };
                if (SendMessageTimeoutW(target, WmCopyData, handle, ref query, 2, 250, out var accepted) == 0 ||
                    accepted == 0) return null;
            }
            finally { Marshal.FreeHGlobal(buffer); }
            var result = await reply.Task.WaitAsync(ct).ConfigureAwait(false);
            return ParseEverything(result, text, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !token.IsCancellationRequested)
        {
            return null;
        }
        finally
        {
            if (window != null && !dispatcher.HasShutdownStarted) _ = dispatcher.InvokeAsync(window.Dispose);
        }
    }

    private static FileBatch? ParseEverything(byte[] data, string text, CancellationToken token)
    {
        int total = BitConverter.ToInt32(data, 8);
        int count = BitConverter.ToInt32(data, 20);
        if (count is < 0 or > MaxHits || total < count || data.Length < 28 + 12 * count) return null;
        string ReadString(int field)
        {
            var offset = BitConverter.ToInt32(data, field);
            if (offset < 28 + count * 12 || offset > data.Length - 2 || offset % 2 != 0) throw new InvalidDataException();
            for (int end = offset; end <= data.Length - 2 && end - offset <= 65534; end += 2)
                if (data[end] == 0 && data[end + 1] == 0)
                    return Encoding.Unicode.GetString(data, offset, end - offset);
            throw new InvalidDataException();
        }
        var hits = new List<FileHit>();
        for (int i = 0; i < count; i++)
        {
            token.ThrowIfCancellationRequested();
            int entry = 28 + i * 12;
            var name = ReadString(entry + 4);
            if (!name.Contains(text, StringComparison.OrdinalIgnoreCase) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                name is "." or "..") continue;
            var path = Path.Join(ReadString(entry + 8), name);
            var directory = (BitConverter.ToInt32(data, entry) & 1) != 0;
            if (IncludeSearchResult(name, directory, text) && LocalDrive(path) && Path.GetFullPath(path) == path)
                hits.Add(new(name, path, directory));
        }
        return new(hits.ToArray(), total > count ? $"Everything · 仅检查前 {count} 项" :
            hits.Count == 0 ? "已查本机 Everything，未找到文件" : null);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CopyData
    {
        public nint Id;
        public int Length;
        public nint Buffer;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint FindWindowW(string name, string? title);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out int id);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SendMessageTimeoutW(nint hwnd, int message, nint sender, ref CopyData data,
        uint flags, uint timeout, out nint result);
}
