using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace Anzu.App;

internal static partial class AppUpdates
{
    private const string Api = "https://api.github.com/repos/fumanix/Anzu/releases/latest";
    internal const string Releases = "https://github.com/fumanix/Anzu/releases";
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect=false, UseCookies=false })
    {
        Timeout = TimeSpan.FromSeconds(10),
        MaxResponseContentBufferSize = 1024 * 1024
    };

    internal static readonly Version Current = new(typeof(AppUpdates).Assembly.GetName().Version!.ToString(3));

    // Never pass a server-supplied address to the Windows shell.
    internal static string Download(Version version) =>
        $"{Releases}/download/v{version}/Anzu-Update-{version}-x64.zip";

    internal static Task<Version> LatestAsync(CancellationToken token) => LatestAsync(Client, token);

    internal static async Task<Version> LatestAsync(HttpClient client, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Api);
        request.Headers.UserAgent.ParseAdd($"Anzu/{Current}");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await client.SendAsync(request, token).ConfigureAwait(false);
        if ((int)response.StatusCode is 403 or 429)
            return await LatestByRedirectAsync(client, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false));
    }

    // Shared networks can exhaust GitHub's anonymous API quota. Inspect the official
    // latest redirect without following it or downloading an archive in the background.
    private static async Task<Version> LatestByRedirectAsync(HttpClient client, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Head, Releases + "/latest");
        request.Headers.UserAgent.ParseAdd($"Anzu/{Current}");
        using var response = await client.SendAsync(request, token).ConfigureAwait(false);
        const string prefix = Releases + "/tag/v";
        if ((int)response.StatusCode is not (302 or 307) ||
            response.Headers.Location?.OriginalString is not {} url || !url.StartsWith(prefix,StringComparison.Ordinal) ||
            !Version.TryParse(url.AsSpan(prefix.Length),out var version) || version.Build<0 ||
            version.Revision>=0 || url!=prefix+version) throw new InvalidDataException();
        if (version<=Current) return version;
        using var asset = new HttpRequestMessage(HttpMethod.Head, Download(version));
        asset.Headers.UserAgent.ParseAdd($"Anzu/{Current}");
        using var result = await client.SendAsync(asset, token).ConfigureAwait(false);
        if ((int)result.StatusCode is 302 or 307)
            _ = AssetLocation(asset.RequestUri!,result);
        else if ((int)result.StatusCode!=200) throw new InvalidDataException();
        return version;
    }

    internal static Version Parse(byte[] data)
    {
        using var json = JsonDocument.Parse(data);
        var release = json.RootElement;
        var tag = release.GetProperty("tag_name").GetString();
        if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean()
            || tag == null || !tag.StartsWith('v') || !Version.TryParse(tag.AsSpan(1), out var version)
            || version.Build < 0 || version.Revision >= 0 || tag != "v" + version)
            throw new InvalidDataException("Expected a stable Anzu release.");
        // Older stable releases predate the in-app updater. They are never download candidates.
        if (version<=Current) return version;
        if (!release.GetProperty("assets").EnumerateArray().Any(a =>
            a.GetProperty("name").GetString() == $"Anzu-Update-{version}-x64.zip" &&
            a.GetProperty("state").GetString() == "uploaded" &&
            a.GetProperty("browser_download_url").GetString() == Download(version)))
            throw new InvalidDataException("No published x64 update.");
        return version;
    }
}
