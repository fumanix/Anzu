using System.Text.Json;
using System.Text.Json.Serialization;

namespace Redbrim.Core.Pinning;

public sealed record PinEntry(
    string Scope,
    string NormalizedQuery,
    string StableKey,
    string? DisplayTitle,
    DateTimeOffset PinnedAtUtc);

/// <summary>
/// Explicit user pin store: (scope, normalizedQuery) -> stableKey.
/// Atomically persists to %LOCALAPPDATA%\Redbrim\Settings\redbrim-pins.json via temp-file + bounded retry move.
/// </summary>
public sealed class RedbrimPinStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly int[] MoveRetryDelaysMs = [15, 40, 80];

    private readonly object _lock = new();
    private readonly string _filePath;
    private readonly Dictionary<PinKey, PinEntry> _entries = [];

    public RedbrimPinStore(string? customFilePath = null)
    {
        _filePath = string.IsNullOrWhiteSpace(customFilePath)
            ? GetDefaultFilePath()
            : customFilePath;
    }

    public string FilePath => _filePath;

    public static string GetDefaultFilePath() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Redbrim",
            "Settings",
            "redbrim-pins.json");

    public static string NormalizeScope(string? scope) =>
        string.IsNullOrWhiteSpace(scope) ? "global" : scope.Trim().ToLowerInvariant();

    public static string NormalizeQuery(string? query) =>
        string.IsNullOrWhiteSpace(query) ? string.Empty : query.Trim().ToLowerInvariant();

    public void Load()
    {
        lock (_lock)
        {
            _entries.Clear();
            if (!File.Exists(_filePath))
            {
                return;
            }

            try
            {
                string json = File.ReadAllText(_filePath);
                var doc = JsonSerializer.Deserialize<PinFileDocument>(json, JsonOptions);
                if (doc?.Entries is null)
                {
                    return;
                }

                foreach (var entry in doc.Entries)
                {
                    if (string.IsNullOrWhiteSpace(entry.StableKey) || string.IsNullOrWhiteSpace(entry.NormalizedQuery))
                    {
                        continue;
                    }

                    var normScope = NormalizeScope(entry.Scope);
                    var normQuery = NormalizeQuery(entry.NormalizedQuery);
                    var normalized = entry with { Scope = normScope, NormalizedQuery = normQuery };
                    _entries[new PinKey(normScope, normQuery)] = normalized;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // Corrupt or inaccessible pin file must never crash launcher startup.
                _entries.Clear();
            }
        }
    }

    public PinEntry Pin(string scope, string query, string stableKey, string? displayTitle = null, bool autoSave = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stableKey);
        string normScope = NormalizeScope(scope);
        string normQuery = NormalizeQuery(query);
        if (string.IsNullOrEmpty(normQuery))
        {
            throw new ArgumentException("Query cannot be empty when pinning a preferred result.", nameof(query));
        }

        lock (_lock)
        {
            var entry = new PinEntry(normScope, normQuery, stableKey, displayTitle, DateTimeOffset.UtcNow);
            _entries[new PinKey(normScope, normQuery)] = entry;
            if (autoSave)
            {
                SaveUnsafe();
            }

            return entry;
        }
    }

    public bool Unpin(string scope, string query, bool autoSave = true)
    {
        string normScope = NormalizeScope(scope);
        string normQuery = NormalizeQuery(query);

        lock (_lock)
        {
            bool removed = _entries.Remove(new PinKey(normScope, normQuery));
            if (removed && autoSave)
            {
                SaveUnsafe();
            }

            return removed;
        }
    }

    public bool UnpinIfMatches(string scope, string query, string stableKey, bool autoSave = true)
    {
        string normScope = NormalizeScope(scope);
        string normQuery = NormalizeQuery(query);

        lock (_lock)
        {
            var key = new PinKey(normScope, normQuery);
            if (_entries.TryGetValue(key, out var existing) &&
                string.Equals(existing.StableKey, stableKey, StringComparison.Ordinal))
            {
                _entries.Remove(key);
                if (autoSave)
                {
                    SaveUnsafe();
                }

                return true;
            }

            return false;
        }
    }

    public bool TryGetPinnedKey(string scope, string query, out string? stableKey)
    {
        string normScope = NormalizeScope(scope);
        string normQuery = NormalizeQuery(query);

        lock (_lock)
        {
            if (_entries.TryGetValue(new PinKey(normScope, normQuery), out var entry))
            {
                stableKey = entry.StableKey;
                return true;
            }

            stableKey = null;
            return false;
        }
    }

    public bool IsPinned(string scope, string query, string stableKey) =>
        TryGetPinnedKey(scope, query, out var existing) &&
        string.Equals(existing, stableKey, StringComparison.Ordinal);

    public IReadOnlyList<PinEntry> GetAllPins()
    {
        lock (_lock)
        {
            return _entries.Values
                .OrderByDescending(static e => e.PinnedAtUtc)
                .ToList();
        }
    }

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>
    /// Clears all in-memory pins AND ensures any pre-existing disk pin file is overwritten/cleared
    /// even if Load() had not yet been called.
    /// </summary>
    public int ClearAll(bool autoSave = true)
    {
        lock (_lock)
        {
            int count = _entries.Count;
            _entries.Clear();
            if (autoSave && (count > 0 || File.Exists(_filePath)))
            {
                SaveUnsafe();
            }

            return count;
        }
    }

    public void Save()
    {
        lock (_lock)
        {
            SaveUnsafe();
        }
    }

    private void SaveUnsafe()
    {
        string? directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var doc = new PinFileDocument(
            SchemaVersion: 1,
            UpdatedAtUtc: DateTimeOffset.UtcNow,
            Entries: _entries.Values
                .OrderBy(static e => e.Scope, StringComparer.Ordinal)
                .ThenBy(static e => e.NormalizedQuery, StringComparer.Ordinal)
                .ToList());

        string json = JsonSerializer.Serialize(doc, JsonOptions);
        string tempPath = $"{_filePath}.{Guid.NewGuid():N}.tmp";

        try
        {
            using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(fs))
            {
                writer.Write(json);
                writer.Flush();
                fs.Flush(flushToDisk: true);
            }

            MoveWithRetry(tempPath, _filePath);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // Best-effort cleanup of temp file
                }
            }
        }
    }

    private static void MoveWithRetry(string sourcePath, string destinationPath)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(sourcePath, destinationPath, overwrite: true);
                return;
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && attempt < MoveRetryDelaysMs.Length)
            {
                Thread.Sleep(MoveRetryDelaysMs[attempt]);
            }
        }
    }

    private readonly record struct PinKey(string Scope, string NormalizedQuery);

    private sealed record PinFileDocument(
        int SchemaVersion,
        DateTimeOffset UpdatedAtUtc,
        List<PinEntry> Entries);
}
