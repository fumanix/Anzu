using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace Anzu.App;

internal partial class LauncherWindow
{
    private readonly bool monitorUpdates;
    private CancellationTokenSource? updateSchedule;
    private int updateGeneration;
    internal bool RestartAfterUpdate { get; private set; }
    internal bool InstallingUpdate => preferences?.InstallingUpdate==true;
    internal Version? KnownUpdate => Version.TryParse(options.AvailableUpdate,out var version)
        && version.Build>=0 && version.Revision<0 && version>AppUpdates.Current ? version : null;

    internal void ShowUpdate()
    {
        if (InstallingUpdate) return;
        OpenSettings(false);
        if (preferences is not {} page) return;
        page.Navigation.SelectedIndex=4;
        if (KnownUpdate is {} version) page.OfferUpdate(version);
    }

    private void ScheduleUpdateChecks()
    {
        if (!monitorUpdates) return;
        if (!options.AutoCheckUpdates)
        {
            updateSchedule?.Cancel();
            updateSchedule=null;
            return;
        }
        if (updateSchedule!=null) return;
        updateSchedule=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        _=PollForUpdatesAsync(updateSchedule);
    }

    internal static TimeSpan NextCheck(DateTimeOffset? last,DateTimeOffset now)
    {
        var elapsed=last is {} value ? now-value : TimeSpan.MaxValue;
        return elapsed<TimeSpan.Zero || elapsed>=TimeSpan.FromDays(1)
            ? TimeSpan.Zero : TimeSpan.FromDays(1)-elapsed;
    }

    private async Task PollForUpdatesAsync(CancellationTokenSource schedule)
    {
        var token=schedule.Token;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(15),token);
            while (!token.IsCancellationRequested)
            {
                var wait=NextCheck(options.LastUpdateCheck,DateTimeOffset.UtcNow);
                if (wait>TimeSpan.Zero) { await Task.Delay(wait,token); continue; }
                var previous=KnownUpdate;
                try
                {
                    var latest=await CheckLatestAsync(token);
                    if (latest>AppUpdates.Current && KnownUpdate==latest && latest!=previous && !InstallingUpdate)
                    {
                        preferences?.OfferUpdate(latest);
                        desktop.Notify($"发现 Anzu {latest}，点击查看更新。");
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or
                    JsonException or InvalidOperationException or KeyNotFoundException or OperationCanceledException)
                {
                    // Keep a background failure quiet. Manual checks still surface an error.
                }
                await Task.Delay(TimeSpan.FromHours(1),token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally { schedule.Dispose(); }
    }

    private async Task<Version> CheckLatestAsync(CancellationToken token)
    {
        var generation=++updateGeneration;
        var latest=await AppUpdates.LatestAsync(token);
        token.ThrowIfCancellationRequested();
        if (generation==updateGeneration && !disposing)
        {
            options.LastUpdateCheck=DateTimeOffset.UtcNow;
            options.AvailableUpdate=latest>AppUpdates.Current ? latest.ToString() : null;
            LocalStore.Save(options);
        }
        return latest;
    }
}
