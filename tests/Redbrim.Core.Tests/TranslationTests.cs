using System.Net;
using System.Text;
using System.Text.Json;
using Anzu.Plugins;
using Anzu.Plugins.Translation;
using Xunit;

namespace Redbrim.Core.Tests;

public sealed class TranslationTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("AnzuTranslation-");
    private readonly string key = Guid.NewGuid().ToString("N");

    public void Dispose() => root.Delete(recursive: true);

    [Theory]
    [InlineData("你好", "你好", "en")]
    [InlineData("hello world", "hello world", "zh-Hans")]
    [InlineData("今日は", "今日は", "zh-Hans")]
    [InlineData(" ja  你好 ", "你好", "ja")]
    [InlineData("ZH-TW hello", "hello", "zh-Hant")]
    [InlineData("fr\tbonjour", "bonjour", "fr")]
    public void ParsesDirection(string input, string text, string target)
        => Assert.Equal((text, target), TranslationPlugin.Parse(input));

    [Fact]
    public void CredentialsRoundTripAndClear()
    {
        var settings = new TranslationSettings(root.FullName);
        Assert.Throws<ArgumentException>(() => settings.Save("bad\nkey", ""));
        Assert.Throws<ArgumentException>(() => settings.Save(key, "invalid region"));
        settings.Save(key, "eastus");
        var file = Assert.Single(root.GetFiles());
        var bytes = File.ReadAllBytes(file.FullName);
        Assert.DoesNotContain(key, Encoding.UTF8.GetString(bytes));
        Assert.DoesNotContain(key, Encoding.Unicode.GetString(bytes));
        var restored = new TranslationSettings(root.FullName);
        Assert.Equal(key, restored.Read()?.Key);
        Assert.Equal("eastus", restored.Region);
        restored.Clear();
        Assert.False(restored.HasKey);
        Assert.False(new TranslationSettings(root.FullName).HasKey);
    }

    [Fact]
    public async Task OtherSessionMayRevokeKeyBeforeSubmit()
    {
        var settings = new TranslationSettings(root.FullName);
        settings.Save(key,"eastus");
        using var client = new HttpClient(new Handler((_,_)=>throw new Exception("unexpected request")));
        var plugin = new TranslationPlugin(settings,client);
        var pending = (await plugin.QueryAsync("hello",default)).Items.Single().Actions[0];
        new TranslationSettings(root.FullName).Clear();
        var result = await pending.Run!(default);
        Assert.False(settings.HasKey);
        Assert.True(result.Items.Single().Actions[0].Settings);
    }

    [Fact]
    public async Task MissingKeyOffersOnlyExplicitWebFallback()
    {
        using var client = new HttpClient(new Handler((_, _) => throw new Exception("Unexpected request")));
        var plugin = new TranslationPlugin(new(root.FullName) { AutoTranslate = true }, client);
        var item = Assert.Single((await plugin.QueryAsync("ja 你好&test=1", default)).Items);
        Assert.True(item.Actions[0].Settings);
        var fallback = Assert.Single(item.Actions, action => action.Web != null);
        Assert.Equal("translate.google.com", fallback.Web!.Host);
        Assert.Contains("tl=ja", fallback.Web.Query);
        Assert.Contains("%26test%3D1", fallback.Web.Query);
        Assert.Contains("Google", fallback.Confirmation);
    }

    [Fact]
    public async Task EnterSubmitsThenCopiesAndCanSwitchLanguage()
    {
        var settings = new TranslationSettings(root.FullName);
        settings.Save(key, "eastus");
        var calls = 0;
        using var client = new HttpClient(new Handler(async (request, token) =>
        {
            var target = ++calls == 1 ? "ja" : "en";
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal($"https://api.cognitive.microsofttranslator.com/translate?api-version=3.0&to={target}", request.RequestUri!.AbsoluteUri);
            Assert.Equal(key, Assert.Single(request.Headers.GetValues("Ocp-Apim-Subscription-Key")));
            Assert.Equal("eastus", Assert.Single(request.Headers.GetValues("Ocp-Apim-Subscription-Region")));
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            Assert.Equal("你好", body.RootElement[0].GetProperty("text").GetString());
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""[{"translations":[{"text":"こんにちは"}]}]""", Encoding.UTF8, "application/json")
            };
        }));
        var plugin = new TranslationPlugin(settings, client);
        var prompt = Assert.Single((await plugin.QueryAsync("ja 你好", default)).Items);
        Assert.Equal(0, calls);
        var item = Assert.Single((await prompt.Actions[0].Run!(default)).Items);
        Assert.Equal("こんにちは", item.Actions[0].CopyText);
        Assert.Equal(PluginShortcut.Copy, item.Actions[0].Shortcut);
        await Assert.Single(item.Actions, a => a.Title == "译为英语").Run!(default);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task AutomaticModeDebouncesAndRedactsServiceErrors()
    {
        var settings = new TranslationSettings(root.FullName) { AutoTranslate = true };
        settings.Save(key, "global");
        var calls = 0;
        using var client = new HttpClient(new Handler((request, _) =>
        {
            calls++;
            Assert.False(request.Headers.Contains("Ocp-Apim-Subscription-Region"));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)
            {
                Content = new StringContent(key)
            });
        }));
        var plugin = new TranslationPlugin(settings, client);
        using var cancellation = new CancellationTokenSource();
        var stale = plugin.QueryAsync("old", cancellation.Token);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stale);
        var error = Assert.Single((await plugin.QueryAsync("new", default)).Items);
        Assert.Equal(1, calls);
        Assert.Contains("密钥", error.Title);
        Assert.DoesNotContain(key, error.Title + error.Detail);
        Assert.Contains(error.Actions, a => a.Settings);
    }

    [Fact]
    public async Task CancellationReachesPendingRequest()
    {
        var settings = new TranslationSettings(root.FullName);
        settings.Save(key, "");
        using var cancellation = new CancellationTokenSource();
        using var client = new HttpClient(new Handler((_, token) =>
        {
            cancellation.Cancel();
            token.ThrowIfCancellationRequested();
            throw new Exception("Request was not cancelled");
        }));
        var plugin = new TranslationPlugin(settings, client);
        var prompt = Assert.Single((await plugin.QueryAsync("hello", default)).Items);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => prompt.Actions[0].Run!(cancellation.Token));
    }

    [Fact]
    public async Task TimeoutAllowsRetryWithoutLeakingExceptionDetails()
    {
        var settings = new TranslationSettings(root.FullName);
        settings.Save(key, "");
        using var client = new HttpClient(new Handler((_, _) => throw new TaskCanceledException(key)));
        var plugin = new TranslationPlugin(settings, client);
        var prompt = Assert.Single((await plugin.QueryAsync("hello", default)).Items);
        var item = Assert.Single((await prompt.Actions[0].Run!(default)).Items);
        Assert.Contains("超时", item.Title);
        Assert.DoesNotContain(key, item.Title + item.Detail);
        Assert.NotNull(item.Actions[0].Run);
    }

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => send(request, token);
    }
}
