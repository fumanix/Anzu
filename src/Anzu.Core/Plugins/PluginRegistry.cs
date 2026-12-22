namespace Anzu.Plugins;

/// Only the composition root supplies factories. Never discover code in writable user folders.
public sealed class PluginSlot(string keyword, string name, string example, Func<ICommandPlugin> create, bool acceptsBareKeyword = false)
{
    private readonly Lazy<ICommandPlugin> instance = new(create);
    public string Keyword { get; } = keyword;
    public string Name { get; } = name;
    public string Example { get; } = example;
    public bool AcceptsBareKeyword { get; } = acceptsBareKeyword;
    public bool IsLoaded => instance.IsValueCreated;

    internal Task<PluginResult> QueryAsync(string argument, CancellationToken token)
    {
        var plugin = instance.Value;
        if (plugin.Keyword != Keyword) throw new InvalidOperationException("Unexpected plugin identity.");
        return plugin.QueryAsync(argument, token);
    }
}

public sealed class PluginRegistry
{
    private readonly Dictionary<string,PluginSlot> slots = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string,bool> enabled;

    public PluginRegistry(IEnumerable<PluginSlot> entries, Func<string,bool> enabled)
    {
        this.enabled = enabled;
        foreach (var slot in entries)
        {
            if (string.IsNullOrEmpty(slot.Keyword) || !slot.Keyword.All(char.IsAsciiLetterLower) ||
                !slots.TryAdd(slot.Keyword,slot)) throw new ArgumentException("Invalid or duplicate plugin keyword.");
        }
    }

    public IEnumerable<PluginSlot> Slots => slots.Values;
    public bool IsEnabled(PluginSlot slot) => slots.GetValueOrDefault(slot.Keyword)==slot && enabled(slot.Keyword);

    public PluginSlot? Match(string raw, out string argument)
    {
        argument="";
        var text=raw.TrimStart();
        int split=text.IndexOfAny([' ', '\t', '\u3000']);
        if (split<0) return slots.TryGetValue(text,out var exact) && exact.AcceptsBareKeyword && IsEnabled(exact) ? exact : null;
        if (split==0 || !slots.TryGetValue(text[..split],out var slot)) return null;
        argument=text[(split+1)..].Trim();
        // Retain the explicit route even when disabled. Never forward its argument to other sources.
        return slot;
    }

    public Task<PluginResult> QueryAsync(PluginSlot slot,string argument,CancellationToken token) =>
        DispatchAsync(slot, ct => slot.QueryAsync(argument,ct),token);

    public async Task<PluginResult> DispatchAsync(PluginSlot slot,
        Func<CancellationToken,Task<PluginResult>> operation, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!IsEnabled(slot)) return new([],slot.Name+"已关闭，可在偏好设置的“插件”中开启。");
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        var ct=deadline.Token;
        try
        {
            var result=await Task.Run(()=>operation(ct),ct).WaitAsync(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in result.Items)
            {
                if (string.IsNullOrWhiteSpace(row.Id) || !seen.Add(row.Id) ||
                    row.Actions.FirstOrDefault()?.Shortcut==PluginShortcut.Force)
                    throw new InvalidOperationException("Invalid plugin row.");
                foreach (var action in row.Actions)
                {
                    if (action.Shortcut==PluginShortcut.Force && (action.Run==null || string.IsNullOrWhiteSpace(action.Confirmation)))
                        throw new InvalidOperationException("Missing confirmation.");
                    if (action.Web is {} uri && (uri.Scheme!=Uri.UriSchemeHttps ||
                        !uri.IsDefaultPort || uri.UserInfo.Length!=0 || string.IsNullOrWhiteSpace(action.Confirmation)))
                        throw new InvalidOperationException("Invalid web action.");
                }
            }
            return result;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { return new([],slot.Name+"响应超时，请重试。"); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            token.ThrowIfCancellationRequested();
            return new([],slot.Name+"暂不可用，请检查插件设置或重新安装。");
        }
    }
}
