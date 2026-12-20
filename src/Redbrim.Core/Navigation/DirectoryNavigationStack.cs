namespace Redbrim.Core.Navigation;

public sealed record DirectoryBreadcrumbFrame(
    string ParentDirectory,
    string SelectedChildKey);

public sealed record BackspaceNavigationResult(
    bool Handled,
    string? TargetDirectory,
    string? RestoreChildKey);

/// <summary>
/// Pure, zero-WPF Alfred-style directory navigation stack supporting '/', '~', 'C:\', 'D:\...'
/// drill-down breadcrumbs and Backspace boundary pop with previously-selected child restoration.
/// </summary>
public sealed class DirectoryNavigationStack
{
    private readonly object _lock = new();
    private readonly Stack<DirectoryBreadcrumbFrame> _frames = new();
    private readonly string _userProfileDir;
    private readonly string _defaultRootDir;

    public DirectoryNavigationStack(string? userProfileDir = null, string? defaultRootDir = null)
    {
        string profile = string.IsNullOrWhiteSpace(userProfileDir)
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            : userProfileDir;

        _userProfileDir = EnsureTrailingBackslash(NormalizeSlashes(profile));
        _defaultRootDir = string.IsNullOrWhiteSpace(defaultRootDir)
            ? GetSystemDriveRoot(_userProfileDir)
            : EnsureTrailingBackslash(NormalizeSlashes(defaultRootDir));
    }

    public int Depth
    {
        get
        {
            lock (_lock)
            {
                return _frames.Count;
            }
        }
    }

    public DirectoryBreadcrumbFrame? Peek()
    {
        lock (_lock)
        {
            return _frames.Count > 0 ? _frames.Peek() : null;
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _frames.Clear();
        }
    }

    /// <summary>
    /// Returns true if the raw query represents a directory navigation path:
    /// '/', '~', '~\...', '~/...', 'C:\...', 'C:/...', or '\\server\share\...'.
    /// </summary>
    public static bool IsDirectoryPathQuery(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return false;
        }

        string s = query.Trim();
        if (s is "/" or "\\" or "~" or "~/" or "~\\")
        {
            return true;
        }

        if (s.StartsWith("~\\", StringComparison.Ordinal) || s.StartsWith("~/", StringComparison.Ordinal))
        {
            return true;
        }

        if (s.Length >= 3 && char.IsLetter(s[0]) && s[1] == ':' && (s[2] == '\\' || s[2] == '/'))
        {
            return true;
        }

        if (s.StartsWith(@"\\", StringComparison.Ordinal) && s.Length > 2)
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// Resolves '/', '~', and forward slashes into a canonical Windows path.
    /// Does not require the path to exist on disk.
    /// </summary>
    public string ResolveQueryPath(string rawQuery)
    {
        if (string.IsNullOrWhiteSpace(rawQuery))
        {
            return string.Empty;
        }

        string s = rawQuery.Trim();
        if (s is "/" or "\\")
        {
            return _defaultRootDir;
        }

        if (s == "~")
        {
            return _userProfileDir;
        }

        if (s.StartsWith("~\\", StringComparison.Ordinal) || s.StartsWith("~/", StringComparison.Ordinal))
        {
            string rest = NormalizeSlashes(s[2..]).TrimStart('\\');
            return string.IsNullOrEmpty(rest) ? _userProfileDir : _userProfileDir + rest;
        }

        return NormalizeSlashes(s);
    }

    /// <summary>
    /// Returns true if the query ends at a directory separator boundary (e.g. 'D:\dev\works\' or '~/',
    /// NOT bare single-char '~' / '/' / '\' and NOT while typing a filter segment like 'D:\dev\wor').
    /// </summary>
    public bool IsAtDirectoryBoundary(string? rawQuery)
    {
        if (!IsDirectoryPathQuery(rawQuery))
        {
            return false;
        }

        string s = rawQuery!.Trim();
        if (s is "/" or "\\" or "~")
        {
            return false;
        }

        return s.EndsWith('\\') || s.EndsWith('/');
    }

    /// <summary>
    /// Returns true when Backspace at caret-end should pop up to a parent directory rather than
    /// deleting a single character from the query box.
    /// </summary>
    public bool CanPopOnBackspace(string? currentQuery)
    {
        if (!IsAtDirectoryBoundary(currentQuery))
        {
            return false;
        }

        string resolved = EnsureTrailingBackslash(ResolveQueryPath(currentQuery!));
        return GetParentDirectory(resolved) is not null;
    }

    /// <summary>
    /// Computes the canonical parent directory (with trailing backslash) of a Windows path,
    /// or null if already at drive/UNC root (e.g. 'C:\').
    /// </summary>
    public static string? GetParentDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        string normalized = NormalizeSlashes(path.Trim());
        if (IsDriveRoot(normalized))
        {
            return null;
        }

        string withoutTrailing = normalized.TrimEnd('\\');
        if (withoutTrailing.Length <= 2 && withoutTrailing.EndsWith(':'))
        {
            return null;
        }

        // Handle UNC root (\\server\share)
        if (withoutTrailing.StartsWith(@"\\", StringComparison.Ordinal))
        {
            string uncBody = withoutTrailing[2..];
            int firstSlash = uncBody.IndexOf('\\');
            if (firstSlash < 0)
            {
                return null;
            }

            int lastSlash = uncBody.LastIndexOf('\\');
            if (lastSlash == firstSlash)
            {
                // Already at \\server\share
                return null;
            }

            return @"\\" + uncBody[..(lastSlash + 1)];
        }

        int sepIdx = withoutTrailing.LastIndexOf('\\');
        if (sepIdx < 0)
        {
            return null;
        }

        return withoutTrailing[..(sepIdx + 1)];
    }

    /// <summary>
    /// Records drilling down from parentDirectory into a child directory represented by selectedChildKey.
    /// </summary>
    public void PushDrillDown(string parentDirectory, string selectedChildKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(parentDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(selectedChildKey);

        string canonicalParent = EnsureTrailingBackslash(ResolveQueryPath(parentDirectory));
        lock (_lock)
        {
            if (_frames.Count > 0 &&
                string.Equals(_frames.Peek().ParentDirectory, canonicalParent, StringComparison.OrdinalIgnoreCase))
            {
                _frames.Pop();
            }

            _frames.Push(new DirectoryBreadcrumbFrame(canonicalParent, selectedChildKey));
        }
    }

    /// <summary>
    /// Handles Backspace when caret is at the end of a directory boundary query.
    /// Pops the parent frame (if matching) and returns the target parent directory plus the
    /// child StableKey that should be re-highlighted.
    /// </summary>
    public BackspaceNavigationResult TryPopOnBackspace(string? currentQuery)
    {
        if (!IsAtDirectoryBoundary(currentQuery))
        {
            return new BackspaceNavigationResult(false, null, null);
        }

        string resolved = EnsureTrailingBackslash(ResolveQueryPath(currentQuery!));
        string? parent = GetParentDirectory(resolved);
        if (parent is null)
        {
            return new BackspaceNavigationResult(false, null, null);
        }

        lock (_lock)
        {
            while (_frames.Count > 0)
            {
                var top = _frames.Peek();
                if (string.Equals(top.ParentDirectory, parent, StringComparison.OrdinalIgnoreCase))
                {
                    _frames.Pop();
                    return new BackspaceNavigationResult(true, parent, top.SelectedChildKey);
                }

                // If the stack contains deeper stale frames from an unrelated manual path edit,
                // unwind only if top is strictly deeper than parent; otherwise stop to preserve ancestor history.
                if (top.ParentDirectory.StartsWith(parent, StringComparison.OrdinalIgnoreCase))
                {
                    _frames.Pop();
                }
                else
                {
                    break;
                }
            }
        }

        // Still return parent cleanly with inferred child folder path as fallback restore hint.
        return new BackspaceNavigationResult(true, parent, resolved.TrimEnd('\\'));
    }

    private static string NormalizeSlashes(string path) => path.Replace('/', '\\');

    private static string EnsureTrailingBackslash(string path) =>
        path.EndsWith('\\') ? path : path + '\\';

    private static bool IsDriveRoot(string path) =>
        path.Length == 3 && char.IsLetter(path[0]) && path[1] == ':' && path[2] == '\\';

    private static string GetSystemDriveRoot(string profileDir)
    {
        if (profileDir.Length >= 3 && char.IsLetter(profileDir[0]) && profileDir[1] == ':')
        {
            return $"{char.ToUpperInvariant(profileDir[0])}:\\";
        }

        return @"C:\";
    }
}
