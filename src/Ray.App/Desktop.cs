using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace Ray.App;

internal sealed class Desktop : IDisposable
{
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    private struct TrayData
    {
        public int Size;
        public nint Window;
        public int Id, Flags, Callback;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string Tip;
        public int State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=256)] public string Info;
        public int Timeout;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=64)] public string Title;
        public int InfoFlags;
        public Guid Guid;
        public nint Balloon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public RECT Screen, Work; public int Flags; }
    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int L,T,R,B; }

    [DllImport("user32")] private static extern bool RegisterHotKey(nint h,int id,uint modifiers,int key);
    [DllImport("user32")] private static extern bool UnregisterHotKey(nint h,int id);
    [DllImport("user32",CharSet=CharSet.Unicode)] private static extern int RegisterWindowMessage(string name);
    [DllImport("shell32",CharSet=CharSet.Unicode)] private static extern bool Shell_NotifyIcon(int command,ref TrayData data);
    [DllImport("user32",CharSet=CharSet.Unicode)] private static extern nint LoadImage(nint h,string path,int type,int x,int y,int flags);
    [DllImport("user32")] private static extern bool DestroyIcon(nint icon);
    [DllImport("user32")] private static extern nint GetForegroundWindow();
    [DllImport("user32")] private static extern nint MonitorFromWindow(nint hwnd,int fallback);
    [DllImport("user32")] private static extern bool GetMonitorInfo(nint monitor,ref MonitorInfo info);
    [DllImport("user32")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("shcore")] private static extern int GetDpiForMonitor(nint monitor,int type,out uint x,out uint y);
    [DllImport("user32",CharSet=CharSet.Unicode)] private static extern nint FindWindow(string type,string? name);
    [DllImport("user32")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("shell32",CharSet=CharSet.Unicode)] private static extern int SHParseDisplayName(string path,nint ctx,out nint pidl,uint attr,nint result);
    [DllImport("shell32")] private static extern int SHOpenFolderAndSelectItems(nint pidl,uint count,nint items,uint flags);
    [DllImport("shell32",CharSet=CharSet.Unicode)] internal static extern int SetCurrentProcessExplicitAppUserModelID(string id);

    internal static bool Reveal(string path)
    {
        if (SHParseDisplayName(path,0,out var item,0,0)!=0) return false;
        try { return SHOpenFolderAndSelectItems(item,0,0,0)==0; }
        finally { Marshal.FreeCoTaskMem(item); }
    }

    public static void Position(LauncherWindow window)
    {
        var monitor = MonitorFromWindow(GetForegroundWindow(),1);
        var info = new MonitorInfo { Size=Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info)) return;
        double scale = GetDpiForMonitor(monitor,0,out var dpi,out _) == 0 ? dpi/96d : 1;
        var work = info.Work;
        double w = (work.R-work.L)/scale, h = (work.B-work.T)/scale;
        window.SetBounds(Math.Min(640,w-24),Math.Clamp((int)((h*.76-218)/52),1,6));
        // Move using physical monitor coordinates. WPF Left/Top use the current window DPI.
        var handle = new WindowInteropHelper(window).EnsureHandle();
        SetWindowPos(handle,0,work.L+(int)((w-window.Width)*scale/2),
            work.T+(int)(h*.24*scale)- (int)(window.SurfaceMargin*scale),0,0,0x15);
    }
    [DllImport("user32")] private static extern bool SetWindowPos(nint h,nint after,int x,int y,int w,int height,int flags);

    private readonly HwndSource source;
    private readonly LauncherWindow window;
    private readonly int taskbar = RegisterWindowMessage("TaskbarCreated");
    private int currentId;
    private string currentGesture="";
    private readonly DoubleCtrl doubleCtrl = new();
    private TrayData tray;
    private const int TrayEvent=0x802B;
    private const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";

    public Desktop(LauncherWindow window,bool integrateDesktop)
    {
        this.window=window;
        source=HwndSource.FromHwnd(new WindowInteropHelper(window).EnsureHandle());
        if (!integrateDesktop) return;
        source.AddHook(Message);
        tray = new TrayData { Size=Marshal.SizeOf<TrayData>(), Window=source.Handle, Id=1, Flags=39,
            Guid=new Guid("A6F3639A-66A1-47B4-B019-5FA3F708E99E"), Callback=TrayEvent, Tip="Ray", Info="",Title="" };
        AddTray();
    }
    private void AddTray()
    {
        var size = (int)Math.Round(16*Math.Max(96,GetDpiForWindow(FindWindow("Shell_TrayWnd",null)))/96d);
        var icon=LoadImage(0,Path.Combine(AppContext.BaseDirectory,"RayTray.ico"),1,size,size,16);
        if (tray.Icon!=0) DestroyIcon(tray.Icon);
        tray.Icon=icon;
        if (!Shell_NotifyIcon(0,ref tray) && !Shell_NotifyIcon(1,ref tray))
        {
            // Explorer may bind an existing GUID to the previous version's installation path.
            tray.Flags=7;
            if (!Shell_NotifyIcon(0,ref tray)) Shell_NotifyIcon(1,ref tray);
        }
    }

    public void Notify(string text)
    {
        var notice=tray;
        notice.Flags=0x10 | (tray.Flags & 0x20);
        notice.Title="Ray";
        notice.Info=text;
        notice.InfoFlags=1;
        Shell_NotifyIcon(1,ref notice);
    }

    private nint Message(nint hwnd,int msg,nint w,nint l,ref bool handled)
    {
        if (msg==taskbar || msg==0x2E0) AddTray();
        // Leave WM_INPUT unhandled so Windows can clean up foreground input.
        if (msg==0xFF && currentGesture==DoubleCtrl.Gesture && doubleCtrl.Process(l))
            window.Toggle();
        if (msg==0x312 && currentId!=0 && w==currentId)
        {
            window.Toggle();
            handled=true;
        }
        if (msg==TrayEvent)
        {
            if (l==0x405 && window.KnownUpdate!=null) window.ShowUpdate();
            if (l==0x202) window.OpenPreferences();
            if (l==0x205)
            {
                var menu=new ContextMenu();
                void Item(string label,Action act)
                {
                    var item=new MenuItem { Header=label };
                    item.Click+=(_,_)=>act();
                    menu.Items.Add(item);
                }
                Item("唤起 Ray",()=>window.Wake());
                Item("偏好设置…",window.OpenPreferences);
                if (window.KnownUpdate is {} latest) Item($"发现新版本 {latest}…",window.ShowUpdate);
                else Item("检查更新…",window.CheckUpdates);
                menu.Items.Add(new Separator());
                if (!window.InstallingUpdate) Item("退出 Ray",()=> { if (!window.InstallingUpdate) Application.Current.Shutdown(); });
                SetForegroundWindow(hwnd);
                menu.IsOpen=true;
            }
        }
        return 0;
    }

    public string? SetHotkey(string value)
    {
        if (currentGesture==value) return null;
        int next=currentId==1 ? 2 : 1;
        bool combination=value!="" && value!=DoubleCtrl.Gesture;
        if (value==DoubleCtrl.Gesture)
        {
            if (!doubleCtrl.Register(source.Handle))
                return "无法启用双击 Ctrl，已保留原设置。";
        }
        else if (combination)
        {
            try
            {
                var gesture=(KeyGesture?)new KeyGestureConverter().ConvertFromInvariantString(value);
                if (gesture==null || gesture.Modifiers==ModifierKeys.None ||
                    gesture.Key is Key.None or Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt)
                    return "请选择修饰键和普通键的组合。";
                if (!RegisterHotKey(source.Handle,next,(uint)gesture.Modifiers|0x4000,KeyInterop.VirtualKeyFromKey(gesture.Key)))
                    return "组合键已被占用或不可用，请换一组。原设置已保留。";
            }
            catch (Exception ex) when (ex is FormatException or NotSupportedException or ArgumentException)
            { return "无法识别这个组合，请重新录制。"; }
        }
        // Keep the previous binding until registration of the replacement succeeds.
        if (currentGesture==DoubleCtrl.Gesture && !doubleCtrl.Register(0))
        {
            if (combination) UnregisterHotKey(source.Handle,next);
            return "无法关闭双击 Ctrl，已保留原设置。";
        }
        if (currentId!=0 && !UnregisterHotKey(source.Handle,currentId))
        {
            if (combination) UnregisterHotKey(source.Handle,next);
            if (value==DoubleCtrl.Gesture) doubleCtrl.Register(0);
            return "无法更换快捷键，已保留原设置。";
        }
        currentId=combination ? next : 0;
        currentGesture=value;
        return null;
    }

    private static string StartupCommand => "\""+Environment.ProcessPath+"\" --silent";
    private static bool? ReadStartup(RegistryKey? key)
    {
        if (Environment.ProcessPath is null) return null;
        var current=key?.GetValue("Ray",null,RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (current==null) return false;
        if (string.Equals(current as string,StartupCommand,StringComparison.OrdinalIgnoreCase)) return true;
        return null;
    }

    internal static bool? GetStartup()
    {
        try
        {
            using var key=Registry.CurrentUser.OpenSubKey(RunKey);
            return ReadStartup(key);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        { return null; }
    }

    internal static string? SetStartup(bool enabled)
    {
        try
        {
            using var key=Registry.CurrentUser.CreateSubKey(RunKey);
            if (ReadStartup(key)==null) return "无法确认启动项属于当前程序，已保留原值。";
            if (enabled) key.SetValue("Ray",StartupCommand);
            else key.DeleteValue("Ray",false);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        { return "启动项未修改，请检查当前用户的权限。"; }
    }

    public void Dispose()
    {
        if (currentGesture==DoubleCtrl.Gesture) doubleCtrl.Register(0);
        if (currentId!=0 && !source.IsDisposed) UnregisterHotKey(source.Handle,currentId);
        if (tray.Window!=0) Shell_NotifyIcon(2,ref tray);
        if (tray.Icon!=0) DestroyIcon(tray.Icon);
        if (!source.IsDisposed) source.RemoveHook(Message);
    }
}
