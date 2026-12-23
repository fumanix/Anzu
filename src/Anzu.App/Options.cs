using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace Anzu.App;

internal sealed class Options
{
    public int SchemaVersion { get; set; } = 1;
    public string Hotkey { get; set; } = "Alt+Space";
    public string Theme { get; set; } = "Dark";
    public string Accent { get; set; } = "Blue";
    public bool Apps { get; set; } = true;
    public bool WindowsSearch { get; set; } = true;
    public bool Directory { get; set; } = true;
    public bool Calculator { get; set; } = true;
    public bool Everything { get; set; }
    public bool AutoCheckUpdates { get; set; } = true;
    public DateTimeOffset? LastUpdateCheck { get; set; }
    public string? AvailableUpdate { get; set; }
    public HashSet<string> DisabledPlugins { get; set; } = new();
    public Dictionary<string,string> EnabledExternalPlugins { get; set; } = new();
    public Dictionary<string,string> CommandKeywords { get; set; } = new();
    public HashSet<string> DisabledCommands { get; set; } = new();
    public string? TranslationService { get; set; }
    public bool DeepSeekAutoTranslate { get; set; } = true;
    public bool QwenAutoTranslate { get; set; } = true;
    public bool AutoTranslate { get; set; } = true;
    public bool UseBaiduTranslation { get; set; }
    public bool BaiduAutoTranslate { get; set; } = true;

    public void ApplyTheme()
    {
        bool dark = Theme != "Light" && (Theme != "System" ||
            Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is 0);
        bool blue = Accent != "Crimson";
        void Set(string name, string night, string day, Color contrast)
        {
            Color color = SystemParameters.HighContrast ? contrast :
                (Color)ColorConverter.ConvertFromString(dark ? night : day);
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            Application.Current.Resources[name + "Brush"] = brush;
        }
        var bg = SystemColors.WindowColor;
        var fg = SystemColors.WindowTextColor;
        Set("Surface","#FA1E1F23","#FAF9FAFC",bg);
        Set("Text","#F6F7FA","#1E2026",fg);
        Set("Muted","#AEB2BD","#606471",fg);
        Set("Separator","#1AFFFFFF","#1C171923",fg);
        Set("WindowEdge","#2EFFFFFF","#BDFFFFFF",fg);
        Set("Hover","#0EFFFFFF","#0B1A2332",bg);
        Set("SubtleSurface","#0BFFFFFF","#08131B2C",bg);
        Set("PrefsSide","#1C1F27","#F3F6FC",bg);
        Set("PrefsPane","#22252D","#FFFFFF",bg);
        Set("PrefsBox","#22252D","#FFFFFF",bg);
        Set("PrefsControl","#323640","#FFFFFF",bg);
        Set("PrefsTint","#2A2E37","#F3F5F9",bg);
        Set("PrefsMuted","#B6BECD","#606B7E",fg);
        Set("PrefsBorder","#484E5A","#D8DDE7",fg);
        Set("PrefsLine","#373B45","#E7EAF0",fg);
        Set("PrefsOff","#555E70","#A9B3C3",fg);
        Set("DangerSurface","#4C2E37","#FFF2F3",bg);
        Set("DangerText","#FFB6BE","#B52B35",fg);
        Set("PrefsSelection",blue ? "#2A3953" : "#482934",blue ? "#DFE9FD" : "#FCE6EB",bg);
        Set("PrefsTile",blue ? "#2B3C5C" : "#522638",blue ? "#EDF2FF" : "#FDECF0",bg);
        var accent = blue ? "#2563EB" : "#CE233E";
        Set("Accent",accent,accent,SystemColors.HighlightColor);
        Set("SelectedText","#FFFFFF","#FFFFFF",SystemColors.HighlightTextColor);
        Set("LinkCaret",blue ? "#8BBAFF" : "#FFFF98A7",blue ? "#1553CC" : "#B81331",SystemColors.HotTrackColor);
    }
}

internal sealed class Usage
{
    public Guid Generation { get; set; }
    public Dictionary<string,int> Launches { get; set; } = new();
    public Dictionary<string,string> Favorites { get; set; } = new();
}

internal static class LocalStore
{
    internal static string Root { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Anzu");
    private static string Location<T>() => Path.Combine(Root,typeof(T)==typeof(Usage) ? "state" : "settings", typeof(T).Name+".json");

    public static T Load<T>() where T : new()
    {
        try
        {
            var data = JsonSerializer.Deserialize<T>(File.ReadAllBytes(Location<T>())) ?? new T();
            if (data is Options options)
            {
                options.CommandKeywords ??= new();
                options.DisabledCommands ??= new();
                options.DisabledPlugins ??= new();
                options.EnabledExternalPlugins ??= new();
                options.Hotkey ??= "";
                if (options.Theme is not ("Dark" or "Light" or "System")) options.Theme = "Dark";
                if (options.Accent is not ("Blue" or "Crimson")) options.Accent = "Blue";
            }
            if (data is Usage usage)
            {
                usage.Launches ??= new();
                usage.Favorites ??= new();
                foreach (var key in usage.Favorites.Where(x => string.IsNullOrEmpty(x.Value)).Select(x => x.Key).ToArray())
                    usage.Favorites.Remove(key);
            }
            return data;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return new T(); }
    }

    public static bool Save<T>(T data) => Write(data, false);

    public static bool ClearHistory(out Usage empty)
    {
        empty = new Usage { Generation = Guid.NewGuid() };
        return Write(empty, true);
    }

    private static bool Write<T>(T data, bool clearing)
    {
        string path = Location<T>();
        string temp = path+"."+Guid.NewGuid().ToString("N")+".tmp";
        bool created = false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // Sessions share this user's history. Hold the lock through the generation check and rename.
            using var guard = data is Usage
                ? new FileStream(path+".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)
                : null;
            if (!clearing && data is Usage usage)
            {
                try
                {
                    var current = JsonSerializer.Deserialize<Usage>(File.ReadAllBytes(path));
                    if (current?.Generation != usage.Generation) return false;
                }
                catch (FileNotFoundException) when (usage.Generation == Guid.Empty) { }
            }
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                JsonSerializer.Serialize(stream,data);
                stream.Flush(true);
            }
            File.Move(temp,path,true);
            created = false;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return false; }
        finally
        {
            if (created)
            {
                try { File.Delete(temp); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }
}
