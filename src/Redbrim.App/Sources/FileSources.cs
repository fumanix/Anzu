using System.IO;

namespace Redbrim.App.Sources;

internal sealed record FileBatch(IReadOnlyList<FileHit> Items, string? Message = null,
    string? BrowsePath = null, bool HasMore = false, bool FellBack = false);
internal sealed record FileHit(string Name, string Path, bool IsDirectory);

internal sealed partial class FileSources : IDisposable
{
    private readonly CancellationTokenSource _closed = new();
    private const int MaxHits = 50;

    // Only filter keyword searches. Browsing a directory always shows its actual contents.
    internal static bool IncludeSearchResult(string name, bool directory, string query)
    {
        if (directory) return true;
        var extension = Path.GetExtension(name);
        return extension.ToLowerInvariant() is not (".exe" or ".msi" or ".msp" or ".msix" or ".msixbundle"
            or ".appx" or ".appxbundle" or ".appinstaller" or ".lnk")
            || query.EndsWith(extension, StringComparison.OrdinalIgnoreCase);
    }

    public async Task<FileBatch> SearchAsync(string text, bool everything, bool windows, CancellationToken token)
    {
        if ((!everything && !windows) || string.IsNullOrWhiteSpace(text)) return new([]);
        if (text.Length > 512 || text.Any(char.IsControl)) return new([], "请输入较短的文件名");
        using var request = CancellationTokenSource.CreateLinkedTokenSource(token, _closed.Token);
        var ct = request.Token;
        await Task.Delay(80, ct).ConfigureAwait(false);
        request.CancelAfter(1420);
        try
        {
            if (everything)
            {
                var result = await QueryEverythingAsync(text, ct).ConfigureAwait(false);
                if (result != null) return result;
                if (!windows) return new([], "Everything 不可用，系统索引查询已关闭", FellBack: true);
            }
            var batch = await RunIndexAsync(text, ct).ConfigureAwait(false);
            return everything ? batch with { FellBack = true, Message = "Everything 不可用，已回退 · " +
                (batch.Message ?? "Windows Search") } : batch;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested && !_closed.IsCancellationRequested)
        {
            return new([], "文件搜索超时，请重试", FellBack: everything);
        }
    }

    public async Task<string> DescribeAsync(CancellationToken token)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(token, _closed.Token);
        request.CancelAfter(1500);
        var instance = await Task.Run(() => FindEverything() != 0, token).ConfigureAwait(false);
        string? status;
        try { status = (await RunIndexAsync(null, request.Token).ConfigureAwait(false)).Message; }
        catch (OperationCanceledException) when (!token.IsCancellationRequested && !_closed.IsCancellationRequested)
        {
            status = "系统索引探测超时";
        }
        return status + (instance ? " · 已检测到本机 Everything" : " · 未检测到运行中的 Everything");
    }

    public async Task<FileBatch> BrowseAsync(string directory, string filter, int limit, CancellationToken token)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(token, _closed.Token);
        var ct = request.Token;
        try
        {
            return await Task.Run(() => Browse(directory, filter, Math.Max(1, limit), ct), ct)
                .WaitAsync(TimeSpan.FromSeconds(3), ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            await request.CancelAsync().ConfigureAwait(false);
            return new([], "目录读取超时，请重试", directory);
        }
        catch (UnauthorizedAccessException) { return new([], "无权读取此目录", directory); }
        catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException)
        {
            return new([], "目录不存在或无法读取", directory);
        }
    }

    private static FileBatch Browse(string directory, string filter, int limit, CancellationToken token)
    {
        var hits = new List<FileHit>();
        bool Matches(string value) => value.Contains(filter, StringComparison.OrdinalIgnoreCase);
        if (directory == "/")
        {
            foreach (var drive in DriveInfo.GetDrives())
                if (LocalDrive(drive.Name) && Matches(drive.Name)) hits.Add(new(drive.Name, drive.Name, true));
            foreach (var (label, path) in CommonFolders())
                if (LocalDrive(path) && (Matches(label) || Matches(Path.GetFileName(path))) &&
                    !hits.Any(x => x.Path.Equals(path, StringComparison.OrdinalIgnoreCase)))
                    hits.Add(new(label, path, true));
            return new(hits.ToArray(), hits.Count == 0 ? "没有匹配的入口" : null, "/");
        }

        if (directory == "~" || directory.StartsWith("~/") || directory.StartsWith(@"~\"))
            directory = Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), directory[1..]);
        if (!LocalDrive(directory)) return new([], "请使用本地盘符绝对路径", directory);
        directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        // Check each ancestor before traversing it, including paths pasted into the query box.
        var current = directory[..3];
        var pending = new Queue<string>(directory[3..].Split('\\', StringSplitOptions.RemoveEmptyEntries));
        var links = 0;
        while (pending.TryDequeue(out var part))
        {
            token.ThrowIfCancellationRequested();
            current = Path.Join(current, part);
            var info = new DirectoryInfo(current);
            var attributes = File.GetAttributes(current);
            if (Offline(attributes)) return new([], "请先在资源管理器中将目录保存到本地", directory);
            if ((attributes & FileAttributes.ReparsePoint) == 0 || info.LinkTarget is not { } target) continue;
            var resolved = Path.GetFullPath(target, info.Parent!.FullName);
            if (++links > 32 || !LocalDrive(resolved))
                return new([], "无法浏览指向网络或设备的目录", directory);
            current = resolved[..3];
            pending = new Queue<string>(resolved[3..].Split('\\', StringSplitOptions.RemoveEmptyEntries).Concat(pending));
        }
        var options = new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = FileAttributes.System | FileAttributes.Hidden };
        bool more = false;
        foreach (var entry in new DirectoryInfo(directory).EnumerateFileSystemInfos("*", options))
        {
            token.ThrowIfCancellationRequested();
            if (!Matches(entry.Name) || Offline(entry.Attributes)) continue;
            if (hits.Count == limit) { more = true; break; }
            hits.Add(new(entry.Name, entry.FullName, entry is DirectoryInfo));
        }
        var sorted = hits.OrderByDescending(h => h.IsDirectory).ThenBy(h => h.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        return new(sorted, more ? $"已显示 {limit} 项，可继续加载" : hits.Count == 0 ? "本层没有匹配项" : null, directory, more);
    }

    private static IEnumerable<(string Label, string Path)> CommonFolders()
    {
        var user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify);
        yield return ("个人文件夹", user);
        yield return ("桌面", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolderOption.DoNotVerify));
        yield return ("文档", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments, Environment.SpecialFolderOption.DoNotVerify));
        var downloads = Path.Join(user, "Downloads");
        if (LocalDrive(downloads) && Directory.Exists(downloads)) yield return ("下载", downloads);
    }

    // FILE_ATTRIBUTE_RECALL_ON_OPEN and FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS.
    private static bool Offline(FileAttributes attrs) =>
        (attrs & (FileAttributes.Offline | (FileAttributes)0x00440000)) != 0;

    // Check in root-to-leaf order before doing anything that may follow a junction.
    internal static bool DirectPath(string path, bool checkLeaf = true)
    {
        try
        {
            if (!LocalDrive(path) || Path.GetFullPath(path) != path) return false;
            var current = path[..3];
            var parts = path[3..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i].EndsWith('.') || parts[i].EndsWith(' ')) return false;
                if (!checkLeaf && i == parts.Length-1) break;
                current = Path.Join(current, parts[i]);
                var attributes = File.GetAttributes(current);
                if (Offline(attributes) || (attributes & FileAttributes.ReparsePoint) != 0) return false;
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { return false; }
    }

    private static bool LocalDrive(string path) =>
        path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/' &&
        !path.AsSpan(2).Contains(':') && path.IndexOfAny(Path.GetInvalidPathChars()) < 0 &&
        new DriveInfo(path[..3]).DriveType is DriveType.Fixed or DriveType.Removable or DriveType.Ram;

    public void Dispose()
    {
        _closed.Cancel();
        _closed.Dispose();
    }
}
