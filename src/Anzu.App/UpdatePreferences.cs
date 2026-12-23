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
        var brand = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 32) };
        brand.Children.Add(Hat(256, 110));
        var title = LabelText("Anzu", 28);
        title.FontWeight = FontWeights.SemiBold;
        title.HorizontalAlignment = HorizontalAlignment.Center;
        brand.Children.Add(title);
        var version = Note($"版本 {AppUpdates.Current}　·　Windows x64");
        version.FontSize = 14;
        brand.Children.Add(version);
        PageBody.Children.Add(brand);

        UpdateButton = CommandButton("检查更新", () => _ = CheckUpdatesAsync());
        UpdateButton.MinWidth = 92;
        UpdateStatus = Note("仅在点击“立即更新”后下载，安装完成将重启 Anzu。");
        AutomationProperties.SetLiveSetting(UpdateStatus, AutomationLiveSetting.Polite);
        var updates = Row("软件更新", "", UpdateButton, UpdateStatus);
        const string titleText = "自动检查更新";
        var auto = Row(titleText, "每天检查一次，有新版本时通知我。",
            Toggle(titleText, Settings.AutoCheckUpdates, (_, enabled) =>
            {
                Settings.AutoCheckUpdates = enabled;
                model.Changed();
            }));
        auto.MinHeight = updates.MinHeight = 66;
        Group(auto, updates);
        var links = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 34, 0, 0) };
        void AddLink(string name, string url)
        {
            var button = LinkButton(name + "  ↗", () =>
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
                {
                    MessageBox.Show(this, "无法打开默认浏览器，请访问 " + url, "Anzu");
                }
            });
            button.ToolTip = url;
            button.Margin = new Thickness(10, 0, 10, 0);
            links.Children.Add(button);
        }
        AddLink("GitHub", "https://github.com/fumanix/Anzu");
        AddLink("版本记录", AppUpdates.Releases);
        PageBody.Children.Add(links);
        if (available != null) ShowAvailable(available);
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
        Promote(UpdateButton);
        UpdateStatus.Text=$"发现新版本 {version}，更新完成后自动重启 Anzu。";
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
