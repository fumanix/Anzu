using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace Redbrim.App;

internal static class AppUpdates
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
        $"{Releases}/download/v{version}/Anzu-Setup-{version}-x64.exe";

    internal static async Task<Version> LatestAsync(CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Api);
        request.Headers.UserAgent.ParseAdd($"Anzu/{Current}");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await Client.SendAsync(request, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false));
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
        if (!release.GetProperty("assets").EnumerateArray().Any(a =>
            a.GetProperty("name").GetString() == $"Anzu-Setup-{version}-x64.exe" &&
            a.GetProperty("state").GetString() == "uploaded" &&
            a.GetProperty("browser_download_url").GetString() == Download(version)))
            throw new InvalidDataException("No published x64 installer.");
        return version;
    }
}
