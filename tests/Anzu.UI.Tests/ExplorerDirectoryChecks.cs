using System.IO;
using Anzu.App;

internal static partial class Program
{
    private static void VerifyExplorerDirectory()
    {
        var folder = AppContext.BaseDirectory;
        Check(ExplorerDirectory.LocalDirectory(new Uri(folder).AbsoluteUri) == Path.TrimEndingDirectorySeparator(folder),
            "Explorer resolves the local test directory");
        Check(ExplorerDirectory.LocalDirectory(new Uri(typeof(Program).Assembly.Location).AbsoluteUri) == null,
            "Explorer rejects a file");
        foreach (var url in new[] { "", "shell:Home", "search-ms:query=test", "https://example.org/",
            "file://server/share", "file:////server/share", "file:///C:/folder#fragment" })
            Check(ExplorerDirectory.LocalDirectory(url) == null, "Explorer rejects " + url);
    }
}
