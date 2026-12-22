using System.IO;
using Anzu.Plugins;
using Anzu.Plugins.Translation;
using Anzu.Plugins.SystemTools;

namespace Anzu.App;

// Built-ins are lazy factories. User folders only supply validated manifests.
internal sealed partial class AppPlugins
{
    private readonly Lazy<object> translation;
    public TranslationSettings Translation => (TranslationSettings)translation.Value;
    private readonly Options options;
    private readonly PluginSlot[] builtIns;
    public PluginRegistry Registry { get; private set; } = null!;
    public IReadOnlyDictionary<string,ExternalPlugin> External { get; private set; } = null!;
    public IReadOnlyList<string> Issues { get; private set; } = [];
    public string PluginFolder { get; } = Path.Combine(LocalStore.Root,"plugins");

    public bool HasTranslationSettings(PluginSlot slot) => slot.Keyword=="fy";
    public bool AllowsWeb(PluginSlot slot,string host) => External.TryGetValue(slot.Keyword,out var plugin) && plugin.Host==host;

    private TranslationSettings LoadTranslation()
    {
        var provider=options.TranslationService switch
        {
            "DeepSeek"=>TranslationProvider.DeepSeek,
            "Qwen"=>TranslationProvider.Qwen,
            "Baidu"=>TranslationProvider.Baidu,
            "Azure"=>TranslationProvider.Azure,
            _ when options.UseBaiduTranslation=>TranslationProvider.Baidu,
            _ when File.Exists(Path.Combine(LocalStore.Root,"translator.dpapi"))=>TranslationProvider.Azure,
            _=>TranslationProvider.DeepSeek
        };
        return new TranslationSettings(LocalStore.Root,provider) { AutoTranslate=Automatic(provider) };
    }

    public bool Automatic(TranslationProvider provider) => provider switch
    {
        TranslationProvider.DeepSeek=>options.DeepSeekAutoTranslate,
        TranslationProvider.Qwen=>options.QwenAutoTranslate,
        TranslationProvider.Baidu=>options.BaiduAutoTranslate,
        _=>options.AutoTranslate
    };

    public void SetAutomatic(bool value)
    {
        Translation.AutoTranslate=value;
        switch (Translation.Provider)
        {
            case TranslationProvider.DeepSeek: options.DeepSeekAutoTranslate=value; break;
            case TranslationProvider.Qwen: options.QwenAutoTranslate=value; break;
            case TranslationProvider.Baidu: options.BaiduAutoTranslate=value; break;
            default: options.AutoTranslate=value; break;
        }
    }

    public AppPlugins(Options options,Func<string,string?>? shortcutName=null,Func<string?>? directory=null)
    {
        this.options=options;
        currentDirectory=directory??(()=>null);
        translation=new(()=>LoadTranslation());
        builtIns=[
            new("fy", "快速翻译", "fy hello    中英互译，也可用 fy ja 你好 指定日语", ()=>new TranslationPlugin(Translation)),
            new("kill", "进程管理", "kill 微信    按名称或 PID 查找，强制结束前会确认", ()=>new ProcessPlugin(shortcutName)),
            new("port", "端口查询", "port 8080    查看本机 TCP 监听和 UDP 占用", ()=>new PortPlugin(()=>!options.DisabledPlugins.Contains("kill"),shortcutName))
        ];
        Reload();
    }

    public bool Reload()
    {
        var all=builtIns.Concat(CommandSlots()).ToArray();
        var found=ExternalPlugin.Discover(PluginFolder,all,out var issues);
        var slots=found.Values.Select(p=>new PluginSlot(p.Keyword,p.Name,p.Description,()=>p));
        Registry=new PluginRegistry(all.Concat(slots),keyword=>commandIds.TryGetValue(keyword,out var id)
            ? !options.DisabledCommands.Contains(id)
            : found.TryGetValue(keyword,out var plugin)
            ? options.EnabledExternalPlugins.GetValueOrDefault(keyword)==plugin.Fingerprint
            : !options.DisabledPlugins.Contains(keyword));
        External=found;
        Issues=issues;
        var stale=options.EnabledExternalPlugins.Where(pair=>
            !found.TryGetValue(pair.Key,out var current) || current.Fingerprint!=pair.Value).ToArray();
        foreach (var item in stale) options.EnabledExternalPlugins.Remove(item.Key);
        return stale.Length>0;
    }

    public int AddExamples()
    {
        var root=Directory.CreateDirectory(PluginFolder);
        if (root.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException();
        int added=0;
        foreach (var id in new[]{"github","greeting"})
        {
            var path=Path.Combine(root.FullName,id);
            if (Path.Exists(path)) continue;
            var folder=Directory.CreateDirectory(path);
            if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException();
            using var data=typeof(AppPlugins).Assembly.GetManifestResourceStream(id+".plugin.json") ?? throw new IOException();
            using var output=new FileStream(Path.Combine(path,"plugin.json"),FileMode.CreateNew,FileAccess.Write);
            data.CopyTo(output);
            added++;
        }
        return added;
    }

    public void SetEnabled(PluginSlot slot,bool enabled)
    {
        if (commandIds.TryGetValue(slot.Keyword,out var id))
        {
            if (enabled) options.DisabledCommands.Remove(id);
            else options.DisabledCommands.Add(id);
        }
        else if (External.TryGetValue(slot.Keyword,out var plugin))
        {
            if (enabled) options.EnabledExternalPlugins[slot.Keyword]=plugin.Fingerprint;
            else options.EnabledExternalPlugins.Remove(slot.Keyword);
        }
        else if (enabled) options.DisabledPlugins.Remove(slot.Keyword);
        else options.DisabledPlugins.Add(slot.Keyword);
    }
}
