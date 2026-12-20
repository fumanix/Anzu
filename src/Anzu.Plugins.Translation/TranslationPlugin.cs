using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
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
        if (!settings.AutoTranslate || !settings.HasKey) return Prompt(text, target);
        await Task.Delay(500, token).ConfigureAwait(false);
        return settings.AutoTranslate ? await Translate(text, target, token).ConfigureAwait(false) : Prompt(text, target);
    }

    private static readonly PluginAction Settings = new("翻译设置", "配置 Azure 密钥和自动翻译", Settings: true);

    private static PluginResult Single(string title, string detail, IReadOnlyList<PluginAction> actions)
        => new([new PluginItem("fy.result", title, detail, actions, "\uF2B7")]);

    private PluginResult Prompt(string text, string target, string? error = null)
    {
        var configured = settings.HasKey;
        var actions = Actions(text, target);
        return Single(error ?? (configured ? $"翻译为{Languages[target]}" : "设置翻译密钥"),
            configured ? $"按 Enter 将原文发送至 Azure，译为{Languages[target]}"
                       : actions.Any(a => a.Web != null) ? "按 Enter 配置 Azure，或按 Ctrl+K 使用网页版翻译"
                       : "按 Enter 配置 Azure，或缩短原文以使用网页翻译",
            actions);
    }

    private List<PluginAction> Actions(string text, string target, string? translated = null)
    {
        List<PluginAction> actions = [];
        if (translated != null)
            actions.Add(new("复制译文", "复制到剪贴板", Shortcut: PluginShortcut.Copy, CopyText: translated));
        if (settings.HasKey)
        {
            if (translated == null) actions.Add(Submit(target));
            foreach (var code in Languages.Keys)
                if (code != target) actions.Add(Submit(code));
        }
        actions.Add(Settings);
        var webCode = target switch { "zh-Hans" => "zh-CN", "zh-Hant" => "zh-TW", _ => target };
        var url = $"https://translate.google.com/?sl=auto&tl={webCode}&text={Uri.EscapeDataString(text)}&op=translate";
        if (url.Length <= 2048)
            actions.Add(new("用 Google 翻译打开", $"在浏览器中译为{Languages[target]}",
                Confirmation: "将原文发送给 Google 翻译？原文会出现在网址中，可能保留在浏览器历史记录里。",
                Web: new Uri(url)));
        return actions;

        PluginAction Submit(string code) => new($"译为{Languages[code]}", "将原文发送至 Azure 翻译",
            token => Translate(text, code, token));
    }

    private async Task<PluginResult> Translate(string text, string target, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            if (settings.Read() is not { } credentials) return Prompt(text, target);
            using var request = new HttpRequestMessage(HttpMethod.Post,
                $"https://api.cognitive.microsofttranslator.com/translate?api-version=3.0&to={target}")
            {
                Content = JsonContent.Create(new[] { new { text } })
            };
            request.Headers.Add("Ocp-Apim-Subscription-Key", credentials.Key);
            if (credentials.Region is not ("" or "global"))
                request.Headers.Add("Ocp-Apim-Subscription-Region", credentials.Region);
            using var response = await client.SendAsync(request, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (!response.IsSuccessStatusCode)
                return Prompt(text, target, response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "请检查 Azure 密钥、区域和额度",
                    HttpStatusCode.TooManyRequests => "请求过于频繁或额度不足，请稍后重试",
                    HttpStatusCode.BadRequest => "请检查原文或切换目标语言",
                    _ => "翻译服务暂不可用，请稍后重试"
                });
            var results = await response.Content.ReadFromJsonAsync<Result[]>(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var value = results?.FirstOrDefault()?.Translations?.FirstOrDefault()?.Text;
            if (string.IsNullOrWhiteSpace(value)) throw new JsonException();
            return Single(value, $"{Languages[target]} · 按 Enter 复制译文", Actions(text, target, value));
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

    private sealed record Result(Translation[]? Translations);
    private sealed record Translation(string? Text);
}
