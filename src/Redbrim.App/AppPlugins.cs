using Anzu.Plugins;
using Anzu.Plugins.Translation;
using Anzu.Plugins.SystemTools;

namespace Redbrim.App;

// This is the composition root. No DLL scanning, constructors or network I/O at launcher startup.
internal sealed class AppPlugins
{
    private readonly Lazy<object> translation;
    public TranslationSettings Translation => (TranslationSettings)translation.Value;
    public PluginRegistry Registry { get; }

    public bool HasTranslationSettings(PluginSlot slot) => slot.Keyword=="fy";
    public bool AllowsWeb(PluginSlot slot,string host) => slot.Keyword=="fy" && host=="translate.google.com";

    public AppPlugins(Options options,Func<string,string?>? shortcutName=null)
    {
        translation=new(()=>new TranslationSettings(LocalStore.Root) { AutoTranslate=options.AutoTranslate });
        Registry=new PluginRegistry([
            new("fy", "快速翻译", "fy hello    中英互译，也可用 fy ja 你好 指定日语", ()=>new TranslationPlugin(Translation)),
            new("kill", "进程管理", "kill 微信    按名称或 PID 查找，强制结束前会确认", ()=>new ProcessPlugin(shortcutName)),
            new("port", "端口查询", "port 8080    查看本机 TCP 监听和 UDP 占用", ()=>new PortPlugin(()=>!options.DisabledPlugins.Contains("kill"),shortcutName))
        ],keyword=>!options.DisabledPlugins.Contains(keyword));
    }
}
