using System.Diagnostics;
using Anzu.Plugins;
using Anzu.Plugins.SystemTools;
using Xunit;

namespace Anzu.Core.Tests;

public sealed class CommandPluginTests
{
    [Theory]
    [InlineData("cmd", "cmd.exe", "open", "/d")]
    [InlineData("cmda", "cmd.exe", "runas", "/d")]
    [InlineData("psh", @"WindowsPowerShell\v1.0\powershell.exe", "open", "-NoProfile")]
    [InlineData("psha", @"WindowsPowerShell\v1.0\powershell.exe", "runas", "-NoProfile")]
    public async Task TerminalUsesOnlyFixedArguments(string id, string executable, string verb, string args)
    {
        var directory = @"C:\Example & test %TEMP%";
        ProcessStartInfo? launch = null;
        var plugin = new CommandPlugin(id, "alias", () => directory, info => launch = info);
        Assert.Equal("alias", plugin.Keyword);
        Assert.Empty((await plugin.QueryAsync("/c echo", default)).Items);
        var row = Assert.Single((await plugin.QueryAsync("", default)).Items);
        Assert.Equal(id, row.Id);
        Assert.Equal(id switch
        {
            "cmd" => "打开命令提示符",
            "cmda" => "以管理员身份打开命令提示符",
            "psh" => "打开 PowerShell",
            _ => "以管理员身份打开 PowerShell"
        }, row.Title);
        Assert.Equal(directory, row.Detail);
        Assert.Null(launch);
        directory = "";
        var result = await Assert.Single(row.Actions).Run!(default);
        Assert.Empty(result.Items);
        Assert.Null(result.Message);
        Assert.NotNull(launch);
        Assert.Equal(Path.Combine(Environment.SystemDirectory, executable), launch.FileName);
        Assert.Equal(@"C:\Example & test %TEMP%", launch.WorkingDirectory);
        Assert.True(launch.UseShellExecute);
        Assert.Equal(verb, launch.Verb);
        Assert.Equal(args, launch.Arguments);
        var fallback = Assert.Single((await plugin.QueryAsync("", default)).Items);
        Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), fallback.Detail);
    }

    [Theory]
    [InlineData("shutdown", "/s /t 0")]
    [InlineData("reboot", "/r /t 0")]
    public async Task PowerRequiresConfirmationAndRejectsArguments(string id, string arguments)
    {
        ProcessStartInfo? launch = null;
        var plugin = new CommandPlugin(id, id, () => null, info => launch = info);
        Assert.Empty((await plugin.QueryAsync("/f", default)).Items);
        var row = Assert.Single((await plugin.QueryAsync("", default)).Items);
        Assert.Equal(id == "shutdown" ? "关机" : "重启计算机", row.Title);
        Assert.Equal("按 Enter 后需要再次确认", row.Detail);
        var action = Assert.Single(row.Actions);
        Assert.Contains(plugin.Name, action.Confirmation);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => action.Run!(new(true)));
        Assert.Null(launch);
        await action.Run!(default);
        Assert.NotNull(launch);
        Assert.Equal(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), launch.FileName);
        Assert.Equal(arguments, launch.Arguments);
        Assert.Empty(launch.ArgumentList);
    }

    [Theory]
    [InlineData("")]
    [InlineData("..")]
    [InlineData(@"..\x")]
    [InlineData("a/b")]
    [InlineData(@"C:\x")]
    [InlineData("a:b")]
    [InlineData("a.")]
    [InlineData("a ")]
    [InlineData("con")]
    [InlineData("NuL .log")]
    [InlineData("LPT¹.log")]
    [InlineData("com3.txt")]
    [InlineData("CONOUT$")]
    public async Task TouchRejectsInvalidNames(string name)
    {
        var plugin = new CommandPlugin("touch", "touch", () => Path.GetTempPath(), _ => Assert.Fail());
        Assert.Empty((await plugin.QueryAsync(name, default)).Items);
    }

    [Fact]
    public async Task TouchRequiresExplorerAndNeverOverwrites()
    {
        string? directory = null;
        var plugin = new CommandPlugin("touch", "touch", () => directory, _ => Assert.Fail());
        const string name = "空 文件.txt";
        Assert.Empty((await plugin.QueryAsync(name, default)).Items);
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            directory = temp.FullName;
            var path = Path.Combine(directory, name);
            var row = Assert.Single((await plugin.QueryAsync(name, default)).Items);
            Assert.Equal("新建文件　" + name, row.Title);
            Assert.Equal(path, row.Detail);
            var run = Assert.Single(row.Actions).Run!;
            Assert.False(File.Exists(path));
            Assert.Null((await run(default)).Message);
            Assert.Empty(File.ReadAllBytes(path));
            File.WriteAllText(path, "keep");
            Assert.NotNull((await run(default)).Message);
            Assert.Equal("keep", File.ReadAllText(path));
        }
        finally { temp.Delete(true); }
    }
}
