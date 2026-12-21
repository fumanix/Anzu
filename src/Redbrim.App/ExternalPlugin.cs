using Anzu.Plugins;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Redbrim.App;

// Only host-defined actions can be created from an external manifest.
internal sealed class ExternalPlugin : ICommandPlugin
{
    private sealed record Manifest(int Schema, string Keyword, string Name, string Type, string Template);
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        MaxDepth = 4
    };
    private const string Placeholder = "{query}";
    private readonly string template;
    public string Keyword { get; }
    public string Name { get; }
    public string Fingerprint { get; }
    public string? Host { get; }
    public string Description => Host == null ? "文本模板 · 按 Enter 复制" : "网站搜索 · " + Host;

    private ExternalPlugin(byte[] data)
    {
        var spec = JsonSerializer.Deserialize<Manifest>(data.AsSpan().StartsWith(System.Text.Encoding.UTF8.Preamble)
            ? data.AsSpan(3) : data.AsSpan(), Json) ?? throw new InvalidDataException();
        if (spec.Schema != 1 || spec.Keyword.Length is < 1 or > 10 || !spec.Keyword.All(char.IsAsciiLetterLower)
            || string.IsNullOrWhiteSpace(spec.Name) || spec.Name.Length > 32 || spec.Name.Any(char.IsControl)
            || string.IsNullOrWhiteSpace(spec.Template) || spec.Template.Length > 2048 || spec.Template.Contains('\0'))
            throw new InvalidDataException();
        Keyword = spec.Keyword;
        Name = spec.Name.Trim();
        template = spec.Template;
        Fingerprint = Convert.ToHexString(SHA256.HashData(data));
        if (spec.Type == "copy")
        {
            if (template.IndexOf(Placeholder,StringComparison.Ordinal) != template.LastIndexOf(Placeholder,StringComparison.Ordinal))
                throw new InvalidDataException();
            return;
        }
        // Only a query value may vary. Scheme, authority and path stay constant.
        var marker = template.IndexOf(Placeholder, StringComparison.Ordinal);
        if (spec.Type != "search" || marker < 0 || marker != template.LastIndexOf(Placeholder, StringComparison.Ordinal)
            || template.IndexOf('?') <= 0 || marker <= template.IndexOf('?')
            || template.Contains('#') || template.Contains('\\') || template.Any(c=>char.IsWhiteSpace(c) || char.IsControl(c))
            || !Uri.TryCreate(template.Replace(Placeholder, "test"), UriKind.Absolute, out var url)
            || url.Scheme != Uri.UriSchemeHttps || url.HostNameType != UriHostNameType.Dns
            || !url.IsDefaultPort || url.UserInfo.Length != 0 || url.IsLoopback)
            throw new InvalidDataException();
        Host = url.IdnHost;
    }

    public Task<PluginResult> QueryAsync(string argument, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (argument.Length == 0 && template.Contains(Placeholder))
            return Task.FromResult(new PluginResult([], Name + " · 请输入内容"));
        if (Host == null)
        {
            var value = template.Replace(Placeholder, argument);
            var copy = new PluginAction("复制文本", Name, Shortcut:PluginShortcut.Copy, CopyText:value);
            return Task.FromResult(new PluginResult([new("copy",value,"Enter 复制 · "+Name,[copy])]));
        }
        var url = new Uri(template.Replace(Placeholder, Uri.EscapeDataString(argument)));
        if (url.IdnHost != Host || url.AbsoluteUri.Length > 8192)
            return Task.FromResult(new PluginResult([], "搜索内容过长，请缩短后重试。"));
        var web = new PluginAction("打开网站", Host, Web:url,
            Confirmation:$"将搜索内容发送到 {url.IdnHost} 并在浏览器中打开？\n网址可能保留在浏览器历史记录中。");
        return Task.FromResult(new PluginResult([new("search",Name+" · "+argument,"Enter 搜索 · "+Host,[web])]));
    }

    internal static Dictionary<string,ExternalPlugin> Discover(string root, IEnumerable<PluginSlot> builtIns,
        out List<string> issues)
    {
        issues = [];
        var found = new Dictionary<string,ExternalPlugin>();
        var reserved = builtIns.Select(x=>x.Keyword).ToHashSet();
        try
        {
            var parent = new DirectoryInfo(root);
            if (!parent.Exists) return found;
            if (parent.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException();
            var folders = parent.EnumerateDirectories().Take(65).ToArray();
            if (folders.Length > 64)
            {
                issues.Add("外部插件目录超过 64 个，请移除多余目录后刷新。");
                return found;
            }
            foreach (var folder in folders)
            {
                try
                {
                    if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException();
                    var file = new FileInfo(Path.Combine(folder.FullName,"plugin.json"));
                    if (!file.Exists || file.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException();
                    using var input = file.OpenRead();
                    if (input.Length is < 1 or > 16384) throw new InvalidDataException();
                    var data = new byte[(int)input.Length];
                    input.ReadExactly(data);
                    var plugin = new ExternalPlugin(data);
                    if (!reserved.Add(plugin.Keyword))
                    {
                        found.Remove(plugin.Keyword);
                        issues.Add($"{folder.Name} 的关键词 {plugin.Keyword} 重复，请修改后刷新。");
                        continue;
                    }
                    found.Add(plugin.Keyword,plugin);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or ArgumentException or FormatException)
                {
                    issues.Add($"{folder.Name} 无法加载，请检查 plugin.json 后刷新。");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            issues.Add("无法读取插件目录，请检查访问权限后刷新。");
        }
        return found;
    }
}
