using System.Buffers.Binary;
using System.ComponentModel;
using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;

namespace Anzu.Plugins.SystemTools;

internal sealed record LocalEndpoint(bool Tcp, IPAddress Address, int Port, uint Pid)
{
    public override string ToString() => $"{(Tcp ? "TCP" : "UDP")} {new IPEndPoint(Address, Port)}";
}

public sealed class PortPlugin(Func<bool>? allowManagement = null, Func<string,string?>? shortcutName = null) : ICommandPlugin
{
    public string Keyword => "port";
    public string Name => "端口占用";
    public string Description => "输入本机端口号，查看 TCP 监听和 UDP 占用";

    public Task<PluginResult> QueryAsync(string argument, CancellationToken token) => Task.Run(() =>
    {
        if (!ushort.TryParse(argument.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var port)
            || port == 0)
            return new PluginResult([], "请输入 1 到 65535 之间的端口号");
        try
        {
            var items = new List<PluginItem>();
            foreach (var row in PortTable.Lookup(port, token).Distinct().OrderBy(e => e.Pid))
            {
                token.ThrowIfCancellationRequested();
                var owner = row.Pid <= int.MaxValue ? ProcessAccess.Inspect((int)row.Pid) : null;
                var name = owner == null ? null : shortcutName?.Invoke(owner.Path) ?? ProcessPlugin.ReadDescription(owner.Path);
                items.Add(Item(row, owner, allowManagement?.Invoke() ?? true, name));
            }
            return new PluginResult(items, items.Count == 0 ? $"端口 {port} 没有 TCP 监听或 UDP 占用" : null);
        }
        catch (Exception ex) when (ProcessAccess.Unavailable(ex))
        {
            return new PluginResult([], "无法完整读取本机端口，请稍后重试");
        }
    }, token);

    internal static PluginItem Item(LocalEndpoint row, ProcessTarget? owner, bool manage=true, string? name=null)
    {
        var pid = row.Pid.ToString(CultureInfo.InvariantCulture);
        var title = owner == null ? $"PID {pid}" : ProcessPlugin.DisplayName(owner.Path, name, "");
        var detail = owner == null || !manage ? $"{row} · 只读" : row.ToString();
        return new($"port:{row}:{pid}", title, detail,
            owner == null || !manage ? [ProcessPlugin.Copy(pid)] : ProcessPlugin.Actions([owner], row), "\uE968")
            { AppIconPath = owner?.Path };
    }
}

internal static class PortTable
{
    private const uint InsufficientBuffer = 122;
    private const int TcpOwnerPidListener = 3, UdpOwnerPid = 1;

    internal static List<LocalEndpoint> Lookup(int port, CancellationToken token)
    {
        var result = new List<LocalEndpoint>();
        foreach (var tcp in new[] { true, false })
        foreach (var ipv6 in new[] { false, true })
        {
            int family = ipv6 ? 23 : 2;
            int size = 0;
            byte[]? data = null;
            uint error = InsufficientBuffer;
            for (int attempt = 0; attempt < 5 && error == InsufficientBuffer; attempt++)
            {
                token.ThrowIfCancellationRequested();
                data = size > 0 ? new byte[size] : null;
                error = tcp
                    ? GetExtendedTcpTable(data, ref size, false, family, TcpOwnerPidListener, 0)
                    : GetExtendedUdpTable(data, ref size, false, family, UdpOwnerPid, 0);
            }
            if (error != 0 || data == null) throw new Win32Exception((int)error);
            result.AddRange(Parse(data, tcp, ipv6, port));
        }
        return result;
    }

    internal static List<LocalEndpoint> Parse(ReadOnlySpan<byte> table, bool tcp, bool ipv6, int port)
    {
        // MIB_{TCP,UDP}{6}_ROW_OWNER_PID uses DWORD fields except for the IPv6 addresses.
        int stride = tcp ? (ipv6 ? 56 : 24) : (ipv6 ? 28 : 12);
        int portOffset = ipv6 ? 20 : tcp ? 8 : 4;
        if (table.Length < 4) throw new InvalidDataException();
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(table);
        if (count > (table.Length - 4) / stride) throw new InvalidDataException();
        var matches = new List<LocalEndpoint>();
        for (int i = 0; i < count; i++)
        {
            var row = table.Slice(4 + i * stride, stride);
            if (BinaryPrimitives.ReadUInt16BigEndian(row[portOffset..]) != port) continue;
            if (tcp && BinaryPrimitives.ReadUInt32LittleEndian(row[(ipv6 ? 48 : 0)..]) != 2) continue;
            var address = ipv6
                ? new IPAddress(row[..16], BinaryPrimitives.ReadUInt32LittleEndian(row[16..]))
                : new IPAddress(row.Slice(tcp ? 4 : 0, 4));
            matches.Add(new(tcp, address, port, BinaryPrimitives.ReadUInt32LittleEndian(row[^4..])));
        }
        return matches;
    }

    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedTcpTable([Out] byte[]? data, ref int size,
        bool sort, int family, int tableClass, int reserved);
    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedUdpTable([Out] byte[]? data, ref int size,
        bool sort, int family, int tableClass, int reserved);
}
