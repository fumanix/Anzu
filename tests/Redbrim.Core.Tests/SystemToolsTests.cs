using System.Net;
using Anzu.Plugins;
using Anzu.Plugins.SystemTools;
using Xunit;

namespace Redbrim.Core.Tests;

public sealed class SystemToolsTests
{
    private static readonly AppProcess[] Apps =
    [
        new(new(501, 1, @"C:\A\Weixin.exe"), 20, "Weixin"),
        new(new(502, 2, @"C:\B\Weixin.exe"), 30, "Weixin"),
        new(new(503, 3, @"C:\A\Weixin.exe"), 20, "Weixin"),
        new(new(504, 4, @"C:\B\Other.exe"), 5, "示例程序")
    ];

    [Fact]
    public void GroupsByPathAndSortsByTotalMemory()
    {
        var items = ProcessPlugin.Results(Apps, "微信").Items;
        Assert.Equal(2, items.Count);
        Assert.Equal(@"C:\A\Weixin.exe", items[0].AppIconPath);
        Assert.Equal(@"C:\B\Weixin.exe", items[1].AppIconPath);
        var actions = items[0].Actions;
        Assert.Equal("请求关闭主窗口", actions[0].Title);
        Assert.Equal("501, 503", actions.Single(a => a.Shortcut == PluginShortcut.Copy).CopyText);
        Assert.Equal(@"C:\A\Weixin.exe", actions.Single(a => a.Shortcut == PluginShortcut.Reveal).RevealPath);
        var force = actions.Single(a => a.Shortcut == PluginShortcut.Force);
        Assert.Contains("501, 503", force.Confirmation);
        Assert.DoesNotContain("502", force.Confirmation);
        Assert.Contains(@"C:\A\Weixin.exe", force.Confirmation);
        Assert.Single(ProcessPlugin.Results(Apps, "示例").Items);
    }

    [Fact]
    public void ShortcutIsShownButExecutableAndPidAreStillSearchable()
    {
        AppProcess[] apps = [new(new(505, 3, @"C:\A\Example.exe"), 12345678, "Example Desktop", "示例应用")];
        foreach (var query in new[] { "示例", "Example.exe", "Desktop", "505" })
        {
            var row = Assert.Single(ProcessPlugin.Results(apps, query).Items);
            Assert.Equal("示例应用", row.Title);
            Assert.Empty(row.Detail);
            Assert.Contains("505", row.Actions[0].Detail);
        }
        Assert.Equal("Example Desktop", ProcessPlugin.DisplayName("Example.exe", null, "Example Desktop"));
        Assert.Equal("Example", ProcessPlugin.DisplayName("Example.exe", null, ""));
        Assert.Equal("Example", ProcessPlugin.DisplayName("Example.exe", null, "Example.EXE"));
    }

    [Fact]
    public void PidLookupNeverExtendsToSibling()
    {
        Assert.Empty(ProcessPlugin.Results(Apps, "50").Items);
        var item = Assert.Single(ProcessPlugin.Results(Apps, "503").Items);
        Assert.Equal("503", item.Actions.Single(a => a.Shortcut == PluginShortcut.Copy).CopyText);
        Assert.DoesNotContain("501", item.Detail);
    }

    [Fact]
    public void ExcludesSelfAndReservedPrograms()
    {
        Assert.False(ProcessAccess.AllowedPath(Environment.ProcessId, @"C:\Apps\Other.exe"));
        Assert.False(ProcessAccess.AllowedPath(501, @"C:\Apps\Anzu.exe"));
        Assert.False(ProcessAccess.AllowedPath(501, @"C:\Apps\lsass.exe"));
        Assert.False(ProcessAccess.AllowedPath(501, Path.Combine(Environment.SystemDirectory, "example.exe")));
    }

    [Theory]
    [InlineData(false, false, 12, 4)]
    [InlineData(false, true, 28, 20)]
    [InlineData(true, false, 24, 8)]
    [InlineData(true, true, 56, 20)]
    public void ReadsOnlyExactLocalPorts(bool tcp, bool ipv6, int stride, int offset)
    {
        byte[] data = new byte[stride + 4];
        data[0] = 1;
        data[4 + offset] = 0x1f;
        data[5 + offset] = 0x90;
        data[stride] = 42;
        if (tcp)
        {
            Assert.Empty(PortTable.Parse(data, tcp, ipv6, 8080));
            data[ipv6 ? 52 : 4] = 2;
        }
        Assert.Empty(PortTable.Parse(data, tcp, ipv6, 80));
        var row = Assert.Single(PortTable.Parse(data, tcp, ipv6, 8080));
        Assert.Equal(new LocalEndpoint(tcp, ipv6 ? IPAddress.IPv6Any : IPAddress.Any, 8080, 42), row);
        Assert.Equal("42", Assert.Single(PortPlugin.Item(row, null).Actions).CopyText);
        Assert.Null(PortPlugin.Item(row, null).AppIconPath);
        Assert.Equal(@"C:\A\Other.exe", PortPlugin.Item(row, new(42, 1, @"C:\A\Other.exe"), false).AppIconPath);
        Assert.Equal(PluginShortcut.Copy, Assert.Single(PortPlugin.Item(row, new(42, 1, @"C:\A\Other.exe"),false).Actions).Shortcut);
        Assert.Equal(PluginShortcut.Copy, PortPlugin.Item(row, new(42, 1, @"C:\A\Other.exe")).Actions[0].Shortcut);
        data[0] = 2;
        Assert.Throws<InvalidDataException>(() => PortTable.Parse(data, tcp, ipv6, 8080));
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("65536")]
    [InlineData("80-90")]
    [InlineData("localhost:80")]
    public async Task InvalidPortsFailBeforeLookup(string query)
    {
        var result = await new PortPlugin().QueryAsync(query, CancellationToken.None);
        Assert.Empty(result.Items);
        Assert.Contains("65535", result.Message);
    }
}
