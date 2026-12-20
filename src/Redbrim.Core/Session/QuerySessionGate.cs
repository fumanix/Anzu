namespace Redbrim.Core.Session;

/// <summary>
/// Monotonic identity for a query view state:
/// SessionId isolates activation windows; Generation isolates each keystroke/query;
/// Revision increments on every visible list/selection mutation within the same Generation.
/// </summary>
public readonly record struct QueryStamp(Guid SessionId, long Generation, long Revision);

public sealed record QueryCandidate(
    string StableKey,
    string Title,
    string Subtitle,
    double BaseScore,
    string SourceId,
    bool IsPinned = false,
    object? Payload = null);

public sealed record ResultSnapshot(
    QueryStamp Stamp,
    string RawQuery,
    IReadOnlyList<QueryCandidate> Items,
    int SelectedIndex,
    string? AnchoredKey,
    bool IsUserAnchored,
    bool IsComplete)
{
    public QueryCandidate? SelectedItem =>
        SelectedIndex >= 0 && SelectedIndex < Items.Count ? Items[SelectedIndex] : null;
}

public sealed record BatchApplyResult(
    bool Accepted,
    ResultSnapshot Snapshot,
    string? DropReason = null);

public sealed record ExecutionTicket(
    Guid TicketId,
    QueryStamp Stamp,
    string StableKey,
    int ExpectedIndex,
    DateTimeOffset ArmedAtUtc);

public enum CommitFailureReason
{
    None = 0,
    NoArmedTicket,
    TicketMismatch,
    AlreadyConsumed,
    SessionMismatch,
    GenerationStale,
    RevisionChanged,
    SelectionEmpty,
    TargetMismatch
}

public sealed record CommitResult(
    bool Accepted,
    CommitFailureReason FailureReason,
    QueryCandidate? Target);

/// <summary>
/// Thread-safe, zero-WPF query session gate that prevents stale async batches from overwriting
/// newer keystrokes, prevents slow sources from hijacking a user-anchored selection, preserves
/// generation-level pinned keys across multi-batch arrivals, and enforces an Arm/Commit execution
/// ticket so "see A, open B" races are structurally impossible.
/// </summary>
public sealed class QuerySessionGate
{
    private readonly object _lock = new();
    private readonly Dictionary<string, IReadOnlyList<QueryCandidate>> _sourceBuckets = new(StringComparer.Ordinal);
    private readonly HashSet<Guid> _consumedTickets = [];

    private Guid _sessionId;
    private long _generation;
    private long _revision;
    private string _rawQuery = string.Empty;
    private string? _generationPinnedKey;
    private string? _preferredRestoreKey;
    private IReadOnlyList<QueryCandidate> _items = [];
    private int _selectedIndex = -1;
    private string? _anchoredKey;
    private bool _isUserAnchored;
    private bool _anchorLost;
    private bool _isComplete;
    private ExecutionTicket? _armedTicket;

    public QuerySessionGate()
    {
        _sessionId = Guid.NewGuid();
    }

    public ResultSnapshot CurrentSnapshot
    {
        get
        {
            lock (_lock)
            {
                return BuildSnapshotUnsafe();
            }
        }
    }

    /// <summary>
    /// Begins a brand-new activation session (e.g. launcher window shown/hidden).
    /// Invalidates all previous sessions, generations, and armed execution tickets.
    /// </summary>
    public ResultSnapshot StartNewSession()
    {
        lock (_lock)
        {
            _sessionId = Guid.NewGuid();
            _generation = 0;
            _revision = 0;
            _rawQuery = string.Empty;
            _generationPinnedKey = null;
            _preferredRestoreKey = null;
            _sourceBuckets.Clear();
            _items = [];
            _selectedIndex = -1;
            _anchoredKey = null;
            _isUserAnchored = false;
            _anchorLost = false;
            _isComplete = true;
            _armedTicket = null;
            _consumedTickets.Clear();
            return BuildSnapshotUnsafe();
        }
    }

    /// <summary>
    /// Starts a new query generation within the current session.
    /// Optional pinnedStableKey persists across all batches of this generation;
    /// optional preferredRestoreKey highlights a specific child item (e.g. after directory Backspace)
    /// until the user manually moves selection.
    /// </summary>
    public QueryStamp BeginQuery(
        string? rawQuery,
        string? pinnedStableKey = null,
        string? preferredRestoreKey = null)
    {
        lock (_lock)
        {
            _generation++;
            _revision = 0;
            _rawQuery = rawQuery ?? string.Empty;
            _generationPinnedKey = string.IsNullOrWhiteSpace(pinnedStableKey) ? null : pinnedStableKey;
            _preferredRestoreKey = string.IsNullOrWhiteSpace(preferredRestoreKey) ? null : preferredRestoreKey;
            _sourceBuckets.Clear();
            _items = [];
            _selectedIndex = -1;
            _anchoredKey = null;
            _isUserAnchored = false;
            _anchorLost = false;
            _isComplete = string.IsNullOrEmpty(_rawQuery);
            _armedTicket = null;
            return new QueryStamp(_sessionId, _generation, _revision);
        }
    }

    /// <summary>
    /// Applies a plugin/source result batch if and only if (sessionId, generation) matches current active query.
    /// Stale batches are dropped deterministically.
    /// - pinnedStableKey (if provided) is persisted for the entire generation so subsequent batches passing null never drop the pin.
    /// - If the user manually anchored a row and that row disappears in a later batch, SelectedIndex becomes -1
    ///   (clears selection instead of silently activating row 0).
    /// </summary>
    public BatchApplyResult ApplyBatch(
        Guid sessionId,
        long generation,
        string sourceId,
        IReadOnlyList<QueryCandidate> sourceItems,
        bool isFinalBatch = false,
        string? pinnedStableKey = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        ArgumentNullException.ThrowIfNull(sourceItems);

        lock (_lock)
        {
            if (sessionId != _sessionId)
            {
                return new BatchApplyResult(false, BuildSnapshotUnsafe(), "stale_session");
            }

            if (generation != _generation)
            {
                return new BatchApplyResult(false, BuildSnapshotUnsafe(), "stale_generation");
            }

            if (!string.IsNullOrWhiteSpace(pinnedStableKey))
            {
                _generationPinnedKey = pinnedStableKey;
            }

            // Defensive copy so caller mutations after ApplyBatch cannot corrupt internal state.
            _sourceBuckets[sourceId] = [.. sourceItems];

            var merged = MergeAndSortUnsafe(_generationPinnedKey);
            var previousItems = _items;
            var previousSelectedIndex = _selectedIndex;
            var previousComplete = _isComplete;

            _items = merged;
            _isComplete = _isComplete || isFinalBatch;

            if (_items.Count == 0)
            {
                _selectedIndex = -1;
                if (_isUserAnchored)
                {
                    _anchorLost = true;
                }
                else
                {
                    _anchoredKey = null;
                }
            }
            else if (_isUserAnchored && !string.IsNullOrEmpty(_anchoredKey))
            {
                var anchorIdx = FindIndexByKeyUnsafe(_anchoredKey);
                if (anchorIdx >= 0)
                {
                    _selectedIndex = anchorIdx;
                    _anchorLost = false;
                }
                else
                {
                    // Anti-misexecution contract (spec §4.1):
                    // NEVER silently fall back to index 0 when the user-anchored target disappears;
                    // clear selection (-1) so Enter cannot fire an unintended substitute item.
                    _selectedIndex = -1;
                    _anchorLost = true;
                }
            }
            else if (_anchorLost)
            {
                // Keep selection cleared until user explicitly re-selects or starts a new query.
                _selectedIndex = -1;
            }
            else if (!string.IsNullOrEmpty(_preferredRestoreKey))
            {
                var restoreIdx = FindIndexByKeyUnsafe(_preferredRestoreKey);
                if (restoreIdx >= 0)
                {
                    _selectedIndex = restoreIdx;
                    _anchoredKey = _items[restoreIdx].StableKey;
                }
                else
                {
                    _selectedIndex = 0;
                    _anchoredKey = _items[0].StableKey;
                }
            }
            else
            {
                _selectedIndex = 0;
                _anchoredKey = _items[0].StableKey;
            }

            bool listChanged = !AreSameOrderAndKeys(previousItems, _items) || previousSelectedIndex != _selectedIndex;
            if (listChanged || previousComplete != _isComplete)
            {
                _revision++;
                if (listChanged)
                {
                    // Any change to list ordering or selected target invalidates an un-committed execution ticket.
                    _armedTicket = null;
                }
            }

            return new BatchApplyResult(true, BuildSnapshotUnsafe());
        }
    }

    /// <summary>
    /// Moves selection by delta (e.g. +1 Down, -1 Up) with cyclic wrap, anchoring the user's chosen item.
    /// </summary>
    public ResultSnapshot MoveSelection(int delta)
    {
        lock (_lock)
        {
            if (_items.Count == 0)
            {
                return BuildSnapshotUnsafe();
            }

            int nextIndex;
            if (_selectedIndex < 0)
            {
                nextIndex = delta >= 0 ? 0 : _items.Count - 1;
            }
            else
            {
                nextIndex = ((_selectedIndex + delta) % _items.Count + _items.Count) % _items.Count;
            }

            SetUserAnchorUnsafe(nextIndex);
            return BuildSnapshotUnsafe();
        }
    }

    /// <summary>
    /// Selects a specific row index explicitly and anchors it as user-chosen.
    /// </summary>
    public ResultSnapshot SelectIndex(int index)
    {
        lock (_lock)
        {
            if (index < 0 || index >= _items.Count)
            {
                return BuildSnapshotUnsafe();
            }

            SetUserAnchorUnsafe(index);
            return BuildSnapshotUnsafe();
        }
    }

    /// <summary>
    /// Selects a specific item by StableKey if present and anchors it as user-chosen.
    /// </summary>
    public ResultSnapshot SelectByKey(string stableKey)
    {
        lock (_lock)
        {
            var idx = FindIndexByKeyUnsafe(stableKey);
            if (idx >= 0)
            {
                SetUserAnchorUnsafe(idx);
            }

            return BuildSnapshotUnsafe();
        }
    }

    /// <summary>
    /// Arms an execution ticket bound to the exact current Stamp and target item (or explicit index for Alt+1..8).
    /// Returns null if the target index is empty/out of range (including when selection was cleared to -1).
    /// </summary>
    public ExecutionTicket? ArmExecution(int? explicitIndex = null)
    {
        lock (_lock)
        {
            int targetIndex = explicitIndex ?? _selectedIndex;
            if (targetIndex < 0 || targetIndex >= _items.Count)
            {
                _armedTicket = null;
                return null;
            }

            var target = _items[targetIndex];
            var ticket = new ExecutionTicket(
                TicketId: Guid.NewGuid(),
                Stamp: new QueryStamp(_sessionId, _generation, _revision),
                StableKey: target.StableKey,
                ExpectedIndex: targetIndex,
                ArmedAtUtc: DateTimeOffset.UtcNow);

            _armedTicket = ticket;
            return ticket;
        }
    }

    /// <summary>
    /// Cancels any currently armed ticket (e.g. window deactivated or Esc pressed).
    /// </summary>
    public void DisarmExecution()
    {
        lock (_lock)
        {
            _armedTicket = null;
        }
    }

    /// <summary>
    /// Verifies and atomically consumes an ExecutionTicket. Rejects if session, generation, revision,
    /// or target identity drifted between Arm and Commit.
    /// </summary>
    public CommitResult TryCommitExecution(ExecutionTicket ticket)
    {
        ArgumentNullException.ThrowIfNull(ticket);

        lock (_lock)
        {
            if (_consumedTickets.Contains(ticket.TicketId))
            {
                return new CommitResult(false, CommitFailureReason.AlreadyConsumed, null);
            }

            if (ticket.Stamp.SessionId != _sessionId)
            {
                return new CommitResult(false, CommitFailureReason.SessionMismatch, null);
            }

            if (ticket.Stamp.Generation != _generation)
            {
                return new CommitResult(false, CommitFailureReason.GenerationStale, null);
            }

            if (ticket.Stamp.Revision != _revision)
            {
                return new CommitResult(false, CommitFailureReason.RevisionChanged, null);
            }

            if (_armedTicket is null)
            {
                return new CommitResult(false, CommitFailureReason.NoArmedTicket, null);
            }

            if (_armedTicket != ticket)
            {
                return new CommitResult(false, CommitFailureReason.TicketMismatch, null);
            }

            if (ticket.ExpectedIndex < 0 || ticket.ExpectedIndex >= _items.Count)
            {
                _armedTicket = null;
                return new CommitResult(false, CommitFailureReason.SelectionEmpty, null);
            }

            var actual = _items[ticket.ExpectedIndex];
            if (!string.Equals(actual.StableKey, ticket.StableKey, StringComparison.Ordinal))
            {
                _armedTicket = null;
                return new CommitResult(false, CommitFailureReason.TargetMismatch, null);
            }

            _armedTicket = null;
            _consumedTickets.Add(ticket.TicketId);
            return new CommitResult(true, CommitFailureReason.None, actual);
        }
    }

    private void SetUserAnchorUnsafe(int index)
    {
        var newKey = _items[index].StableKey;
        bool changed = _selectedIndex != index || !_isUserAnchored || _anchorLost || !string.Equals(_anchoredKey, newKey, StringComparison.Ordinal);
        _selectedIndex = index;
        _anchoredKey = newKey;
        _isUserAnchored = true;
        _anchorLost = false;
        _preferredRestoreKey = null;
        if (changed)
        {
            _revision++;
            _armedTicket = null;
        }
    }

    private List<QueryCandidate> MergeAndSortUnsafe(string? pinnedStableKey)
    {
        var deduped = new Dictionary<string, QueryCandidate>(StringComparer.Ordinal);

        foreach (var bucket in _sourceBuckets.Values)
        {
            foreach (var rawItem in bucket)
            {
                bool isPinned = rawItem.IsPinned ||
                    (!string.IsNullOrEmpty(pinnedStableKey) &&
                     string.Equals(rawItem.StableKey, pinnedStableKey, StringComparison.Ordinal));

                var item = isPinned != rawItem.IsPinned ? rawItem with { IsPinned = true } : rawItem;

                if (!deduped.TryGetValue(item.StableKey, out var existing) ||
                    (item.IsPinned && !existing.IsPinned) ||
                    (item.IsPinned == existing.IsPinned && item.BaseScore > existing.BaseScore))
                {
                    deduped[item.StableKey] = item;
                }
            }
        }

        var list = deduped.Values.ToList();
        list.Sort(static (a, b) =>
        {
            int pinCmp = b.IsPinned.CompareTo(a.IsPinned);
            if (pinCmp != 0) return pinCmp;

            int scoreCmp = b.BaseScore.CompareTo(a.BaseScore);
            if (scoreCmp != 0) return scoreCmp;

            return StringComparer.Ordinal.Compare(a.StableKey, b.StableKey);
        });

        return list;
    }

    private int FindIndexByKeyUnsafe(string stableKey)
    {
        for (int i = 0; i < _items.Count; i++)
        {
            if (string.Equals(_items[i].StableKey, stableKey, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private static bool AreSameOrderAndKeys(IReadOnlyList<QueryCandidate> a, IReadOnlyList<QueryCandidate> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (a[i] != b[i])
            {
                return false;
            }
        }

        return true;
    }

    private ResultSnapshot BuildSnapshotUnsafe() =>
        new(
            Stamp: new QueryStamp(_sessionId, _generation, _revision),
            RawQuery: _rawQuery,
            Items: _items,
            SelectedIndex: _selectedIndex,
            AnchoredKey: _anchoredKey,
            IsUserAnchored: _isUserAnchored,
            IsComplete: _isComplete);
}
