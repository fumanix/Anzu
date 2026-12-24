using System.IO;
using System.Windows;

namespace Ray.App;

internal static class ProfileMigration
{
    internal static void Offer(string target)
    {
        try
        {
            TryMove(target, () => MessageBox.Show(
                "检测到旧版 Anzu 的本地数据。请先退出旧版。\n\n是否将原数据目录重命名为 Ray？快捷键、搜索记录、翻译凭据和外部插件会一起迁移。旧版将不再使用这份数据。\n\n选择“否”会保留原目录，Ray 将使用新配置。",
                "迁移到 Ray", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show("未能迁移旧版数据。请退出旧版，检查本地数据目录及权限。原目录已保留。",
                "Ray", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // A same-parent directory rename keeps encrypted blobs intact and never merges profiles.
    internal static bool TryMove(string target, Func<bool> confirm)
    {
        if (Path.Exists(target)) return false;
        var source = Path.Combine(Path.GetDirectoryName(target)!, "Anzu");
        if (!Directory.Exists(source) || File.GetAttributes(source).HasFlag(FileAttributes.ReparsePoint)) return false;
        if (!File.Exists(Path.Combine(source, "settings", "Options.json")) &&
            !File.Exists(Path.Combine(source, "state", "Usage.json")) &&
            !Directory.Exists(Path.Combine(source, "plugins")) &&
            !Directory.EnumerateFiles(source, "translator*.dpapi").Any()) return false;
        if (!confirm())
        {
            Directory.CreateDirectory(target);
            return false;
        }
        Directory.Move(source, target);
        return true;
    }
}
