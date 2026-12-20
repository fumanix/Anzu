using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Search.Interop;

namespace Redbrim.App.Sources;

internal sealed partial class FileSources
{
    // Bound the number of blocked native calls even if an OLE DB provider ignores its timeout.
    private readonly SemaphoreSlim _indexSlots = new(2);

    private async Task<FileBatch> RunIndexAsync(string? text, CancellationToken token)
    {
        await _indexSlots.WaitAsync(token).ConfigureAwait(false);
        return await Task.Run(() =>
        {
            try
            {
                token.ThrowIfCancellationRequested();
                var timer = Stopwatch.StartNew();
                var service = ServiceState();
                if (service != null) return new FileBatch([], service);
                var scope = DescribeScope(token);
                if (text == null) return new FileBatch([], scope);

                token.ThrowIfCancellationRequested();
                // SQL literals are quoted independently from LIKE patterns. Verify exact substring below.
                var literal = text.Replace("'", "''").Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]");
                string sql = $"SELECT TOP {MaxHits} System.FileName, System.ItemPathDisplay, System.FileAttributes " +
                    $"FROM SYSTEMINDEX WHERE System.ItemUrl LIKE 'file:%' AND System.FileName LIKE '%{literal}%'";
                token.ThrowIfCancellationRequested();
                var result = ReadIndex(sql);
                var hits = new List<FileHit>();
                int count = 0;
                while (count < result.GetLength(1))
                {
                    token.ThrowIfCancellationRequested();
                    int row = count++;
                    if (result[0,row] is not string name || result[1,row] is not string path ||
                        !name.Contains(text, StringComparison.OrdinalIgnoreCase) || !LocalDrive(path) ||
                        result[2,row] is null or DBNull) continue;
                    var attributes = (FileAttributes)Convert.ToUInt32(result[2,row]);
                    var directory = attributes.HasFlag(FileAttributes.Directory);
                    if (!Offline(attributes) && IncludeSearchResult(name, directory, text)) hits.Add(new(name, path, directory));
                }
                var message = hits.Count == 0 ? "未找到文件 · " + scope : null;
                if (count == MaxHits) message = $"仅检查前 {MaxHits} 项 · " + scope;
                else if (scope.StartsWith("索引更新中", StringComparison.Ordinal)) message = scope;
                if (timer.ElapsedMilliseconds >= 400) message = "查询较慢 · " + (message ?? scope);
                return new FileBatch(hits.ToArray(), message);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return new FileBatch([], ex.HResult switch
                {
                    unchecked((int)0x80070005) => "无权访问系统索引",
                    unchecked((int)0x80040E31) => "文件搜索超时，请重试",
                    _ => "系统索引暂不可用，可输入 / 浏览目录"
                });
            }
            finally { _indexSlots.Release(); }
        }).WaitAsync(token).ConfigureAwait(false);
    }

    // Use Windows' ADO COM client for the same Search.CollatorDSO provider.
    // GetRows returns a column-major SAFEARRAY. Never pass COM objects back to WPF.
    private static object[,] ReadIndex(string sql)
    {
        dynamic connection=Activator.CreateInstance(Type.GetTypeFromProgID("ADODB.Connection",true)!)!;
        try
        {
            connection.CommandTimeout=1;
            connection.Open("Provider=Search.CollatorDSO.1;Extended Properties='Application=Windows';");
            object affected;
            dynamic records=connection.Execute(sql,out affected,1);
            try { return records.EOF ? new object[3,0] : (object[,])records.GetRows(); }
            finally { Marshal.FinalReleaseComObject(records); }
        }
        finally
        {
            try { if (connection.State!=0) connection.Close(); }
            finally { Marshal.FinalReleaseComObject(connection); }
        }
    }

    private static string DescribeScope(CancellationToken token)
    {
        var objects = new Stack<object>();
        T Keep<T>(T value) where T : class { objects.Push(value); return value; }
        try
        {
            var manager = Keep(new CSearchManager());
            var catalog = Keep(manager.GetCatalog("SystemIndex"));
            catalog.GetCatalogStatus(out var status, out _);
            var scope = Keep(catalog.GetCrawlScopeManager());
            var rules = Keep(scope.EnumerateScopeRules());
            var included = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var known = new List<string>();
            var gaps = new List<string>();
            var excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < 256; i++)
            {
                token.ThrowIfCancellationRequested();
                uint fetched = 0;
                rules.Next(1, out var rule, ref fetched);
                if (fetched == 0) break;
                try
                {
                    if (Uri.TryCreate(rule.PatternOrURL, UriKind.Absolute, out var uri) && uri.IsFile &&
                        !uri.IsUnc && LocalDrive(uri.LocalPath))
                        (rule.IsIncluded != 0 ? included : excluded).Add(uri.LocalPath);
                }
                finally { Marshal.ReleaseComObject(rule); }
            }
            foreach (var (name, path) in CommonFolders())
            {
                token.ThrowIfCancellationRequested();
                if (LocalDrive(path))
                    (scope.IncludedInCrawlScope(new Uri(path).AbsoluteUri) != 0 ? known : gaps).Add(name);
            }
            var label = status == _CatalogStatus.CATALOG_STATUS_IDLE ? "系统索引" :
                status == _CatalogStatus.CATALOG_STATUS_PAUSED ? "索引已暂停" : "索引更新中";
            var roots = included.Where(p=>!p.Contains('*')).Select(Path.GetPathRoot).Distinct(StringComparer.OrdinalIgnoreCase);
            return label + (known.Count>0 ? "已覆盖" + string.Join("、",known) : " · 未检测到已收录的常用目录") +
                (gaps.Count>0 ? " · 未收录 " + string.Join("、",gaps) : "") +
                (included.Count>0 ? " · 索引所在盘 " + string.Join("、",roots) : "") +
                (excluded.Count>0 ? $" · {excluded.Count} 条排除规则" : "");
        }
        finally
        {
            while (objects.TryPop(out var obj)) Marshal.ReleaseComObject(obj);
        }
    }

    private static string? ServiceState()
    {
        var manager = OpenSCManagerW(null, null, 1);
        if (manager == 0) return "无法访问系统服务";
        try
        {
            var service = OpenServiceW(manager, "WSearch", 4);
            if (service == 0) return Marshal.GetLastWin32Error() == 1060 ? "未安装 Windows Search，可输入 / 浏览目录" : "无权查看 Windows Search";
            try
            {
                var status = new int[7];
                if (!QueryServiceStatus(service, status)) return "无法读取 Windows Search 状态";
                return status[1] == 4 ? null : "Windows Search 未运行，可输入 / 浏览目录";
            }
            finally { CloseServiceHandle(service); }
        }
        finally { CloseServiceHandle(manager); }
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint OpenSCManagerW(string? machine, string? database, int access);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern nint OpenServiceW(nint manager, string service, int access);
    [DllImport("advapi32.dll")]
    private static extern bool QueryServiceStatus(nint service, [Out] int[] status);
    [DllImport("advapi32.dll")]
    private static extern bool CloseServiceHandle(nint handle);
}
