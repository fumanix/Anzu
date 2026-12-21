using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Redbrim.App;

internal partial class PreferencesWindow
{
    private CancellationTokenSource? check;
    private Version? available;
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
        if (available!=null) ShowAvailable(available);
    }

    private void ShowAvailable(Version version)
    {
        available=version;
        UpdateButton.Content="下载更新";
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
        if (checkOnly) { available=null; UpdateButton.Content="检查更新"; }
        if (available is { } version)
        {
            try
            {
                model.OpenDownload(version);
                UpdateStatus.Text="下载后请退出 Anzu，再运行安装包。";
                UpdateButton.Content="重新下载";
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                UpdateStatus.Text="无法打开浏览器，请前往 GitHub Releases。";
            }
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
            if (latest>AppUpdates.Current) ShowAvailable(latest);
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

    internal static void OpenInstallerLink(Version version)
    {
        using var browser=Process.Start(new ProcessStartInfo(AppUpdates.Download(version)){ UseShellExecute=true });
    }
}
