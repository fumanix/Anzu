using Redbrim.Core.Session;
using Xunit;

namespace Redbrim.Core.Tests;

public sealed class QuerySessionGateTests
{
    private static QueryCandidate Item(string key, double score, string source = "apps", bool pinned = false) =>
        new(key, $"Title-{key}", $"Sub-{key}", score, source, pinned);

    [Fact]
    public void InterleavedRevisionsAndStaleReleasesNeverExecuteTwice()
    {
        var gate = new QuerySessionGate();
        var random = new Random(719);
        for (var i=0; i<1500; i++)
        {
            var id = gate.BeginQuery("q");
            var first = Item("first",10);
            var last = Item("last",5);
            gate.ApplyBatch(id.SessionId,id.Generation,"apps",[first,last]);
            var ticket = gate.ArmExecution()!;
            Assert.False(gate.TryCommitExecution(ticket with { ExpectedIndex=1,StableKey="last" }).Accepted);
            var op = random.Next(7);
            switch (op)
            {
                case 0: gate.MoveSelection(1); break;
                case 1: gate.BeginQuery("next"); break;
                case 2: gate.StartNewSession(); break;
                case 3: gate.DisarmExecution(); break;
                case 4: gate.ApplyBatch(id.SessionId,id.Generation,"apps",[first with { Payload="changed" },last]); break;
                case 5: gate.ApplyBatch(id.SessionId,id.Generation,"files",[Item("late",1)]); break;
            }
            Assert.Equal(op==6,gate.TryCommitExecution(ticket).Accepted);
            Assert.False(gate.TryCommitExecution(ticket).Accepted);
        }
    }

    [Fact]
    public void StaleSessionAndStaleGenerationBatchesAreDropped()
    {
        var gate = new QuerySessionGate();
        var s1 = gate.StartNewSession().Stamp.SessionId;
        var g1 = gate.BeginQuery("ch");
        var g2 = gate.BeginQuery("chr");

        var staleGen = gate.ApplyBatch(s1, g1.Generation, "apps", [Item("chrome-old", 100)]);
        Assert.False(staleGen.Accepted);
        Assert.Equal("stale_generation", staleGen.DropReason);
        Assert.Empty(gate.CurrentSnapshot.Items);

        var ok = gate.ApplyBatch(s1, g2.Generation, "apps", [Item("chrome", 100)]);
        Assert.True(ok.Accepted);
        Assert.Single(ok.Snapshot.Items);

        var s2 = gate.StartNewSession().Stamp.SessionId;
        Assert.NotEqual(s1, s2);
        var staleSession = gate.ApplyBatch(s1, g2.Generation, "files", [Item("doc", 200)]);
        Assert.False(staleSession.Accepted);
        Assert.Equal("stale_session", staleSession.DropReason);
        Assert.Empty(gate.CurrentSnapshot.Items);
    }

    [Fact]
    public void SlowSourceBatchDoesNotHijackUserAnchoredSelection()
    {
        var gate = new QuerySessionGate();
        var stamp = gate.BeginQuery("code");

        gate.ApplyBatch(stamp.SessionId, stamp.Generation, "apps", [
            Item("vscode", 90, "apps"),
            Item("code-insiders", 80, "apps")
        ]);

        var afterMove = gate.MoveSelection(+1);
        Assert.Equal(1, afterMove.SelectedIndex);
        Assert.True(afterMove.IsUserAnchored);
        Assert.Equal("code-insiders", afterMove.AnchoredKey);

        var afterSlow = gate.ApplyBatch(stamp.SessionId, stamp.Generation, "files", [
            Item("code-handbook", 999, "files")
        ], isFinalBatch: true);

        Assert.True(afterSlow.Accepted);
        Assert.Equal("code-handbook", afterSlow.Snapshot.Items[0].StableKey);
        Assert.Equal(2, afterSlow.Snapshot.SelectedIndex);
        Assert.Equal("code-insiders", afterSlow.Snapshot.SelectedItem?.StableKey);
    }

    [Fact]
    public void PinnedKeyPersistsAcrossSubsequentBatchesPassingNullPin()
    {
        var gate = new QuerySessionGate();
        var stamp = gate.BeginQuery("c");

        var b1 = gate.ApplyBatch(
            stamp.SessionId,
            stamp.Generation,
            "apps",
            [Item("chrome", 500, "apps"), Item("cursor", 100, "apps")],
            pinnedStableKey: "cursor");

        Assert.True(b1.Accepted);
        Assert.Equal("cursor", b1.Snapshot.Items[0].StableKey);
        Assert.True(b1.Snapshot.Items[0].IsPinned);

        // Slow batch 2 arrives with pinnedStableKey = null; "cursor" MUST remain pinned at index 0!
        var b2 = gate.ApplyBatch(
            stamp.SessionId,
            stamp.Generation,
            "files",
            [Item("contract.docx", 9999, "files")],
            isFinalBatch: true,
            pinnedStableKey: null);

        Assert.True(b2.Accepted);
        Assert.Equal("cursor", b2.Snapshot.Items[0].StableKey);
        Assert.True(b2.Snapshot.Items[0].IsPinned);
        Assert.Equal("contract.docx", b2.Snapshot.Items[1].StableKey);
    }

    [Fact]
    public void CallerMutatingInputListAfterApplyBatchDoesNotCorruptSnapshot()
    {
        var gate = new QuerySessionGate();
        var stamp = gate.BeginQuery("wx");
        var mutable = new List<QueryCandidate> { Item("wechat", 100, "apps") };

        gate.ApplyBatch(stamp.SessionId, stamp.Generation, "apps", mutable);
        mutable.Clear();
        mutable.Add(Item("hijacked", 999, "apps"));

        var b2 = gate.ApplyBatch(stamp.SessionId, stamp.Generation, "files", [Item("wx.txt", 10, "files")]);
        Assert.Contains(b2.Snapshot.Items, x => x.StableKey == "wechat");
        Assert.DoesNotContain(b2.Snapshot.Items, x => x.StableKey == "hijacked");
    }

    [Fact]
    public void AnchoredItemDisappearingClearsSelectionInsteadOfFallingBackToIndexZero()
    {
        var gate = new QuerySessionGate();
        var stamp = gate.BeginQuery("app");

        gate.ApplyBatch(stamp.SessionId, stamp.Generation, "apps", [
            Item("alpha", 100, "apps"),
            Item("beta", 80, "apps")
        ]);

        gate.MoveSelection(+1); // User explicitly anchors "beta"
        Assert.Equal("beta", gate.CurrentSnapshot.SelectedItem?.StableKey);

        // Subsequent update for "apps" removes "beta", leaving only "alpha"
        var afterDrop = gate.ApplyBatch(stamp.SessionId, stamp.Generation, "apps", [
            Item("alpha", 100, "apps")
        ]);

        // Anti-misexecution contract: SelectedIndex MUST be -1, never silently fall back to "alpha"
        Assert.Equal(-1, afterDrop.Snapshot.SelectedIndex);
        Assert.Null(afterDrop.Snapshot.SelectedItem);
        Assert.Null(gate.ArmExecution());

        // User can explicitly press Down to re-select index 0
        var reselected = gate.MoveSelection(+1);
        Assert.Equal(0, reselected.SelectedIndex);
        Assert.Equal("alpha", reselected.SelectedItem?.StableKey);
    }

    [Fact]
    public void PreferredRestoreKeyHighlightsExpectedChildUntilUserMoves()
    {
        var gate = new QuerySessionGate();
        var stamp = gate.BeginQuery("D:\\", preferredRestoreKey: "D:\\dev");

        var b1 = gate.ApplyBatch(stamp.SessionId, stamp.Generation, "dir", [
            Item("D:\\aaa", 100, "dir"),
            Item("D:\\dev", 90, "dir"),
            Item("D:\\zzz", 80, "dir")
        ]);

        Assert.Equal(1, b1.Snapshot.SelectedIndex);
        Assert.Equal("D:\\dev", b1.Snapshot.SelectedItem?.StableKey);
    }

    [Fact]
    public void ArmAndCommitPreventsSeeAOpenBWhenLateBatchMutatesList()
    {
        var gate = new QuerySessionGate();
        var stamp = gate.BeginQuery("not");

        gate.ApplyBatch(stamp.SessionId, stamp.Generation, "apps", [
            Item("notepad", 80, "apps")
        ]);

        var ticket = gate.ArmExecution();
        Assert.NotNull(ticket);
        Assert.Equal("notepad", ticket!.StableKey);

        gate.ApplyBatch(stamp.SessionId, stamp.Generation, "files", [
            Item("notion", 500, "files")
        ]);

        var commit = gate.TryCommitExecution(ticket);
        Assert.False(commit.Accepted);
        Assert.Equal(CommitFailureReason.RevisionChanged, commit.FailureReason);
        Assert.Null(commit.Target);
    }

    [Fact]
    public void DisarmExecutionInvalidatesArmedTicket()
    {
        var gate = new QuerySessionGate();
        var stamp = gate.BeginQuery("wx");
        gate.ApplyBatch(stamp.SessionId, stamp.Generation, "apps", [Item("wechat", 100)]);

        var ticket = gate.ArmExecution();
        Assert.NotNull(ticket);

        gate.DisarmExecution();
        var commit = gate.TryCommitExecution(ticket!);
        Assert.False(commit.Accepted);
        Assert.Equal(CommitFailureReason.NoArmedTicket, commit.FailureReason);
    }

    [Fact]
    public void ArmAndCommitSucceedsOnceAndRejectsReplay()
    {
        var gate = new QuerySessionGate();
        var stamp = gate.BeginQuery("wx");

        gate.ApplyBatch(stamp.SessionId, stamp.Generation, "apps", [
            Item("wechat", 100),
            Item("wecom", 90)
        ]);

        var ticket = gate.ArmExecution(explicitIndex: 1);
        Assert.NotNull(ticket);
        Assert.Equal("wecom", ticket!.StableKey);

        var first = gate.TryCommitExecution(ticket);
        Assert.True(first.Accepted);
        Assert.Equal(CommitFailureReason.None, first.FailureReason);
        Assert.Equal("wecom", first.Target?.StableKey);

        var replay = gate.TryCommitExecution(ticket);
        Assert.False(replay.Accepted);
        Assert.Equal(CommitFailureReason.AlreadyConsumed, replay.FailureReason);
    }

    [Fact]
    public void BeginQueryInvalidatesPreviouslyArmedTicket()
    {
        var gate = new QuerySessionGate();
        var stamp = gate.BeginQuery("a");
        gate.ApplyBatch(stamp.SessionId, stamp.Generation, "apps", [Item("appA", 10)]);
        var ticket = gate.ArmExecution()!;

        gate.BeginQuery("ab");
        var commit = gate.TryCommitExecution(ticket);
        Assert.False(commit.Accepted);
        Assert.Equal(CommitFailureReason.GenerationStale, commit.FailureReason);
    }

    [Fact]
    public async Task ConcurrentStressMaintainsMonotonicInvariantsWithoutExceptions()
    {
        var gate = new QuerySessionGate();
        var session = gate.StartNewSession().Stamp.SessionId;
        var cts = new CancellationTokenSource();

        var writerTasks = Enumerable.Range(0, 4).Select(worker => Task.Run(() =>
        {
            for (int i = 0; i < 200; i++)
            {
                var snap = gate.CurrentSnapshot;
                gate.ApplyBatch(
                    session,
                    snap.Stamp.Generation,
                    $"src-{worker}",
                    [Item($"k-{worker}-{i}", 100 + worker, $"src-{worker}")]);
                if (i % 5 == 0)
                {
                    gate.MoveSelection(1);
                }
            }
        }, cts.Token)).ToArray();

        var queryTask = Task.Run(() =>
        {
            for (int q = 0; q < 100; q++)
            {
                gate.BeginQuery($"q{q}", pinnedStableKey: "k-0-10");
                var ticket = gate.ArmExecution();
                if (ticket is not null)
                {
                    var commit = gate.TryCommitExecution(ticket);
                    if (commit.Accepted)
                    {
                        Assert.Equal(ticket.StableKey, commit.Target?.StableKey);
                    }
                }
            }
        }, cts.Token);

        await Task.WhenAll(writerTasks.Append(queryTask));

        var final = gate.CurrentSnapshot;
        Assert.Equal(session, final.Stamp.SessionId);
        Assert.Equal(100, final.Stamp.Generation);
    }
}
