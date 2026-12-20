using System.Diagnostics;
using System.Globalization;

namespace Anzu.Plugins.SystemTools;

internal sealed record ProcessTarget(int Pid, long Created, string Path);
internal sealed record AppProcess(ProcessTarget Target, long Memory, string Description, string? Shortcut = null);

public sealed class ProcessPlugin(Func<string,string?>? shortcutName = null) : ICommandPlugin
{
    public string Keyword => "kill";
    public string Name => "进程管理";
    public string Description => "按应用名、进程名或 PID 查找，按内存占用排序";

    public Task<PluginResult> QueryAsync(string argument, CancellationToken token) =>
        Task.Run(() => Query(argument.Trim(), token), token);

    private PluginResult Query(string query, CancellationToken token)
    {
        var metadata = new Dictionary<string, string>(StringComparer.Ordinal);
        var apps = new List<AppProcess>();
        var processes = Process.GetProcesses();
        try
        {
            foreach (var process in processes)
            {
                token.ThrowIfCancellationRequested();
                if (query.Length > 0 && query.All(char.IsAsciiDigit) &&
                    process.Id.ToString(CultureInfo.InvariantCulture) != query)
                    continue;
                var target = ProcessAccess.Inspect(process.Id);
                if (target == null) continue;
                try
                {
                    if (!metadata.TryGetValue(target.Path, out var description))
                    {
                        description = ReadDescription(target.Path);
                        metadata.Add(target.Path, description);
                    }
                    apps.Add(new(target, process.WorkingSet64, description, shortcutName?.Invoke(target.Path)));
                }
                catch (Exception ex) when (ProcessAccess.Unavailable(ex)) { }
            }
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
        return Results(apps, query);
    }

    internal static string ReadDescription(string path)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            return string.IsNullOrWhiteSpace(info.FileDescription)
                ? info.ProductName ?? "" : info.FileDescription;
        }
        catch (Exception ex) when (ProcessAccess.Unavailable(ex)) { return ""; }
    }

    internal static PluginResult Results(IEnumerable<AppProcess> apps, string query)
    {
        var pidOnly = query.Length > 0 && query.All(char.IsAsciiDigit);
        var items = apps
            .Where(app => pidOnly ? app.Target.Pid.ToString(CultureInfo.InvariantCulture) == query :
                Matches(app, query))
            .GroupBy(app => app.Target.Path, StringComparer.Ordinal)
            .OrderByDescending(group => group.Sum(app => app.Memory))
            .ThenBy(group => group.Key, StringComparer.Ordinal)
            .Select(group =>
            {
                var targets = group.Select(app => app.Target).OrderBy(t => t.Pid).ToArray();
                var app = group.First();
                return new PluginItem($"kill:{group.Key}:{(pidOnly ? query : "")}",
                    DisplayName(group.Key, app.Shortcut, app.Description), "", Actions(targets), "\uE9D9")
                    { AppIconPath = group.Key };
            }).ToArray();
        return new(items, items.Length == 0 ? "没有匹配的可管理进程" : null);
    }

    private static bool Matches(AppProcess app, string query)
    {
        return query.Length == 0 ||
            app.Shortcut?.Contains(query, StringComparison.OrdinalIgnoreCase) == true ||
            Path.GetFileName(app.Target.Path).Contains(query, StringComparison.OrdinalIgnoreCase) ||
            app.Description.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            Alias(Path.GetFileNameWithoutExtension(app.Target.Path)).Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    internal static string DisplayName(string path, string? shortcut, string description)
    {
        var stem = Path.GetFileNameWithoutExtension(path);
        var name = string.IsNullOrWhiteSpace(shortcut) ? description.Trim() : shortcut.Trim();
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4].TrimEnd();
        if (name.Length != 0) return name;
        var alias = Alias(stem);
        return alias.Length == 0 ? stem : alias;
    }

    private static string Alias(string name) => name.ToLowerInvariant() switch
        {
            "wechat" or "weixin" => "微信",
            "wxwork" => "企业微信",
            "qq" => "腾讯 QQ",
            "chrome" => "谷歌浏览器",
            "msedge" => "微软浏览器",
            "firefox" => "火狐浏览器",
            "notepad" => "记事本",
            _ => ""
        };

    private static string Pids(ProcessTarget[] targets) => string.Join(", ", targets.Select(t => t.Pid));

    internal static PluginAction Copy(string pids) =>
        new("复制 PID", pids, Shortcut: PluginShortcut.Copy, CopyText: pids);

    internal static IReadOnlyList<PluginAction> Actions(ProcessTarget[] targets, LocalEndpoint? endpoint = null)
    {
        var pids = Pids(targets);
        var path = targets[0].Path;
        var scope = $"{Path.GetFileName(path)} · PID {pids}";
        var copy = Copy(pids);
        var close = new PluginAction("请求关闭主窗口", scope,
            token => ProcessAccess.Execute(targets, endpoint, false, token));
        return [
            endpoint == null ? close : copy,
            endpoint == null ? copy : close,
            new("打开文件位置", path, Shortcut: PluginShortcut.Reveal, RevealPath: path),
            new("强制结束进程", scope, token => ProcessAccess.Execute(targets, endpoint, true, token),
                PluginShortcut.Force, Confirmation:
                $"强制结束以下 {targets.Length} 个进程？未保存的内容可能丢失。\n{path}\nPID {pids}")
        ];
    }
}
