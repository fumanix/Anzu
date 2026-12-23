using System.ComponentModel;
using System.Diagnostics;

namespace Anzu.Plugins.SystemTools;

public sealed class CommandPlugin : ICommandPlugin
{
    public static IReadOnlyDictionary<string, string> Names { get; } =
        new Dictionary<string, string>
        {
            ["cmd"] = "命令提示符",
            ["cmda"] = "命令提示符（管理员）",
            ["psh"] = "PowerShell",
            ["psha"] = "PowerShell（管理员）",
            ["touch"] = "新建空文件",
            ["shutdown"] = "关机",
            ["reboot"] = "重启"
        }.AsReadOnly();

    private readonly string id;
    private readonly Func<string?> currentDirectory;
    private readonly Action<ProcessStartInfo> start;
    public string Keyword { get; }
    public string Name => Names[id];
    public string Description => id switch
    {
        "touch" => "在当前资源管理器目录新建空文件",
        "shutdown" or "reboot" => $"确认后立即{Name}，请先保存工作",
        _ => "在当前资源管理器目录或用户主目录打开" + Name
    };

    public CommandPlugin(string id, string keyword, Func<string?> currentDirectory)
        : this(id, keyword, currentDirectory, info =>
        {
            using var process = Process.Start(info) ?? throw new InvalidOperationException();
        }) { }

    internal CommandPlugin(string id, string keyword, Func<string?> currentDirectory, Action<ProcessStartInfo> start)
    {
        if (!Names.ContainsKey(id)) throw new ArgumentOutOfRangeException(nameof(id));
        this.id = id;
        Keyword = keyword;
        this.currentDirectory = currentDirectory;
        this.start = start;
    }

    public Task<PluginResult> QueryAsync(string argument, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult(Query(argument));
    }

    private PluginResult Query(string argument)
    {
        if (id == "touch")
        {
            var folder = currentDirectory();
            if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder))
                return new([], "请先在资源管理器中打开目标文件夹");
            if (!ValidFileName(argument))
                return new([], $"请输入有效文件名，例如 {Keyword} 笔记.txt");
            var path = Path.Combine(folder, argument);
            return Row("新建文件　" + argument, path, "\uE8A5", () =>
            {
                using var file = File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            }, filePath: path);
        }

        if (!string.IsNullOrWhiteSpace(argument)) return new([], Name + "不接受参数");
        if (id is "shutdown" or "reboot")
        {
            var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"),
                id == "shutdown" ? "/s /t 0" : "/r /t 0") { CreateNoWindow = true };
            return Row(id == "shutdown" ? "关机" : "重启计算机", "按 Enter 后需要再次确认", id == "shutdown" ? "\uE7E8" : "\uE777",
                () => start(info), $"确定要立即{Name}吗？请先保存所有工作。");
        }

        var directory = currentDirectory();
        if (string.IsNullOrWhiteSpace(directory) || !Path.IsPathFullyQualified(directory))
            directory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var cmd = id is "cmd" or "cmda";
        var admin = id is "cmda" or "psha";
        var executable = cmd ? "cmd.exe" : @"WindowsPowerShell\v1.0\powershell.exe";
        var terminal = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, executable))
        {
            WorkingDirectory = directory,
            UseShellExecute = true,
            Verb = admin ? "runas" : "open",
            Arguments = cmd ? "/d" : "-NoProfile"
        };
        var title = (admin ? "以管理员身份打开" : "打开") + (cmd ? "命令提示符" : " PowerShell");
        return Row(title, directory, "\uE756", () => start(terminal));
    }

    private PluginResult Row(string title, string detail, string glyph, Action execute,
        string? confirmation = null, string? filePath = null)
    {
        PluginResult Run(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                execute();
                return new([]);
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                return new([], "已取消管理员授权");
            }
            catch (IOException) when (filePath != null && (File.Exists(filePath) || Directory.Exists(filePath)))
            {
                return new([], "同名文件或文件夹已存在，请换个文件名");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
            {
                return new([], Name + "失败，请检查路径和权限");
            }
        }

        var action = new PluginAction(Name, detail, token => Task.FromResult(Run(token)), Confirmation: confirmation);
        return new([new(id, title, detail, [action], glyph)]);
    }

    private static bool ValidFileName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 255 || name.EndsWith('.') ||
            name.EndsWith(' ') || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;

        var stem = name.Split('.', 2)[0].TrimEnd(' ').ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" or "CLOCK$") return false;
        return !(stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) ||
            stem.StartsWith("LPT", StringComparison.Ordinal)) && "0123456789¹²³".Contains(stem[3]));
    }
}
