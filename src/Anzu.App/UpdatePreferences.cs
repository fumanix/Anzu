using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Anzu.App;

internal partial class PreferencesWindow
{
    private CancellationTokenSource? check;
    private Version? available;
    internal bool InstallingUpdate { get; private set; }
    internal Button UpdateButton { get; private set; } = null!;
    internal TextBlock UpdateStatus { get; private set; } = null!;

    private void VersionPanel()
    {
        var line = new DockPanel { Margin = new Thickness(0, 0, 0, 18) };
        var logo = Hat(96, 56);
        logo.Margin = new Thickness(0, 0, 14, 0);
        line.Children.Add(logo);
        UpdateButton = CommandButton("检查更新", () => _ = CheckUpdatesAsync());
        UpdateButton.MinWidth=96;
        DockPanel.SetDock(UpdateButton,Dock.Right);
        line.Children.Add(UpdateButton);
        var labels = new StackPanel { VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(0,0,8,0) };
        var title=LabelText("Anzu  " + AppUpdates.Current, 18);
        title.FontWeight=FontWeights.SemiBold;
        labels.Children.Add(title);
        UpdateStatus=Note("Windows x64");
        AutomationProperties.SetLiveSetting(UpdateStatus, AutomationLiveSetting.Polite);
        labels.Children.Add(UpdateStatus);
        line.Children.Add(labels);
        PageBody.Children.Add(line);
        const string titleText = "自动检查更新";
        Group(Row(titleText, "每天检查一次。点击“立即更新”后才下载，安装完成后自动重启 Anzu。",
            Toggle(titleText, Settings.AutoCheckUpdates, (_, enabled) =>
            {
                Settings.AutoCheckUpdates = enabled;
                model.Changed();
            })));
        if (available!=null) ShowAvailable(available);
    }

    internal void OfferUpdate(Version latest)
    {
        if (InstallingUpdate || latest <= AppUpdates.Current || latest <= available) return;
        available = latest;
        if (Navigation.SelectedIndex != 4) return;
        CancelUpdateCheck();
        ShowAvailable(latest);
    }

    private void ShowAvailable(Version version)
    {
        UpdateButton.IsEnabled=true;
        UpdateButton.Content="立即更新";
        UpdateStatus.Text=$"发现新版本 {version}";
    }

    private void CancelUpdateCheck()
    {
        check?.Cancel();
        check=null;
    }

    internal async Task CheckUpdatesAsync(bool checkOnly=false)
    {
        if (check!=null) return;
        if (available is { } version)
        {
            if (!checkOnly) await InstallAsync(version);
            return;
        }
        using var request=new CancellationTokenSource();
        check=request;
        UpdateStatus.Text="正在检查更新…";
        UpdateButton.IsEnabled=false;
        try
        {
            var latest=await model.CheckLatest(request.Token);
            if (request.IsCancellationRequested) return;
            if (latest>AppUpdates.Current)
            {
                available = latest;
                ShowAvailable(latest);
            }
            else UpdateStatus.Text=latest==AppUpdates.Current ? "已是最新版本" : $"当前版本高于已发布的 {latest}";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (request.IsCancellationRequested) return;
            UpdateStatus.Text=ex is OperationCanceledException ? "连接超时，请稍后重试。" : "无法检查更新，请稍后重试。";
            UpdateButton.Content="重新检查";
        }
        finally
        {
            if (check==request)
            {
                UpdateButton.IsEnabled=true;
                check=null;
            }
        }
    }

    private async Task InstallAsync(Version version)
    {
        using var request = new CancellationTokenSource();
        check = request;
        InstallingUpdate = true;
        Navigation.IsEnabled = UpdateButton.IsEnabled = false;
        UpdateButton.Content = "更新中…";
        UpdateStatus.Text = $"正在下载 {version}…";
        var progress = new Progress<int>(percent =>
        {
            if (check != request) return;
            UpdateStatus.Text = percent >= 100 ? "正在校验并安装更新…" : $"正在下载 {version} · {percent}%";
        });
        try
        {
            await model.InstallUpdate(version, progress, request.Token);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            UpdateStatus.Text = ex switch
            {
                Win32Exception { NativeErrorCode: 1223 } => "已取消安装。允许管理员权限后可继续更新。",
                NotSupportedException => "仅支持已安装的 Anzu，请从安装目录启动。",
                InvalidDataException => "更新包校验失败，请稍后重试。",
                OperationCanceledException => "更新超时，请稍后重试。",
                HttpRequestException => "下载失败，请检查网络后重试。",
                IOException or UnauthorizedAccessException => "无法写入更新，请检查磁盘空间和权限。",
                _ => "更新失败，请稍后重试。"
            };
            UpdateButton.Content = "重试更新";
            UpdateButton.IsEnabled = true;
            return;
        }
        finally
        {
            check = null;
            InstallingUpdate = false;
            Navigation.IsEnabled = true;
        }
        UpdateStatus.Text = "更新完成，正在重启 Anzu…";
        model.UpdateReady();
    }
}
