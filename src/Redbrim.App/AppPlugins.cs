using System.IO;
using Anzu.Plugins;
using Anzu.Plugins.Translation;
using Anzu.Plugins.SystemTools;

namespace Redbrim.App;

// Built-ins are lazy factories. User folders only supply validated manifests.
internal sealed class AppPlugins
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
    public bool AllowsWeb(PluginSlot slot,string host) => slot.Keyword=="fy"
        ? host=="translate.google.com"
        : External.TryGetValue(slot.Keyword,out var plugin) && plugin.Host==host;

    public AppPlugins(Options options,Func<string,string?>? shortcutName=null)
    {
        translation=new(()=>new TranslationSettings(LocalStore.Root) { AutoTranslate=options.AutoTranslate });
        this.options=options;
        builtIns=[
            new("fy", "快速翻译", "fy hello    中英互译，也可用 fy ja 你好 指定日语", ()=>new TranslationPlugin(Translation)),
            new("kill", "进程管理", "kill 微信    按名称或 PID 查找，强制结束前会确认", ()=>new ProcessPlugin(shortcutName)),
            new("port", "端口查询", "port 8080    查看本机 TCP 监听和 UDP 占用", ()=>new PortPlugin(()=>!options.DisabledPlugins.Contains("kill"),shortcutName))
        ];
        Reload();
    }

    public bool Reload()
    {
        var found=ExternalPlugin.Discover(PluginFolder,builtIns,out var issues);
        var slots=found.Values.Select(p=>new PluginSlot(p.Keyword,p.Name,p.Description,()=>p));
        Registry=new PluginRegistry(builtIns.Concat(slots),keyword=>found.TryGetValue(keyword,out var plugin)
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
        if (External.TryGetValue(slot.Keyword,out var plugin))
        {
            if (enabled) options.EnabledExternalPlugins[slot.Keyword]=plugin.Fingerprint;
            else options.EnabledExternalPlugins.Remove(slot.Keyword);
        }
        else if (enabled) options.DisabledPlugins.Remove(slot.Keyword);
        else options.DisabledPlugins.Add(slot.Keyword);
    }
}
