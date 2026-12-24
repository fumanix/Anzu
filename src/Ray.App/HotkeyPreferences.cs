using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Ray.App;

internal partial class PreferencesWindow
{
    internal bool Recording { get; private set; }
    private string? pendingGesture;
    private Key pendingKey;
    private WrapPanel caps = null!;
    private TextBlock issue = null!;
    private Border captureFrame = null!;

    private static string HotkeyTitle(string value) => value switch
    {
        "" => "仅从托盘唤起",
        DoubleCtrl.Gesture => "双击 Ctrl",
        _ => value.Replace("+", " + ")
    };

    private void ShowHotkey()
    {
        var title = HotkeyTitle(Settings.Hotkey);
        var keys = new StackPanel { Orientation = Orientation.Horizontal };
        keys.Children.Add(LabelText(title, 14));
        var arrow = Symbol("M6 9l6 6 6-6", 14, "PrefsMutedBrush");
        arrow.Margin = new Thickness(9, 0, 0, 0);
        keys.Children.Add(arrow);
        record.Content = keys;
        AutomationProperties.SetName(record, "唤起快捷键");
        AutomationProperties.SetHelpText(record, title);
        record.ToolTip = Settings.Hotkey switch
        {
            "Alt+Space" => "替代 Windows 窗口菜单快捷键，点击更改",
            DoubleCtrl.Gesture => "快速轻按两次 Ctrl 唤起 Ray",
            _ => "选择唤起方式或录制组合键"
        };
    }

    private void OpenHotkeyMenu()
    {
        var menu = new ContextMenu
        {
            PlacementTarget=record, Placement=PlacementMode.Bottom, VerticalOffset=6,
            Width=232, HorizontalOffset=record.ActualWidth-232, FontSize=14, FontFamily=FontFamily,
            Template=(ControlTemplate)FindResource("HotkeyMenu")
        };
        void Add(string? value)
        {
            bool selected = Settings.Hotkey==value;
            var item = new MenuItem
            {
                Header=value==null ? "录制组合键…" : HotkeyTitle(value),
                IsChecked=selected, InputGestureText=value=="Alt+Space" ? "默认" : "",
                Template=(ControlTemplate)FindResource("HotkeyOption"), Cursor=Cursors.Hand
            };
            if (selected) item.Icon=Symbol("M4 13l5 5L20 6",17,"LinkCaretBrush");
            if (value==null) item.Icon=Symbol("M2 5H22V19H2Z M6 9h.4M10 9h.4M14 9h.4M18 9h.4M6 12h.4M10 12h.4M14 12h.4M18 12h.4M8 15h8",17,"TextBrush");
            if (!selected) item.SetResourceReference(ForegroundProperty,"TextBrush");
            item.Click += (_,_) =>
            {
                menu.IsOpen=false;
                record.Focus();
                if (value==null) BeginRecording();
                else ApplyHotkey(value);
            };
            menu.Items.Add(item);
        }
        Add("Alt+Space");
        Add(DoubleCtrl.Gesture);
        Add("");
        if (Settings.Hotkey is not ("" or "Alt+Space" or DoubleCtrl.Gesture)) Add(Settings.Hotkey);
        menu.Items.Add(new Separator { Margin=new Thickness(8,4,8,4) });
        Add(null);
        // The close animation may finish after a new menu has already opened.
        menu.Closed+=(_,_)=> { if (record.ContextMenu==menu) record.ContextMenu=null; };
        record.ContextMenu=menu;
        menu.IsOpen=true;
    }

    private void BeginRecording()
    {
        Recording=true;
        caps=new WrapPanel { HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center };
        captureFrame=new Border { Padding=new Thickness(6), CornerRadius=new CornerRadius(10), MinHeight=84,
            Margin=new Thickness(0,18,0,0), BorderThickness=new Thickness(1), Child=caps };
        captureFrame.SetResourceReference(BackgroundProperty,"PrefsTintBrush");
        issue=Note("");
        issue.SetResourceReference(ForegroundProperty,"DangerTextBrush");
        AutomationProperties.SetLiveSetting(issue, AutomationLiveSetting.Assertive);
        var body=new StackPanel();
        body.Children.Add(captureFrame);
        body.Children.Add(issue);
        DisplayKeys("");
        ShowPrompt("录制组合键", "按下想用的组合键，松开后自动保存。按 Esc 取消。",
            Note("当前使用　"+HotkeyTitle(Settings.Hotkey)), body);
    }

    private void DisplayKeys(string gesture)
    {
        caps.Children.Clear();
        issue.Visibility=Visibility.Collapsed;
        captureFrame.ClearValue(BorderBrushProperty);
        if (gesture.Length==0) { caps.Children.Add(Note("等待按键…")); return; }
        foreach (var key in gesture.Split('+'))
        {
            if (caps.Children.Count!=0) caps.Children.Add(LabelText("+"));
            var text=LabelText(key);
            text.FontWeight=FontWeights.SemiBold;
            var cap=new Border { Padding=new Thickness(10,6,10,6), CornerRadius=new CornerRadius(7),
                Margin=new Thickness(6,2,6,2), BorderThickness=new Thickness(1), Child=text };
            cap.SetResourceReference(BackgroundProperty,"PrefsControlBrush");
            cap.SetResourceReference(BorderBrushProperty,"PrefsBorderBrush");
            caps.Children.Add(cap);
        }
    }

    private void HotkeyError(string error)
    {
        issue.Text=error;
        issue.Visibility=Visibility.Visible;
        captureFrame.SetResourceReference(BorderBrushProperty,"DangerTextBrush");
    }

    private void ApplyHotkey(string value)
    {
        if (model.SetHotkey(value) is string error)
        {
            if (!Recording) { BeginRecording(); DisplayKeys(HotkeyTitle(value)); }
            HotkeyError(error);
            return;
        }
        Settings.Hotkey=value;
        model.Changed();
        ShowHotkey();
        Dismiss();
    }

    private void OnPreviewKey(object sender, KeyEventArgs e)
    {
        var key=e.Key==Key.System ? e.SystemKey : e.Key;
        if (key==Key.Escape)
        {
            e.Handled=true;
            if (e.IsRepeat) return;
            if (Overlay.IsVisible) Dismiss();
            else if (backAction!=null) backAction();
            else Close();
            return;
        }
        if (!Recording || (key is Key.Tab or Key.Enter && Keyboard.Modifiers==ModifierKeys.None)) return;
        e.Handled=true;
        if (!e.IsRepeat) CaptureKey(key,Keyboard.Modifiers);
    }

    internal void CaptureKey(Key key, ModifierKeys modifiers)
    {
        if (!Recording || pendingGesture!=null) return;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
            or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
        {
            DisplayKeys(new ModifierKeysConverter().ConvertToInvariantString(modifiers) ?? "");
            return;
        }
        if (modifiers==ModifierKeys.None || key is Key.None or Key.ImeProcessed or Key.DeadCharProcessed)
        {
            DisplayKeys("");
            HotkeyError("请按住 Ctrl、Alt 或 Shift，再按其他键。");
            return;
        }
        try
        {
            pendingGesture=new KeyGestureConverter().ConvertToInvariantString(new KeyGesture(key,modifiers))!;
            pendingKey=key;
            DisplayKeys(pendingGesture);
        }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException or FormatException)
        {
            HotkeyError("不支持这个组合键，请换一组。");
        }
    }

    private void OnPreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (!Recording) return;
        var key=e.Key==Key.System ? e.SystemKey : e.Key;
        if (pendingGesture!=null && key==pendingKey)
        {
            e.Handled=true;
            var value=pendingGesture;
            pendingGesture=null;
            ApplyHotkey(value);
        }
        else if (pendingGesture==null && issue.Visibility!=Visibility.Visible && Keyboard.Modifiers==ModifierKeys.None)
            DisplayKeys("");
    }
}
