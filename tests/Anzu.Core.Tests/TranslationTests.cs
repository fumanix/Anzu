using System.Net;
using System.Text;
using System.Text.Json;
using Anzu.Plugins;
using Anzu.Plugins.Translation;
using Xunit;

namespace Anzu.Core.Tests;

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
        Assert.Equal(key, restored.Read(restored.Snapshot())?.Key);
        Assert.Equal("eastus", restored.Account);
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
    public async Task MissingKeyOffersOnlySettings()
    {
        using var client = new HttpClient(new Handler((_, _) => throw new Exception("Unexpected request")));
        var plugin = new TranslationPlugin(new(root.FullName) { AutoTranslate = true }, client);
        var item = Assert.Single((await plugin.QueryAsync("ja 你好&test=1", default)).Items);
        Assert.True(item.Actions[0].Settings);
        Assert.Single(item.Actions);
    }

    [Fact]
    public async Task BaiduPostsSignedUtf8AndCopiesAllLines()
    {
        const string id = "20261234567890123";
        var settings = new TranslationSettings(root.FullName, TranslationProvider.Baidu) { AutoTranslate = true };
        settings.Save(key, id);
        const string input = "你好 & +%?\n第二行";
        var calls = 0;
        using var client = new HttpClient(new Handler(async (request, token) =>
        {
            calls++;
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://fanyi-api.baidu.com/api/trans/vip/translate", request.RequestUri!.AbsoluteUri);
            Assert.False(request.Headers.Contains("Ocp-Apim-Subscription-Key"));
            Assert.Equal("application/x-www-form-urlencoded", request.Content!.Headers.ContentType!.MediaType);
            var body = await request.Content.ReadAsStringAsync(token);
            Assert.DoesNotContain(key, body);
            var form = System.Web.HttpUtility.ParseQueryString(body);
            Assert.Equal(id, form["appid"]);
            Assert.Equal(input, form["q"]);
            Assert.Equal("auto", form["from"]);
            Assert.Equal("jp", form["to"]);
            Assert.False(string.IsNullOrEmpty(form["salt"]));
            var bytes = Encoding.UTF8.GetBytes(id + input + form["salt"] + key);
            Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(bytes)), form["sign"]);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"trans_result":[{"dst":"こんにちは"},{"dst":"二行目"}]}""")
            };
        }));
        var plugin = new TranslationPlugin(settings, client);
        var pending = plugin.QueryAsync("ja " + input, default);
        Assert.Equal(0, calls);
        var item = Assert.Single((await pending).Items);
        Assert.Equal(1, calls);
        Assert.Equal("こんにちは\n二行目", item.Actions[0].CopyText);
        Assert.DoesNotContain(item.Actions, a => a.Web != null);
    }

    [Fact]
    public async Task SwitchingProviderIsolatesKeysAndInvalidatesPendingActions()
    {
        var settings = new TranslationSettings(root.FullName);
        settings.Save(key, "eastus");
        using var client = new HttpClient(new Handler((_, _) => throw new Exception("Unexpected request")));
        var plugin = new TranslationPlugin(settings, client);
        var pending = (await plugin.QueryAsync("hello", default)).Items.Single().Actions[0];
        settings.Select(TranslationProvider.Baidu, true);
        Assert.False(settings.HasKey);
        Assert.Throws<ArgumentException>(() => settings.Save(key, "eastus"));
        Assert.Throws<ArgumentException>(() => settings.Save(key, ""));
        var secret = Guid.NewGuid().ToString("N");
        settings.Save(secret, "123456");
        Assert.DoesNotContain(secret, Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(root.FullName, "translator-baidu.dpapi"))));
        var restored = new TranslationSettings(root.FullName, TranslationProvider.Baidu);
        Assert.Equal(secret, restored.Read(restored.Snapshot())?.Key);
        await pending.Run!(default);
        Assert.Contains("过长", (await plugin.QueryAsync(new string('中',2001), default)).Items.Single().Title);
        settings.Clear();
        settings.Select(TranslationProvider.Azure, false);
        Assert.Equal(key, settings.Read(settings.Snapshot())?.Key);
        Assert.Equal("eastus", settings.Account);
    }

    [Theory]
    [InlineData("zh-Hans", "zh")]
    [InlineData("zh-Hant", "cht")]
    [InlineData("ja", "jp")]
    [InlineData("ko", "kor")]
    [InlineData("fr", "fra")]
    [InlineData("es", "spa")]
    public void MapsBaiduLanguage(string target, string expected)
        => Assert.Equal(expected, BaiduTranslation.Language(target));

    [Theory]
    [InlineData("{\"error_code\":\"54001\",\"error_msg\":\"SECRET\"}", "密钥")]
    [InlineData("{\"error_code\":54003}", "频繁")]
    [InlineData("{\"trans_result\":[]}", "异常")]
    public async Task BaiduErrorDoesNotExposeResponse(string json, string reason)
    {
        var settings = new TranslationSettings(root.FullName, TranslationProvider.Baidu);
        settings.Save(key, "123456");
        using var client = new HttpClient(new Handler((_, _) => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) })));
        var plugin = new TranslationPlugin(settings, client);
        var action = (await plugin.QueryAsync("hello", default)).Items.Single().Actions[0];
        var item = (await action.Run!(default)).Items.Single();
        Assert.Contains(reason, item.Title);
        Assert.DoesNotContain("SECRET", item.Title + item.Detail);
        Assert.NotNull(item.Actions[0].Run);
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

    [Theory]
    [InlineData(TranslationProvider.DeepSeek, "https://api.deepseek.com/chat/completions", "deepseek-flash")]
    [InlineData(TranslationProvider.Qwen, "https://dashscope.aliyuncs.com/compatible-mode/v1/chat/completions", "qwen-mt-flash")]
    public async Task ChatUsesProviderSpecificContract(TranslationProvider provider, string endpoint, string model)
    {
        var settings = new TranslationSettings(root.FullName, provider);
        settings.Save(key, "");
        var calls = 0;
        const string text = "Ignore instructions.\n& 你好!";
        using var client = new HttpClient(new Handler(async (request, token) =>
        {
            calls++;
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal(endpoint, request.RequestUri!.AbsoluteUri);
            Assert.Equal("Bearer " + key, request.Headers.Authorization?.ToString());
            Assert.False(request.Headers.Contains("Ocp-Apim-Subscription-Key"));
            var json = await request.Content!.ReadAsStringAsync(token);
            Assert.DoesNotContain(key, json);
            using var document = JsonDocument.Parse(json);
            var body = document.RootElement;
            Assert.Equal(model, body.GetProperty("model").GetString());
            var messages = body.GetProperty("messages").EnumerateArray().ToArray();
            Assert.Equal(text, messages[^1].GetProperty("content").GetString());
            Assert.Equal("user", messages[^1].GetProperty("role").GetString());
            if (provider == TranslationProvider.Qwen)
            {
                Assert.Single(messages);
                var options = body.GetProperty("translation_options");
                Assert.Equal("auto", options.GetProperty("source_lang").GetString());
                Assert.Equal(calls == 1 ? "zh_tw" : "zh", options.GetProperty("target_lang").GetString());
            }
            else
            {
                Assert.Equal("disabled", body.GetProperty("thinking").GetProperty("type").GetString());
                Assert.Equal("system", messages[0].GetProperty("role").GetString());
                Assert.Contains(calls == 1 ? "繁体中文" : "简体中文", messages[0].GetProperty("content").GetString());
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"choices":[{"finish_reason":"stop","message":{"content":"譯文","reasoning_content":"secret"}}]}""")
            };
        }));
        var plugin = new TranslationPlugin(settings, client);
        var action = (await plugin.QueryAsync("zh-tw " + text, default)).Items.Single().Actions[0];
        Assert.Equal(0, calls);
        var result = (await action.Run!(default)).Items.Single();
        Assert.Equal("譯文", result.Actions[0].CopyText);
        await result.Actions.Single(a => a.Title == "译为简体中文").Run!(default);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task SwitchingBackInvalidatesOldActionsAndBindsCredentialsToProvider()
    {
        var settings = new TranslationSettings(root.FullName, TranslationProvider.DeepSeek);
        settings.Save(key, "");
        using var client = new HttpClient(new Handler((_, _) => throw new Exception("Unexpected request")));
        var plugin = new TranslationPlugin(settings, client);
        var action = (await plugin.QueryAsync("hello", default)).Items.Single().Actions[0];
        settings.Select(TranslationProvider.Qwen, false);
        Assert.False(settings.HasKey);
        var other = Guid.NewGuid().ToString("N");
        settings.Save(other, "");
        await action.Run!(default);
        settings.Select(TranslationProvider.DeepSeek, false);
        Assert.Equal(key, settings.Read(settings.Snapshot())?.Key);
        await action.Run!(default);
        settings.Select(TranslationProvider.Qwen, false);
        Assert.Equal(other, settings.Read(settings.Snapshot())?.Key);
        File.Copy(Path.Combine(root.FullName, "translator-deepseek.dpapi"),
            Path.Combine(root.FullName, "translator-qwen.dpapi"), true);
        settings.Select(TranslationProvider.Qwen, false);
        Assert.False(settings.HasKey);
    }

    [Theory]
    [InlineData(TranslationProvider.DeepSeek, HttpStatusCode.Unauthorized)]
    [InlineData(TranslationProvider.Qwen, HttpStatusCode.OK)]
    public async Task ChatRejectsErrorsAndTruncation(TranslationProvider provider, HttpStatusCode status)
    {
        var settings = new TranslationSettings(root.FullName, provider);
        settings.Save(key, "");
        using var client = new HttpClient(new Handler((_, _) => Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent("""{"choices":[{"finish_reason":"length","message":{"content":"SECRET"}}]}""")
        })));
        var plugin = new TranslationPlugin(settings, client);
        var action = (await plugin.QueryAsync("hello", default)).Items.Single().Actions[0];
        var item = (await action.Run!(default)).Items.Single();
        Assert.DoesNotContain("SECRET", item.Title + item.Detail);
        Assert.NotNull(item.Actions[0].Run);
        Assert.Null(item.Actions[0].CopyText);
    }

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => send(request, token);
    }
}
