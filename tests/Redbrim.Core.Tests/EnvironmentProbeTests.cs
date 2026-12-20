using Redbrim.Core.Diagnostics;
using Xunit;

namespace Redbrim.Core.Tests;

public sealed class EnvironmentProbeTests
{
    private sealed class FakeProcessProbe(params string[] names) : IProcessProbe
    {
        public IReadOnlyCollection<string> GetRunningProcessNames() => names;
    }

    private sealed class FakeServiceProbe(WindowsServiceState state) : IServiceProbe
    {
        public WindowsServiceState QueryServiceState(string serviceName) => state;
    }

    private sealed class FakeFileProbe(bool exists) : IFileExistsProbe
    {
        public bool FileExists(string path) => exists;
    }

    [Fact]
    public void DetectsListaryCoexistenceWithWindowsSearchAndNoEverything()
    {
        var probe = new EnvironmentProbe(
            new FakeProcessProbe("explorer", "Listary", "ListaryService"),
            new FakeServiceProbe(WindowsServiceState.Running),
            new FakeFileProbe(false));

        var snap = probe.Probe();
        Assert.True(snap.IsListaryRunning);
        Assert.Contains("Listary", snap.DetectedListaryProcesses);
        Assert.Equal(ListaryCoexistenceRecommendation.PeacefulCoexistence, snap.CoexistenceRecommendation);
        Assert.Equal(WindowsServiceState.Running, snap.WindowsSearchServiceState);
        Assert.Equal(EverythingAvailability.NotDetected, snap.EverythingStatus);
        Assert.Equal(FileSearchCoverageLevel.StandardWindowsSearch, snap.CoverageLevel);
    }

    [Fact]
    public void DetectsEverythingRunningAndStandaloneReady()
    {
        var probe = new EnvironmentProbe(
            new FakeProcessProbe("explorer", "Everything64"),
            new FakeServiceProbe(WindowsServiceState.Stopped),
            new FakeFileProbe(true));

        var snap = probe.Probe();
        Assert.False(snap.IsListaryRunning);
        Assert.Equal(ListaryCoexistenceRecommendation.StandaloneReady, snap.CoexistenceRecommendation);
        Assert.Equal(EverythingAvailability.Running, snap.EverythingStatus);
        Assert.Equal(FileSearchCoverageLevel.FullInstantWithEverything, snap.CoverageLevel);
    }

    [Fact]
    public void DetectsInstalledButStoppedEverythingAndDegradedCoverageWhenWSearchStopped()
    {
        var probe = new EnvironmentProbe(
            new FakeProcessProbe("explorer"),
            new FakeServiceProbe(WindowsServiceState.Stopped),
            new FakeFileProbe(true));

        var snap = probe.Probe();
        Assert.Equal(EverythingAvailability.InstalledNotRunning, snap.EverythingStatus);
        Assert.Equal(FileSearchCoverageLevel.AppsAndDirectNavigationOnly, snap.CoverageLevel);
    }

    [Fact]
    public void LiveSystemProbeExecutesReadOnlyWithoutThrowing()
    {
        var probe = new EnvironmentProbe();
        var snap = probe.Probe();
        Assert.True(snap.ProbedAtUtc <= DateTimeOffset.UtcNow.AddSeconds(5));
        Assert.NotNull(snap.DetectedListaryProcesses);
        Assert.NotNull(snap.DetectedEverythingProcesses);
    }
}
