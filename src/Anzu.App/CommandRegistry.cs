using Anzu.Plugins;
using Anzu.Plugins.SystemTools;
using System.IO;

namespace Anzu.App;

internal sealed partial class AppPlugins
{
    private readonly Func<string?> currentDirectory;
    private readonly Dictionary<string,string> commandIds=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,PluginSlot> commands=new();
    public IReadOnlyDictionary<string,PluginSlot> Commands => commands;

    // Keep the shell usable even if the optional SystemTools assembly is missing.
    private static IReadOnlyDictionary<string,string> CommandNames() => CommandPlugin.Names;

    private IEnumerable<PluginSlot> CommandSlots()
    {
        commandIds.Clear();
        commands.Clear();
        IReadOnlyDictionary<string,string> names;
        try { names=CommandNames(); }
        catch (Exception e) when (e is FileNotFoundException or FileLoadException or TypeLoadException or BadImageFormatException)
        { yield break; }
        foreach (var (id,name) in names)
        {
            var keyword=options.CommandKeywords.GetValueOrDefault(id) ?? id;
            if (!ValidKeyword(keyword) || keyword!=id && names.ContainsKey(keyword) ||
                builtIns.Any(s=>s.Keyword==keyword) || commandIds.ContainsKey(keyword)) keyword=id;
            commandIds.Add(keyword,id);
            var slot=new PluginSlot(keyword,name,id=="touch" ? keyword+" 会议记录.md" : keyword,
                ()=>new CommandPlugin(id,keyword,currentDirectory),acceptsBareKeyword:true);
            commands.Add(id,slot);
            yield return slot;
        }
    }

    private static bool ValidKeyword(string value) => value.Length is >=1 and <=10 && value.All(char.IsAsciiLetterLower);

    public string? RenameCommand(string id,string value)
    {
        value=value.Trim().ToLowerInvariant();
        if (value==commands[id].Keyword) return null;
        if (!ValidKeyword(value)) return "关键词须为 1–10 个英文字母。";
        if ((value!=id && commands.ContainsKey(value)) || Registry.Slots.Any(s=>s.Keyword==value))
            return "关键词已被占用，请换一个。";
        if (id==value) options.CommandKeywords.Remove(id);
        else options.CommandKeywords[id]=value;
        Reload();
        return null;
    }

    public async Task<PluginResult> QueryAsync(PluginSlot slot,string argument,CancellationToken token)
    {
        var registry=Registry;
        var result=await registry.QueryAsync(slot,argument,token);
        if (argument.Length!=0 || result.Items.Count==0 || !commandIds.TryGetValue(slot.Keyword,out var id)
            || id is not ("cmd" or "psh") || !commands.TryGetValue(id+"a",out var admin)
            || !registry.IsEnabled(admin) || !admin.Keyword.StartsWith(slot.Keyword,StringComparison.Ordinal)) return result;
        var elevated=await registry.QueryAsync(admin,"",token);
        return result with { Items=[..result.Items,..elevated.Items] };
    }
}
