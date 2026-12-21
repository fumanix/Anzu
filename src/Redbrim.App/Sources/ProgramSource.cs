using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
using System.Runtime.InteropServices;

namespace Redbrim.App.Sources;

internal sealed record ProgramHit(string Name, string Id, string? Path, string? AppId = null)
{
    // A packaged app's shell address is for display, not a filesystem target.
    public string DisplayPath => Path ?? (AppId == null ? "" : @"shell:AppsFolder\" + AppId);
}

internal sealed class ProgramSource : IDisposable
{
    private sealed record Entry(ProgramHit Hit, long Modified, string[] Keys);
    private readonly object _gate = new();
    private volatile Entry[] _entries = [];
    private volatile Dictionary<string,string> _shortcuts = new(StringComparer.OrdinalIgnoreCase);
    public string? ShortcutName(string path) => _shortcuts.GetValueOrDefault(path);
    private bool _disposed;

    public Task InitializeAsync(CancellationToken token) => Task.Run(() =>
    {
        var catalog = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        var shortcuts = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);

        void AddExecutable(string name, string path, bool shortcut = false)
        {
            if (!LocalPath(path) || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return;
            path = Path.GetFullPath(path);
            if (!FileSources.DirectPath(path)) return;
            var file = new FileInfo(path);
            if (!file.Exists || file.Attributes.HasFlag(FileAttributes.ReparsePoint)) return;
            var stem = Path.GetFileNameWithoutExtension(path);
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4].Trim();
            if (string.IsNullOrWhiteSpace(name)) return;
            if (stem.StartsWith("unins", StringComparison.OrdinalIgnoreCase) ||
                stem.Equals("setup", StringComparison.OrdinalIgnoreCase) || stem.Equals("install", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("卸载") || name.Contains("uninstall", StringComparison.OrdinalIgnoreCase)) return;

            if (shortcut) shortcuts.TryAdd(path, name);
            if (catalog.TryGetValue(path, out var existing))
            {
                var hitName = shortcuts.GetValueOrDefault(path, existing.Hit.Name);
                catalog[path] = existing with { Hit = existing.Hit with { Name = hitName }, Keys = existing.Keys.Union(Keys(name)).ToArray() };
                return;
            }
            var display = name;
            if (!shortcut)
            {
                TryRead(() =>
                {
                    var description = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
                    if (!string.IsNullOrWhiteSpace(description) && !description.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        display = description;
                });
            }
            var hit = new ProgramHit(display, Id(path), path);
            catalog.Add(path, new Entry(hit, file.LastWriteTimeUtc.Ticks, Keys(display, name, stem)));
        }

        // Flow Launcher v2.1.4 Program/Win32: prefer Start menu display names to App Paths.
        foreach (var folder in new[] { Environment.SpecialFolder.StartMenu, Environment.SpecialFolder.CommonStartMenu })
        {
            TryRead(() =>
            {
                var root = Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify);
                if (!LocalPath(root)) return;
                var options = new EnumerationOptions
                {
                    RecurseSubdirectories = true, IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden
                };
                foreach (var file in Directory.EnumerateFiles(root, "*", options))
                {
                    token.ThrowIfCancellationRequested();
                    TryRead(() =>
                    {
                        var shortcut = file.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase);
                        var target = shortcut ? ProgramShell.Target(file) : file;
                        if (target != null) AddExecutable(Path.GetFileNameWithoutExtension(file), target, shortcut);
                    });
                }
            });
        }

        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            TryRead(() =>
            {
                using var registry = RegistryKey.OpenBaseKey(hive, view);
                using var apps = registry.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths");
                if (apps == null) return;
                foreach (var key in apps.GetSubKeyNames())
                {
                    token.ThrowIfCancellationRequested();
                    TryRead(() =>
                    {
                        using var app = apps.OpenSubKey(key);
                        if (app?.GetValue(null) is string value)
                            AddExecutable(Path.GetFileNameWithoutExtension(key), value.Trim().Trim('"'));
                    });
                }
            });
        }

        // AppsFolder supplies the current user's localized display names and AUMIDs.
        // Win32 paths were already validated above. Only take packaged entries here.
        TryRead(() =>
        {
            var handles = new Stack<object>();
            dynamic Keep(object value) { handles.Push(value); return value; }
            try
            {
                dynamic shell = Keep(Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true)!)!);
                dynamic folder = Keep(shell.NameSpace("shell:AppsFolder"));
                dynamic items = Keep(folder.Items());
                int count = items.Count;
                for (int i=0; i<count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    TryRead(() =>
                    {
                        dynamic entry = items.Item(i);
                        try
                        {
                            string id = entry.Path;
                            if (string.IsNullOrEmpty(id) || !id.Contains('!') || id.Contains('\\') || id.Contains(':')) return;
                            string name = entry.Name;
                            if (string.IsNullOrWhiteSpace(name)) return;
                            var hit = new ProgramHit(name, Id(id), null, id);
                            catalog.TryAdd(id, new Entry(hit, 0, Keys(name, id.Split('!')[0].Split('_')[0])));
                        }
                        finally { Marshal.ReleaseComObject(entry); }
                    });
                }
            }
            finally { foreach (var handle in handles) Marshal.ReleaseComObject(handle); }
        });
        lock (_gate)
        {
            token.ThrowIfCancellationRequested();
            if (!_disposed)
            {
                _shortcuts = shortcuts;
                _entries = catalog.Values.ToArray();
            }
        }
    }, token);

    public IReadOnlyList<ProgramHit> Search(string query)
    {
        var term = Normalize(query);
        if (term.Length == 0) return [];
        return _entries.Select(e => (e.Hit, Rank: Rank(e.Keys, term)))
            .Where(x => x.Rank > 0).OrderByDescending(x => x.Rank)
            .ThenBy(x => x.Hit.Name.Length).ThenBy(x => x.Hit.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Hit.Id, StringComparer.Ordinal).Select(x => x.Hit).ToArray();
    }

    public bool Launch(ProgramHit hit)
    {
        var entry = _entries.FirstOrDefault(e => e.Hit == hit);
        if (entry == null) return false;
        try
        {
            if (entry.Hit.AppId != null) return ProgramShell.Activate(entry.Hit.AppId);
            if (hit.Path is not { } path || !LocalPath(path) || !FileSources.DirectPath(path)) return false;
            var file = new FileInfo(path);
            if (!file.Exists || file.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                file.LastWriteTimeUtc.Ticks != entry.Modified) return false;
            using var process = Process.Start(new ProcessStartInfo(path)
            {
                UseShellExecute = false, WorkingDirectory = file.DirectoryName!
            });
            return process != null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return false; }
    }

    private static bool LocalPath(string path) =>
        Path.IsPathFullyQualified(path) && char.IsAsciiLetter(path[0]) && path[1] == ':' &&
        !path.AsSpan(2).Contains(':') && new DriveInfo(path[..3]).DriveType == DriveType.Fixed;

    private static string Id(string identity) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity.ToUpperInvariant())));

    private static void TryRead(Action read)
    {
        try { read(); }
        // A stale shell link, inaccessible registry key or broken package must not drop other sources.
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException)) { }
    }

    private static int Rank(string[] keys, string term)
    {
        var best = 0;
        foreach (var key in keys)
        {
            var pos = key.IndexOf(term, StringComparison.Ordinal);
            if (pos < 0) continue;
            if (key.Length == term.Length) return 4;
            best = Math.Max(best, pos == 0 ? 3 : key == keys[0] ? 2 : 1);
        }
        return best;
    }

    private static string Normalize(string value) =>
        string.Concat(value.Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();

    private static readonly Lazy<string[]> Readings = new(() =>
    {
        using var reader = new StreamReader(typeof(ProgramSource).Assembly.GetManifestResourceStream("Pinyin.txt")!);
        return reader.ReadToEnd().Replace("\r", "").Split('\n');
    });

    internal static string[] Keys(params string[] names)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            var key = Normalize(name);
            keys.Add(key);
            if (key is "WECHAT" or "WEIXIN" or "微信")
                keys.UnionWith(["WX", "WECHAT", "WEIXIN", "微信"]);
            if (key is "VISUALSTUDIOCODE" or "VSCODE" or "CODE")
                keys.UnionWith(["CO", "CODE", "VSCODE", "VSC", "VISUALSTUDIOCODE"]);

            // Expand alternate readings once per app, with a bound for long names.
            var variants = new List<(string Full,string Initials)> { ("","") };
            bool wordStart=true;
            foreach (char c in name)
            {
                int index = c switch
                {
                    >= '\u3400' and <= '\u4DBF' => c-0x3400,
                    >= '\u4E00' and <= '\u9FFF' => c-0x3440,
                    _ => -1
                };
                string readings=index<0 ? "" : Readings.Value[index];
                if (readings.Length>0)
                {
                    var sounds=readings.Split(',');
                    variants=(from sound in sounds
                              from v in variants
                              where sound.Length!=0
                              select (v.Full+sound,v.Initials+sound[0])).Take(32).ToList();
                    wordStart=true;
                }
                else if (char.IsLetterOrDigit(c))
                {
                    for (int i=0;i<variants.Count;i++)
                    {
                        var v=variants[i];
                        variants[i]=(v.Full+c,wordStart || char.IsUpper(c) ? v.Initials+c : v.Initials);
                    }
                    wordStart=false;
                }
                else wordStart=true;
            }
            foreach (var v in variants)
            {
                keys.Add(v.Full.ToUpperInvariant());
                keys.Add(v.Initials.ToUpperInvariant());
            }
        }
        return keys.ToArray();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _entries = [];
            _shortcuts = new(StringComparer.OrdinalIgnoreCase);
        }
    }
}
