using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Anzu.Plugins.Translation;

internal static class BaiduTranslation
{
    private const string Endpoint = "https://fanyi-api.baidu.com/api/trans/vip/translate";

    internal static string Language(string target) => target switch
    {
        "zh-Hans" => "zh", "zh-Hant" => "cht", "ja" => "jp", "ko" => "kor",
        "fr" => "fra", "es" => "spa", "ru" => "ru", "de" => "de",
        "it" => "it", "pt" => "pt", "en" => "en",
        _ => throw new ArgumentOutOfRangeException(nameof(target))
    };

    internal static HttpRequestMessage Request(string text, string target, string appId, string key)
    {
        var salt = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        // Baidu's standard text API signs the original UTF-8 text before form encoding.
        var input = Encoding.UTF8.GetBytes(appId + text + salt + key);
        string signature;
        try { signature = Convert.ToHexStringLower(MD5.HashData(input)); }
        finally { CryptographicOperations.ZeroMemory(input); }
        return new HttpRequestMessage(HttpMethod.Post, Endpoint)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string,string>
            {
                ["appid"] = appId, ["from"] = "auto", ["to"] = Language(target),
                ["q"] = text, ["salt"] = salt, ["sign"] = signature
            })
        };
    }

    internal static async Task<(string? Text, string? Error)> ReadAsync(HttpContent content, CancellationToken token)
    {
        var result = await content.ReadFromJsonAsync<Response>(token).ConfigureAwait(false)
            ?? throw new JsonException();
        if (result.Code.ValueKind is JsonValueKind.String or JsonValueKind.Number)
            return (null, result.Code.ToString() switch
            {
                "52001" => "翻译超时，请重试",
                "52003" or "54001" => "请检查百度翻译 APP ID 和密钥",
                "54003" or "54005" => "请求过于频繁，请稍后重试",
                "54004" => "百度翻译额度不足，请检查余额",
                "58001" => "百度翻译暂不支持该语言方向",
                "58002" or "90107" => "请检查百度通用文本翻译服务是否已开通",
                _ => "百度翻译暂不可用，请检查服务设置"
            });
        if (result.Lines is not { Length: > 0 } lines || lines.Any(x => x?.Dst == null))
            throw new JsonException();
        return (string.Join("\n", lines.Select(x => x!.Dst)), null);
    }

    private sealed record Response([property: JsonPropertyName("error_code")] JsonElement Code,
        [property: JsonPropertyName("trans_result")] Line?[]? Lines);
    private sealed record Line(string? Dst);
}
