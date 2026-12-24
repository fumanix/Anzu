using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Ray.App;

internal static partial class Program
{
    [DllImport("user32")] private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, int key);
    [DllImport("user32")] private static extern bool UnregisterHotKey(nint hwnd, int id);

    private static void VerifyDoubleCtrl(LauncherWindow window)
    {
        var detector=new DoubleCtrl();
        bool Tap(uint time,int side=1) => detector.Feed(side,false,time) || detector.Feed(side,true,time+35);
        Check(!Tap(10) && Tap(360) && !Tap(420) && !Tap(771) && Tap(830,2),"Ctrl timing, right Ctrl and no triple firing");
        Check(!Tap(1000) && !detector.Feed(1,false,1110) && !detector.Feed(0,false,1120)
            && !detector.Feed(0,true,1140) && !detector.Feed(1,true,1170) && !Tap(1200),"Ctrl shortcuts reset double tap");
        Check(!detector.Feed(1,false,1260) && !detector.Feed(1,false,1270) && !detector.Feed(1,true,1300)
            && !Tap(1330),"auto-repeat ignored");
        Check(!detector.Feed(2,false,1500) && !detector.Feed(2,true,2020) && !Tap(2100),"long press ignored");
        Check(!detector.Feed(1,false,2200,true) && !detector.Feed(1,true,2210) && !Tap(2240),"other held modifier cancels Ctrl");
        Check(!Tap(uint.MaxValue-70) && Tap(55),"tap survives tick wrap");

        using var desktop=new Desktop(window,false);
        Check(desktop.SetHotkey(DoubleCtrl.Gesture)==null,"register background Ctrl input");
        const int id=0x539;
        // Reserve an uncommon combination on the test thread, never the user's normal shortcut.
        Check(RegisterHotKey(0,id,3,KeyInterop.VirtualKeyFromKey(Key.F23)),"reserve conflict fixture");
        try { Check(desktop.SetHotkey("Ctrl+Alt+F23")!=null,"Windows rejects conflicting combination"); }
        finally { UnregisterHotKey(0,id); }
        Check(desktop.SetHotkey("Ctrl+Alt+F23")==null && desktop.SetHotkey(DoubleCtrl.Gesture)==null
            && desktop.SetHotkey("")==null,"switch between registered combination, raw input and tray");
    }

    private static async Task VerifyHotkeyPreferences(PreferencesWindow prefs,Options options)
    {
        var trigger=Descendants<Button>(prefs.PageBody).Single(b=>AutomationProperties.GetName(b)=="唤起快捷键");
        async Task Choose(string title)
        {
            trigger.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(80);
            var menu=trigger.ContextMenu!;
            var items=menu.Items.OfType<MenuItem>().ToArray();
            Check(menu.IsOpen && items.Count(x=>x.IsChecked)==1,"menu selection before "+title);
            if (title=="录制组合键…" && options.Hotkey==DoubleCtrl.Gesture) Save(menu,"prefs-hotkey-menu");
            items.Single(x=>(string)x.Header==title).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await Task.Delay(60);
        }
        void KeyEvent(Key key,RoutedEvent type) => prefs.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(prefs), Environment.TickCount,key) { RoutedEvent=type });

        await Choose("录制组合键…");
        Check(prefs.Overlay.IsVisible && !prefs.SettingsPane.IsEnabled,"hotkey recording isolates preferences");
        prefs.CaptureKey(Key.Space,ModifierKeys.Control);
        KeyEvent(Key.Escape,Keyboard.PreviewKeyDownEvent);
        KeyEvent(Key.Space,Keyboard.PreviewKeyUpEvent);
        Check(!prefs.Overlay.IsVisible && prefs.SettingsPane.IsEnabled && options.Hotkey=="Alt+Space","cancel retains hotkey");
        await Choose("仅从托盘唤起");
        Check(options.Hotkey=="","tray-only selection");
        await Choose("双击 Ctrl");
        Check(options.Hotkey==DoubleCtrl.Gesture,"select double Ctrl");
        await Choose("录制组合键…");
        prefs.CaptureKey(Key.Space,ModifierKeys.Control);
        KeyEvent(Key.Space,Keyboard.PreviewKeyUpEvent);
        Check(prefs.Recording && options.Hotkey==DoubleCtrl.Gesture && Descendants<TextBlock>(prefs.Prompt)
            .Any(t=>t.Text.Contains("占用")),"conflict keeps registration and allows retry");
        Save(prefs,"prefs-conflict");
        prefs.CaptureKey(Key.Space,ModifierKeys.Control|ModifierKeys.Shift);
        Save(prefs,"prefs-hotkey");
        Check(options.Hotkey==DoubleCtrl.Gesture,"does not save until key released");
        KeyEvent(Key.Space,Keyboard.PreviewKeyUpEvent);
        Check(!prefs.Recording && options.Hotkey=="Ctrl+Shift+Space","save recorded combination on release");
        await Choose("Alt + Space");
        Check(options.Hotkey=="Alt+Space","restore default");
        await Choose("双击 Ctrl");
    }
}
