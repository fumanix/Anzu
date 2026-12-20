using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Redbrim.Core.Diagnostics;

public enum WindowsServiceState
{
    Unknown = 0,
    NotInstalled,
    Stopped,
    StartPending,
    StopPending,
    Running,
    Paused
}

public enum EverythingAvailability
{
    NotDetected = 0,
    InstalledNotRunning,
    Running
}

public enum ListaryCoexistenceRecommendation
{
    StandaloneReady = 0,
    PeacefulCoexistence
}

public enum FileSearchCoverageLevel
{
    AppsAndDirectNavigationOnly = 0,
    StandardWindowsSearch,
    FullInstantWithEverything
}

public sealed record EnvironmentSnapshot(
    bool IsListaryRunning,
    IReadOnlyList<string> DetectedListaryProcesses,
    WindowsServiceState WindowsSearchServiceState,
    EverythingAvailability EverythingStatus,
    IReadOnlyList<string> DetectedEverythingProcesses,
    ListaryCoexistenceRecommendation CoexistenceRecommendation,
    FileSearchCoverageLevel CoverageLevel,
    DateTimeOffset ProbedAtUtc);

public interface IProcessProbe
{
    IReadOnlyCollection<string> GetRunningProcessNames();
}

public interface IServiceProbe
{
    WindowsServiceState QueryServiceState(string serviceName);
}

public interface IFileExistsProbe
{
    bool FileExists(string path);
}

/// <summary>
/// Read-only Windows environment probe detecting running Listary, Windows Search (WSearch) service,
/// and optional Everything availability without modifying system state or showing dialogs.
/// </summary>
public sealed class EnvironmentProbe
{
    private static readonly string[] ListaryProcessNames =
    [
        "Listary",
        "ListaryService",
        "ListaryHelper64",
        "ListaryHelper32"
    ];

    private static readonly string[] EverythingProcessNames =
    [
        "Everything",
        "Everything64",
        "Everything-1.5a"
    ];

    private readonly IProcessProbe _processProbe;
    private readonly IServiceProbe _serviceProbe;
    private readonly IFileExistsProbe _fileExistsProbe;

    public EnvironmentProbe(
        IProcessProbe? processProbe = null,
        IServiceProbe? serviceProbe = null,
        IFileExistsProbe? fileExistsProbe = null)
    {
        _processProbe = processProbe ?? new SystemProcessProbe();
        _serviceProbe = serviceProbe ?? new WindowsScmServiceProbe();
        _fileExistsProbe = fileExistsProbe ?? new SystemFileExistsProbe();
    }

    public EnvironmentSnapshot Probe()
    {
        IReadOnlyCollection<string> runningProcesses;
        try
        {
            runningProcesses = _processProbe.GetRunningProcessNames();
        }
        catch
        {
            runningProcesses = [];
        }

        var runningSet = new HashSet<string>(runningProcesses, StringComparer.OrdinalIgnoreCase);

        var detectedListary = ListaryProcessNames
            .Where(runningSet.Contains)
            .ToList();
        bool isListaryRunning = detectedListary.Count > 0;

        WindowsServiceState wSearchState;
        try
        {
            wSearchState = _serviceProbe.QueryServiceState("WSearch");
        }
        catch
        {
            wSearchState = WindowsServiceState.Unknown;
        }

        var detectedEverything = EverythingProcessNames
            .Where(runningSet.Contains)
            .ToList();

        EverythingAvailability everythingStatus;
        if (detectedEverything.Count > 0)
        {
            everythingStatus = EverythingAvailability.Running;
        }
        else if (IsEverythingBinaryInstalled())
        {
            everythingStatus = EverythingAvailability.InstalledNotRunning;
        }
        else
        {
            everythingStatus = EverythingAvailability.NotDetected;
        }

        var coexistence = isListaryRunning
            ? ListaryCoexistenceRecommendation.PeacefulCoexistence
            : ListaryCoexistenceRecommendation.StandaloneReady;

        var coverage = everythingStatus == EverythingAvailability.Running
            ? FileSearchCoverageLevel.FullInstantWithEverything
            : wSearchState == WindowsServiceState.Running
                ? FileSearchCoverageLevel.StandardWindowsSearch
                : FileSearchCoverageLevel.AppsAndDirectNavigationOnly;

        return new EnvironmentSnapshot(
            IsListaryRunning: isListaryRunning,
            DetectedListaryProcesses: detectedListary,
            WindowsSearchServiceState: wSearchState,
            EverythingStatus: everythingStatus,
            DetectedEverythingProcesses: detectedEverything,
            CoexistenceRecommendation: coexistence,
            CoverageLevel: coverage,
            ProbedAtUtc: DateTimeOffset.UtcNow);
    }

    private bool IsEverythingBinaryInstalled()
    {
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        string[] candidatePaths =
        [
            Path.Combine(programFiles, "Everything", "Everything.exe"),
            Path.Combine(programFiles, "Everything 1.5a", "Everything64.exe"),
            Path.Combine(programFiles, "Everything 1.5a", "Everything.exe"),
            Path.Combine(programFilesX86, "Everything", "Everything.exe"),
            Path.Combine(localAppData, "Programs", "Everything", "Everything.exe"),
            Path.Combine(localAppData, "Programs", "Everything 1.5a", "Everything64.exe"),
            Path.Combine(localAppData, "Programs", "Everything 1.5a", "Everything.exe")
        ];

        foreach (string path in candidatePaths)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(path) && _fileExistsProbe.FileExists(path))
                {
                    return true;
                }
            }
            catch
            {
                // Read-only probe never throws
            }
        }

        return false;
    }

    private sealed class SystemProcessProbe : IProcessProbe
    {
        public IReadOnlyCollection<string> GetRunningProcessNames()
        {
            var names = new List<string>();
            Process[] processes;
            try
            {
                processes = Process.GetProcesses();
            }
            catch
            {
                return names;
            }

            foreach (var p in processes)
            {
                try
                {
                    names.Add(p.ProcessName);
                }
                catch
                {
                    // Ignore inaccessible processes
                }
                finally
                {
                    p.Dispose();
                }
            }

            return names;
        }
    }

    private sealed class SystemFileExistsProbe : IFileExistsProbe
    {
        public bool FileExists(string path) => File.Exists(path);
    }

    private sealed class WindowsScmServiceProbe : IServiceProbe
    {
        private const uint ScManagerConnect = 0x0001;
        private const uint ServiceQueryStatus = 0x0004;
        private const int ErrorServiceDoesNotExist = 1060;

        public WindowsServiceState QueryServiceState(string serviceName)
        {
            if (!OperatingSystem.IsWindows())
            {
                return WindowsServiceState.Unknown;
            }

            nint scm = OpenSCManagerW(null, null, ScManagerConnect);
            if (scm == nint.Zero)
            {
                return WindowsServiceState.Unknown;
            }

            try
            {
                nint svc = OpenServiceW(scm, serviceName, ServiceQueryStatus);
                if (svc == nint.Zero)
                {
                    int err = Marshal.GetLastWin32Error();
                    return err == ErrorServiceDoesNotExist
                        ? WindowsServiceState.NotInstalled
                        : WindowsServiceState.Unknown;
                }

                try
                {
                    if (!QueryServiceStatus(svc, out var status))
                    {
                        return WindowsServiceState.Unknown;
                    }

                    return status.dwCurrentState switch
                    {
                        1 => WindowsServiceState.Stopped,
                        2 => WindowsServiceState.StartPending,
                        3 => WindowsServiceState.StopPending,
                        4 => WindowsServiceState.Running,
                        5 or 6 or 7 => WindowsServiceState.Paused,
                        _ => WindowsServiceState.Unknown
                    };
                }
                finally
                {
                    CloseServiceHandle(svc);
                }
            }
            finally
            {
                CloseServiceHandle(scm);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SERVICE_STATUS
        {
            public uint dwServiceType;
            public uint dwCurrentState;
            public uint dwControlsAccepted;
            public uint dwWin32ExitCode;
            public uint dwServiceSpecificExitCode;
            public uint dwCheckPoint;
            public uint dwWaitHint;
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern nint OpenSCManagerW(string? lpMachineName, string? lpDatabaseName, uint dwDesiredAccess);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern nint OpenServiceW(nint hSCManager, string lpServiceName, uint dwDesiredAccess);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool QueryServiceStatus(nint hService, out SERVICE_STATUS lpServiceStatus);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseServiceHandle(nint hSCObject);
    }
}
