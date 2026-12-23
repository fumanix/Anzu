using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Anzu.App.Sources;

namespace Anzu.App;

internal sealed class Row(Hit item,bool pinned) : INotifyPropertyChanged
{
    public Hit Item => item;
    public string Title => item.Name;
    public int TitleSize => item.Kind==Kind.Number ? 20 : 16;
    public string Pin => pinned ? "\uE718" : "";
    public bool IsCommand => item.CommandId!=null;
    public bool CanExpand => !IsCommand && item.Kind!=Kind.Action && item.Plugin?.Actions.Count!=0;
    public string Glyph => item.Kind switch
    {
        Kind.Plugin => item.Plugin!.Glyph,
        Kind.Action when item.Command?.Shortcut == Anzu.Plugins.PluginShortcut.Copy => "\uE8C8",
        Kind.Action when item.Command?.Shortcut == Anzu.Plugins.PluginShortcut.Reveal => "\uE8B7",
        Kind.Action when item.Command?.Settings == true => "\uE713",
        Kind.Action when item.Command?.Shortcut == Anzu.Plugins.PluginShortcut.Force => "\uE711",
        Kind.Number => "\uE8EF", Kind.Directory => "\uE8B7", Kind.App => "\uECAA",
        Kind.Action => item.Verb switch
        {
            Verb.Copy => "\uE8C8", Verb.Favorite => "\uE718", Verb.Reveal => "\uE721", _ => "\uE8A7"
        },
        _ => "\uE8A5"
    };
    public string Subtitle
    {
        get=>preview??item.Detail;
        set { if (preview==value) return; preview=value; Notify(nameof(Subtitle)); }
    }
    private string? preview;
    public string Hint
    {
        get=>actionHint??hint;
        set { if (hint==value) return; hint=value; Notify(nameof(Hint)); }
    }
    private string hint="";
    private string? actionHint;
    public void PreviewAppAction(ModifierKeys modifiers)
    {
        var value=item.Kind==Kind.App && item.Path!=null ? modifiers switch
        {
            ModifierKeys.Control => "定位",
            ModifierKeys.Shift => "复制",
            _ => null
        } : null;
        if (actionHint==value) return;
        actionHint=value;
        Notify(nameof(Hint));
    }
    public Visibility GlyphVisibility => Icon==null ? Visibility.Visible : Visibility.Collapsed;
    public ImageSource? Icon { get; private set; } = item.CommandId is {} id ? CommandArt.Get(id) : null;
    public bool LoadingIcon { get; set; }
    public void SetIcon(ImageSource? image)
    {
        Icon=image;
        Notify(nameof(Icon));
        Notify(nameof(GlyphVisibility));
    }
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Notify(string name)=>PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(name));
}

internal partial class LauncherWindow
{
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct ShellInfo
    {
        public nint Icon;
        public int Index,Attributes;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=80)] public string Type;
    }
    [DllImport("shell32",CharSet=CharSet.Unicode)] private static extern nint SHGetFileInfo(string path,int attributes,out ShellInfo info,int size,uint flags);
    [DllImport("user32")] private static extern bool DestroyIcon(nint icon);
    [DllImport("shell32",CharSet=CharSet.Unicode)] private static extern uint ExtractIconEx(string path,int index,out nint large,nint small,uint count);
    private readonly Dictionary<string,Task<ImageSource?>> icons=new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim iconSlots=new(3);

    private void LoadIcon(object sender,RoutedEventArgs e)=>LoadImage((Image)sender);
    private void IconChanged(object sender,DependencyPropertyChangedEventArgs e)=>LoadImage((Image)sender);
    private void LoadImage(Image image)
    {
        if (image.IsLoaded && image.DataContext is Row row) _ = UpdateIconAsync(row);
    }

    private async Task UpdateIconAsync(Row row)
    {
        if (row.Icon!=null || row.LoadingIcon || disposing) return;
        var pluginPath=row.Item.Plugin?.AppIconPath;
        var path=pluginPath??row.Item.Path;
        if (string.IsNullOrEmpty(path)) return;
        bool app=pluginPath!=null || row.Item.Kind==Kind.App, directory=row.Item.Kind==Kind.Directory;
        var key=app ? path : directory ? "folder" : "doc"+Path.GetExtension(path);
        row.LoadingIcon=true;
        if (!icons.TryGetValue(key,out var task))
        {
            if (icons.Count>=512) icons.Remove(icons.Keys.First());
            icons[key]=task=ReadIconAsync(app ? path : directory ? "folder" : "file"+Path.GetExtension(path),app,directory);
        }
        var source=await task;
        row.LoadingIcon=false;
        if (source==null)
        {
            if (icons.GetValueOrDefault(key)==task) icons.Remove(key);
        }
        else if (!disposing) row.SetIcon(source);
    }
    private async Task<ImageSource?> ReadIconAsync(string name,bool app,bool directory)
    {
        await iconSlots.WaitAsync();
        try
        {
            if (disposing) return null;
            return await Task.Run<ImageSource?>(()=>
            {
                nint icon=0;
                if (app)
                {
                    if (!name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) || !FileSources.DirectPath(name)) return null;
                    // Prefer the executable resource over a shell-cached generic application icon.
                    ExtractIconEx(name,0,out icon,0,1);
                }
                if (icon==0)
                {
                    if (SHGetFileInfo(name,directory ? 16 : 128,out var info,Marshal.SizeOf<ShellInfo>(),app ? 0x100u : 0x110u)==0 || info.Icon==0) return null;
                    icon=info.Icon;
                }
                try
                {
                    var bitmap=Imaging.CreateBitmapSourceFromHIcon(icon,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
                    bitmap.Freeze();
                    return bitmap;
                }
                finally { DestroyIcon(icon); }
            });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
        finally { iconSlots.Release(); }
    }
}
