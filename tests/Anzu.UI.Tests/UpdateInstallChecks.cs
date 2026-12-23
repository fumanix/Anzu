using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using Anzu.App;

internal static partial class Program
{
    private sealed class UpdateHandler(string destination,string? tag=null) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            var response=new HttpResponseMessage();
            if (request.RequestUri!.Host=="api.github.com")
                response.StatusCode=HttpStatusCode.Forbidden;
            else if (request.RequestUri.Host=="github.com")
            {
                if (tag!=null && request.Method!=HttpMethod.Head) throw new Exception("Downloaded during check");
                response.StatusCode=HttpStatusCode.Redirect;
                response.Headers.Location=new Uri(request.RequestUri.AbsoluteUri==AppUpdates.Releases+"/latest"
                    ? AppUpdates.Releases+"/tag/"+tag : destination);
            }
            else response.Content=new ByteArrayContent([1,2,3]);
            return Task.FromResult(response);
        }
    }

    private static async Task VerifyUpdateInstallAsync()
    {
        var now=DateTimeOffset.UtcNow;
        Check(LauncherWindow.NextCheck(null,now)==TimeSpan.Zero &&
              LauncherWindow.NextCheck(now.AddHours(-2),now)==TimeSpan.FromHours(22) &&
              LauncherWindow.NextCheck(now.AddDays(-1),now)==TimeSpan.Zero &&
              LauncherWindow.NextCheck(now.AddHours(2),now)==TimeSpan.Zero,"daily schedule including clock change");
        async Task<byte[]> Fetch(string location)
        {
            using var client=new HttpClient(new UpdateHandler(location));
            return await AppUpdates.DownloadAsync(client,AppUpdates.Current,new Progress<int>(),default);
        }
        Check((await Fetch("https://release-assets.githubusercontent.com/archive")).Length==3,"GitHub asset redirect");
        var next=new Version(AppUpdates.Current.Major,AppUpdates.Current.Minor,AppUpdates.Current.Build+1);
        using (var client=new HttpClient(new UpdateHandler("https://release-assets.githubusercontent.com/archive","v"+next)))
            Check(await AppUpdates.LatestAsync(client,default)==next,"rate limit fallback checks release and ZIP headers only");
        using (var client=new HttpClient(new UpdateHandler("https://example.org/archive","v"+next)))
        {
            try { await AppUpdates.LatestAsync(client,default); throw new Exception("Accepted unknown asset"); }
            catch (InvalidDataException) { Check(true,"rate limit fallback rejects foreign asset"); }
        }
        foreach (string url in new[]{"http://objects.githubusercontent.com/a","https://example.org/a"})
        {
            try { await Fetch(url); throw new Exception("Unsafe redirect"); }
            catch (InvalidDataException) { Check(true,"reject untrusted redirect"); }
        }

        var root=Directory.CreateDirectory(Path.Combine(LocalStore.Root,"running")).FullName;
        Directory.CreateDirectory(Path.Combine(root,"plugins"));
        var exe=Path.Combine(root,"Anzu.exe");
        var dll=Path.Combine(root,"TestHost.Anzu.UI.dll");
        foreach (var file in Directory.GetFiles(AppContext.BaseDirectory,"TestHost.Anzu.UI.*"))
            File.Copy(file,Path.Combine(root,Path.GetFileName(file)));
        File.Copy(Path.ChangeExtension(dll,".exe"),exe);
        var original=File.ReadAllBytes(exe);
        var originalDll=File.ReadAllBytes(dll);
        var files=new Dictionary<string,byte[]> { ["Anzu.exe"]=[..original,0], ["TestHost.Anzu.UI.dll"]=[..originalDll,0] };
        using var child=Process.Start(new ProcessStartInfo(exe,"--hold-image")
            { UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true })!;
        try
        {
            Check(await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10))=="ready","mapped test image");
            bool reached=false;
            try { UpdateInstaller.ReplaceFiles(root,files,()=> { reached=true; throw new IOException(); }); }
            catch (IOException) when (reached) { }
            Check(reached && File.ReadAllBytes(exe).SequenceEqual(original) && File.ReadAllBytes(dll).SequenceEqual(originalDll),
                "rollback running EXE and DLL after failed commit");
            UpdateInstaller.ReplaceFiles(root,files,()=>{});
            Check(!child.HasExited && File.ReadAllBytes(exe).SequenceEqual(files["Anzu.exe"]) &&
                File.ReadAllBytes(dll).SequenceEqual(files["TestHost.Anzu.UI.dll"]),"replace running EXE and DLL");
        }
        finally
        {
            child.StandardInput.Close();
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        }
    }
}
