using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Anzu.App;

internal static partial class Program
{
    private static async Task VerifyUpdates(Options options)
    {
        var current=AppUpdates.Current;
        var newer=new Version(current.Major,current.Minor,current.Build+1);
        byte[] Release(string tag, bool draft=false, bool prerelease=false, string? url=null) =>
            JsonSerializer.SerializeToUtf8Bytes(new {tag_name=tag,draft,prerelease,assets=new[]{
                new {name=$"Anzu-Update-{newer}-x64.zip",state="uploaded",browser_download_url=url??AppUpdates.Download(newer)}
            }});
        var tag="v"+newer;
        Check(AppUpdates.Download(newer)==$"https://github.com/fumanix/Anzu/releases/download/v{newer}/Anzu-Update-{newer}-x64.zip"
            && AppUpdates.Parse(Release(tag))==newer,"update parses stable archive");
        foreach(var data in new[]{Release(tag,true),Release(tag,false,true),Release(tag+"-preview.1"),
                    Release("v0.0.4.1"),Release(tag,url:"https://example.org/setup.exe")})
        {
            try { AppUpdates.Parse(data); throw new Exception("accepted unexpected update"); }
            catch(InvalidDataException) { }
        }
        Check(true,"update rejects draft, prerelease, malformed version or wrong download origin");
        var count=0;
        int changes=0, attempts=0, restarts=0;
        var download=new TaskCompletionSource<bool>();
        var pending=new TaskCompletionSource<Version>();
        options.Theme="Light";
        options.ApplyTheme();
        var page=new PreferencesWindow(new PreferencesModel
        {
            Options=options,SetHotkey=_=>null,SetStartup=_=>null,Changed=()=>changes++,ClearHistory=()=>true,
            DescribeSources=()=>Task.FromResult(""),UpdateReady=()=>restarts++,
            InstallUpdate=async (version,progress,ct)=>
            {
                Check(version==newer,"installs selected version");
                if (++attempts==1)
                {
                    progress.Report(45);
                    await download.Task;
                    throw new System.ComponentModel.Win32Exception(1223);
                }
                if (attempts==2) throw new InvalidDataException();
            },
            CheckLatest=ct=> (++count) switch
            {
                1=>Task.FromResult(current),
                2=>Task.FromException<Version>(new HttpRequestException()),
                3=>pending.Task,
                _=>Task.FromResult(newer)
            }
        }){ShowActivated=false};
        page.Show();
        await Task.Delay(140);
        Check(page.Navigation.Items.Count==5 && count==0,"five preferences pages, no startup request");
        page.Navigation.SelectedIndex=4;
        page.UpdateLayout();
        var toggle=Descendants<CheckBox>(page.PageBody).Single();
        Check(toggle.IsChecked==true,"automatic check enabled by default");
        toggle.IsChecked=false;
        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(!options.AutoCheckUpdates && changes==1 && count==0,"disable automatic checks without network");
        await page.CheckUpdatesAsync();
        Check(page.UpdateStatus.Text=="已是最新版本","update equal version");
        Save(page,"updates-current");
        await page.CheckUpdatesAsync();
        Check(page.UpdateButton.IsEnabled && page.UpdateStatus.Text.Contains("重试"),"update offline retry");
        var obsolete=page.CheckUpdatesAsync();
        page.Navigation.SelectedIndex=1;
        page.Navigation.SelectedIndex=4;
        pending.SetResult(newer);
        await obsolete;
        Check((string)page.UpdateButton.Content=="检查更新","stale update discarded");
        await page.CheckUpdatesAsync();
        await page.CheckUpdatesAsync(checkOnly:true);
        Check(attempts==0 && page.UpdateStatus.Text.Contains(newer.ToString()),"update requires explicit download");
        var install=page.CheckUpdatesAsync();
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
        page.Navigation.SelectedIndex=1;
        page.Close();
        await page.CheckUpdatesAsync();
        Check(page.IsVisible && page.InstallingUpdate && !page.Navigation.IsEnabled && page.Navigation.SelectedIndex==4
            && attempts==1 && page.UpdateStatus.Text.Contains("45%"),"download progress and installation guard");
        download.SetResult(true);
        await install;
        Check(!page.InstallingUpdate && page.Navigation.IsEnabled && page.UpdateButton.IsEnabled
            && page.UpdateStatus.Text.Contains("已取消"),"retry after UAC cancellation");
        await page.CheckUpdatesAsync();
        Check(page.UpdateStatus.Text.Contains("校验失败") && restarts==0,"invalid archive prevents restart");
        await page.CheckUpdatesAsync();
        Check(restarts==1 && attempts==3 && count==4,"restart only after successful retry");
        page.Close();
        options.AutoCheckUpdates=true;
        var offered=new PreferencesWindow(new PreferencesModel
        {
            Options=options,SetHotkey=_=>null,SetStartup=_=>null,Changed=()=>{},ClearHistory=()=>true,
            DescribeSources=()=>Task.FromResult(""),AvailableUpdate=newer,
            CheckLatest=_=>throw new Exception(), InstallUpdate=(_,_,_)=>throw new Exception()
        });
        offered.Navigation.SelectedIndex=4;
        Check((string)offered.UpdateButton.Content=="立即更新","cached update shown immediately");
        offered.Show();
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        Save(offered,"updates-available");
        var next=new Version(newer.Major,newer.Minor,newer.Build+1);
        offered.OfferUpdate(next);
        offered.OfferUpdate(newer);
        Check(offered.UpdateStatus.Text.Contains(next.ToString()),"background offer refreshes without downgrade");
        offered.Close();
        if (Environment.GetCommandLineArgs().Contains("--check-github"))
        {
            var version=await AppUpdates.LatestAsync(default);
            Check(version.Build>=0,"GitHub live latest version "+version);
        }
    }
}
