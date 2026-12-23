using System.IO;
using System.Net.Http;

namespace Anzu.App;

internal static partial class AppUpdates
{
    internal static async Task InstallAsync(Version version,IProgress<int> progress,CancellationToken token)
    {
        if (version<=Current || version.Build<0 || version.Revision!=-1) throw new InvalidDataException();
        UpdateInstaller.RequireInstalledCopy();
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromMinutes(2));
        byte[] zip;
        try { zip=await DownloadAsync(Client,version,progress,limit.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { throw new HttpRequestException("下载超时。"); }
        await Task.Run(()=>UpdatePayload.Verify(zip,version),token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        progress.Report(100);
        await Task.Run(()=>UpdateInstaller.StartAsync(zip,version),token).ConfigureAwait(false);
    }

    private static Uri AssetLocation(Uri origin,HttpResponseMessage response)
    {
        if (response.Headers.Location is not {} location) throw new InvalidDataException();
        var url=new Uri(origin,location);
        if (url.Scheme!=Uri.UriSchemeHttps || !url.IsDefaultPort || url.UserInfo.Length!=0 ||
            url.IdnHost is not ("release-assets.githubusercontent.com" or "objects.githubusercontent.com"))
            throw new InvalidDataException("更新来源无效。");
        return url;
    }

    internal static async Task<byte[]> DownloadAsync(HttpClient client,Version version,IProgress<int> progress,CancellationToken token)
    {
        var url=new Uri(Download(version));
        for (int redirects=0;redirects<=3;redirects++)
        {
            using var request=new HttpRequestMessage(HttpMethod.Get,url);
            request.Headers.UserAgent.ParseAdd($"Anzu/{Current}");
            using var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false);
            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
            {
                url=AssetLocation(url,response);
                continue;
            }
            response.EnsureSuccessStatusCode();
            var length=response.Content.Headers.ContentLength;
            if (length is <=0 or >UpdatePayload.MaxBytes) throw new InvalidDataException();
            using var output=new MemoryStream((int)(length??0));
            using var stream=await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            var buffer=new byte[65536];
            int count,previous=-1;
            while ((count=await stream.ReadAsync(buffer,token).ConfigureAwait(false))>0)
            {
                if (output.Length+count>UpdatePayload.MaxBytes) throw new InvalidDataException();
                output.Write(buffer,0,count);
                int percent=(int)Math.Min(99,output.Length*100/(length??UpdatePayload.MaxBytes));
                if (percent!=previous) progress.Report(previous=percent);
            }
            if (output.Length==0 || length.HasValue && output.Length!=length) throw new InvalidDataException();
            return output.ToArray();
        }
        throw new InvalidDataException("更新下载重定向过多。");
    }
}
