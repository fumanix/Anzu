using System.IO;
using System.Net.Http;
using System.Text.Json;
using Anzu.App;

internal static partial class Program
{
    private static async Task VerifyUpdates(Options options)
    {
        var current=AppUpdates.Current;
        var newer=new Version(current.Major,current.Minor,current.Build+1);
        byte[] Release(string tag, bool draft=false, bool prerelease=false, string? url=null) =>
            JsonSerializer.SerializeToUtf8Bytes(new {tag_name=tag,draft,prerelease,assets=new[]{
                new {name=$"Anzu-Setup-{newer}-x64.exe",state="uploaded",browser_download_url=url??AppUpdates.Download(newer)}
            }});
        var tag="v"+newer;
        Check(AppUpdates.Parse(Release(tag))==newer,"update parses stable installer");
        foreach(var data in new[]{Release(tag,true),Release(tag,false,true),Release(tag+"-preview.1"),
                    Release("v0.0.4.1"),Release(tag,url:"https://example.org/setup.exe")})
        {
            try { AppUpdates.Parse(data); throw new Exception("accepted unexpected update"); }
            catch(InvalidDataException) { }
        }
        Check(true,"update rejects draft, prerelease, malformed version or wrong download origin");
        var count=0;
        Version? opened=null;
        var pending=new TaskCompletionSource<Version>();
        options.Theme="Light";
        options.ApplyTheme();
        var page=new PreferencesWindow(new PreferencesModel
        {
            Options=options,SetHotkey=_=>null,SetStartup=_=>null,Changed=()=>{},ClearHistory=()=>true,
            DescribeSources=()=>Task.FromResult(""),OpenDownload=v=>opened=v,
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
        Check(opened==null && page.UpdateStatus.Text.Contains(newer.ToString()),"update requires explicit download");
        await page.CheckUpdatesAsync();
        Check(opened==newer && count==4,"update opens selected installer only after click");
        page.Close();
        if (Environment.GetCommandLineArgs().Contains("--check-github"))
        {
            var version=await AppUpdates.LatestAsync(default);
            Check(version.Build>=0,"GitHub live latest version "+version);
        }
    }
}
