using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

namespace Redbrim.App;

internal static class BuiltInPlugins
{
    // Development builds use project references. The installer keeps these two libraries in plugins/.
    [ModuleInitializer]
    internal static void Register()
    {
        AssemblyLoadContext.Default.Resolving += (context, assembly) =>
        {
            if (assembly.Name is not ("Anzu.Plugins.Translation" or "Anzu.Plugins.SystemTools")) return null;
            var folder = Path.Combine(AppContext.BaseDirectory, "plugins");
            var path = Path.Combine(folder, assembly.Name + ".dll");
            if (!File.Exists(path) || (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0 ||
                (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return null;
            return context.LoadFromAssemblyPath(path);
        };
    }
}
