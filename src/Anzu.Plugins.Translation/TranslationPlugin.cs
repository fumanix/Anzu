using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Anzu.Plugins.Translation;

public sealed class TranslationPlugin : ICommandPlugin
{
    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    }) { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 1024 * 1024 };

    private static readonly Dictionary<string, string> Languages = new(StringComparer.OrdinalIgnoreCase)
    {
        ["zh-Hans"] = "简体中文", ["en"] = "英语", ["ja"] = "日语", ["ko"] = "韩语",
        ["fr"] = "法语", ["de"] = "德语", ["es"] = "西班牙语", ["zh-Hant"] = "繁体中文",
        ["it"] = "意大利语", ["ru"] = "俄语", ["pt"] = "葡萄牙语"
    };

    private readonly TranslationSettings settings;
    private readonly HttpClient client;
    public TranslationPlugin(TranslationSettings settings) : this(settings, Client) { }
    internal TranslationPlugin(TranslationSettings settings, HttpClient client)
        => (this.settings, this.client) = (settings, client);

    public string Keyword => "fy";
    public string Name => "翻译";
    public string Description => "中英互译，输入 fy ja 你好 可译成日语";

    internal static (string Text, string Target) Parse(string input)
    {
        var text = input.Trim();
        int space = 0;
        while (space < text.Length && !char.IsWhiteSpace(text[space])) space++;
        if (space < text.Length)
        {
            var prefix = text[..space].ToLowerInvariant() switch
            {
                "zh" or "zh-cn" => "zh-Hans",
                "zh-tw" => "zh-Hant",
                var code => code
            };
            var language = Languages.Keys.FirstOrDefault(k => k.Equals(prefix, StringComparison.OrdinalIgnoreCase));
            if (language != null) return (text[space..].TrimStart(), language);
        }
        var chinese = text.Any(c => c is >= '\u3400' and <= '\u9fff')
            && !text.Any(c => c is >= '\u3040' and <= '\u30ff' or >= '\uac00' and <= '\ud7af');
        return (text, chinese ? "en" : "zh-Hans");
    }

    public async Task<PluginResult> QueryAsync(string argument, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var (text, target) = Parse(argument);
        if (text.Length == 0) return Single("输入要翻译的文字", Description, [Settings]);
        if (text.Length > 50000) return Single("原文过长", "请分段翻译，每段最多 50000 个字符", [Settings]);
        var selection = settings.Snapshot();
        if (TooLongForBaidu(text, selection)) return BaiduLimit();
        if (!selection.Automatic || !selection.Configured) return Prompt(text, target);
        await Task.Delay(500, token).ConfigureAwait(false);
        return await Translate(text, target, selection, token).ConfigureAwait(false);
    }

    private static readonly PluginAction Settings = new("翻译设置", "选择翻译服务，配置密钥和自动翻译", Settings: true);

    private static PluginResult Single(string title, string detail, IReadOnlyList<PluginAction> actions)
        => new([new PluginItem("fy.result", title, detail, actions, "\uF2B7")]);

    private static bool TooLongForBaidu(string text, TranslationSelection selection)
        => selection.Provider == TranslationProvider.Baidu && Encoding.UTF8.GetByteCount(text) > 6000;

    private static PluginResult BaiduLimit()
        => Single("原文过长", "百度翻译每次最多 6000 字节，请分段翻译", [Settings]);

    private PluginResult Prompt(string text, string target, string? error = null)
    {
        var selection = settings.Snapshot();
        if (TooLongForBaidu(text, selection)) return BaiduLimit();
        var configured = selection.Configured;
        var actions = Actions(text, target, selection);
        return Single(error ?? (configured ? $"翻译为{Languages[target]}" : "设置翻译密钥"),
            configured ? $"按 Enter 将原文发送至{selection.ServiceName}，译为{Languages[target]}"
                       : $"按 Enter 配置{selection.ServiceName}，或切换服务",
            actions);
    }

    private List<PluginAction> Actions(string text, string target, TranslationSelection selection, string? translated = null)
    {
        List<PluginAction> actions = [];
        if (translated != null)
            actions.Add(new("复制译文", "复制到剪贴板", Shortcut: PluginShortcut.Copy, CopyText: translated));
        if (selection.Configured)
        {
            if (translated == null) actions.Add(Submit(target));
            foreach (var code in Languages.Keys)
                if (code != target) actions.Add(Submit(code));
        }
        actions.Add(Settings);
        return actions;

        PluginAction Submit(string code) => new($"译为{Languages[code]}", $"将原文发送至{selection.ServiceName}",
            token => Translate(text, code, selection, token));
    }

    private async Task<PluginResult> Translate(string text, string target, TranslationSelection selection, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            if (settings.Read(selection) is not { } credentials) return Prompt(text, target);
            using var request = selection.Provider switch
            {
                TranslationProvider.Baidu => BaiduTranslation.Request(text, target, credentials.Account, credentials.Key),
                TranslationProvider.Azure => AzureRequest(text, target, credentials.Account, credentials.Key),
                _ => ChatTranslation.Request(selection.Provider, text, target, Languages[target], credentials.Key)
            };
            if (settings.Snapshot() != selection) return Prompt(text, target);
            using var response = await client.SendAsync(request, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (!response.IsSuccessStatusCode)
                return Prompt(text, target, response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => selection.Provider switch
                    {
                        TranslationProvider.Baidu => "请检查百度翻译 APP ID 和密钥",
                        TranslationProvider.Azure => "请检查 Azure 密钥、区域和额度",
                        _ => $"请检查{selection.ServiceName}密钥和模型权限"
                    },
                    HttpStatusCode.PaymentRequired => "账户余额不足，请检查额度",
                    HttpStatusCode.TooManyRequests => "请求过于频繁或额度不足，请稍后重试",
                    HttpStatusCode.BadRequest => "请检查原文或切换目标语言",
                    _ => "翻译服务暂不可用，请稍后重试"
                });
            string? value;
            if (selection.Provider == TranslationProvider.Baidu)
            {
                var result = await BaiduTranslation.ReadAsync(response.Content, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (result.Error != null) return Prompt(text, target, result.Error);
                value = result.Text;
            }
            else if (selection.Provider == TranslationProvider.Azure)
            {
                var results = await response.Content.ReadFromJsonAsync<Result[]>(token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                value = results?.FirstOrDefault()?.Translations?.FirstOrDefault()?.Text;
            }
            else value = await ChatTranslation.ReadAsync(response.Content, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (settings.Snapshot() != selection) return Prompt(text, target);
            if (string.IsNullOrWhiteSpace(value)) throw new JsonException();
            return Single(value, $"{Languages[target]} · 按 Enter 复制译文", Actions(text, target, selection, value));
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return Prompt(text, target, "翻译超时，请重试");
        }
        catch (CryptographicException)
        {
            return Prompt(text, target, "无法读取密钥，请重新配置");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or InvalidOperationException)
        {
            token.ThrowIfCancellationRequested();
            return Prompt(text, target, ex is JsonException or InvalidOperationException
                ? "翻译结果异常，请重试" : "连接失败，请检查网络后重试");
        }
    }

    private static HttpRequestMessage AzureRequest(string text, string target, string region, string key)
    {
        var request = new HttpRequestMessage(HttpMethod.Post,
            $"https://api.cognitive.microsofttranslator.com/translate?api-version=3.0&to={target}")
        {
            Content = JsonContent.Create(new[] { new { text } })
        };
        request.Headers.Add("Ocp-Apim-Subscription-Key", key);
        if (region is not ("" or "global")) request.Headers.Add("Ocp-Apim-Subscription-Region", region);
        return request;
    }

    private sealed record Result(Translation[]? Translations);
    private sealed record Translation(string? Text);
}
