using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Redbrim.App.Sources;

namespace Redbrim.App;

internal sealed class Row(Hit item,bool pinned) : INotifyPropertyChanged
{
    public Hit Item => item;
    public string Title => item.Name;
    public int TitleSize => item.Kind==Kind.Number ? 20 : 16;
    public string Pin => pinned ? "\uE718" : "";
    public bool CanExpand => item.Kind!=Kind.Action && item.Plugin?.Actions.Count!=0;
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
        get=>hint;
        set { if (hint==value) return; hint=value; Notify(nameof(Hint)); }
    }
    private string hint="";
    public Visibility GlyphVisibility => Icon==null ? Visibility.Visible : Visibility.Collapsed;
    public ImageSource? Icon { get; private set; }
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
    private readonly Dictionary<string,Task<ImageSource?>> icons=new();
    private readonly SemaphoreSlim iconSlots=new(3);

    private void LoadIcon(object sender,RoutedEventArgs e)=>_ = UpdateIconAsync((Image)sender);
    private void IconChanged(object sender,DependencyPropertyChangedEventArgs e)=>_ = UpdateIconAsync((Image)sender);

    private async Task UpdateIconAsync(Image image)
    {
        if (!image.IsLoaded || image.DataContext is not Row row || row.Icon!=null) return;
        var pluginPath=row.Item.Plugin?.AppIconPath;
        var path=pluginPath??row.Item.Path;
        if (string.IsNullOrEmpty(path)) return;
        bool app=pluginPath!=null || row.Item.Kind==Kind.App, directory=row.Item.Kind==Kind.Directory;
        var key=app ? path : directory ? "folder" : "doc"+Path.GetExtension(path);
        if (!icons.TryGetValue(key,out var task))
        {
            if (icons.Count>=512) icons.Remove(icons.Keys.First());
            icons[key]=task=ReadIconAsync(app ? path : directory ? "folder" : "file"+Path.GetExtension(path),app,directory,pluginPath!=null);
        }
        var source=await task;
        if (image.DataContext==row && !disposing) row.SetIcon(source);
    }
    private async Task<ImageSource?> ReadIconAsync(string name,bool app,bool directory,bool pluginApp)
    {
        await iconSlots.WaitAsync();
        try
        {
            if (disposing) return null;
            return await Task.Run<ImageSource?>(()=>
            {
                if (pluginApp && (!name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) || !FileSources.DirectPath(name))) return null;
                if (SHGetFileInfo(name,directory ? 16 : 128,out var info,Marshal.SizeOf<ShellInfo>(),app ? 0x100u : 0x110u)==0 || info.Icon==0) return null;
                try
                {
                    var bitmap=Imaging.CreateBitmapSourceFromHIcon(info.Icon,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
                    bitmap.Freeze();
                    return bitmap;
                }
                finally { DestroyIcon(info.Icon); }
            });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
        finally { iconSlots.Release(); }
    }
}
