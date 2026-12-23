using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Anzu.App;

internal sealed class PreferencesModel
{
    public AppPlugins? Plugins { get; init; }
    public required Options Options { get; init; }
    public required Func<string, string?> SetHotkey { get; init; }
    public required Func<bool, string?> SetStartup { get; init; }
    public Func<bool?> GetStartup { get; init; } = () => false;
    public required Action Changed { get; init; }
    public required Func<bool> ClearHistory { get; init; }
    public Version? AvailableUpdate { get; init; }
    public Func<Version,IProgress<int>,CancellationToken,Task> InstallUpdate { get; init; } = AppUpdates.InstallAsync;
    public Action UpdateReady { get; init; } = () => {};
    public Func<CancellationToken,Task<Version>> CheckLatest { get; init; } = AppUpdates.LatestAsync;
    public required Func<Task<string>> DescribeSources { get; init; }
}

internal partial class PreferencesWindow : Window
{
    private readonly PreferencesModel model;
    private Options Settings => model.Options;
    private Button record = null!;
    private readonly TextBlock hint = Note("");
    private bool recording;
    private int diagnosis;
    private static readonly string[] Titles = ["常规", "搜索", "命令", "插件", "关于"];

    public PreferencesWindow(PreferencesModel model)
    {
        this.model = model;
        InitializeComponent();
        if (model.AvailableUpdate is { } latest) OfferUpdate(latest);
        Closing += (_, e) => { if (InstallingUpdate) e.Cancel = true; };
        Deactivated += (_, _) => CancelRecording();
        Closed += (_, _) => { diagnosis++; CancelUpdateCheck(); };
        AddTab(0, "\uE713", "#A5ACB6", "#636975");
        AddTab(1, "\uE8B7", "#53BAFF", "#1269EB");
        AddTab(2, "\uE756", "#60708F", "#363D52");
        AddTab(3, "\uEA86", "#B68AFF", "#7252DE");
        AddTab(4, "\uE946", "#64C2FF", "#3468EE");
        Navigation.SelectedIndex = 0;
    }

    private void ClosePreferences(object sender, RoutedEventArgs e) => Close();

    private static TextBlock LabelText(string text, double size = 14) =>
        new() { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

    private static TextBlock Note(string text)
    {
        var note = LabelText(text, 13);
        note.SetResourceReference(ForegroundProperty, "MutedBrush");
        note.LineHeight = 19;
        note.Margin = new Thickness(0, 3, 0, 0);
        return note;
    }

    private static Button CommandButton(string title, Action action)
    {
        var button = new Button { Content = title, VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };
        button.Click += (_, _) => action();
        return button;
    }

    private static Border Glyph(string code, string start, string end)
    {
        var icon = LabelText(code, 16);
        icon.FontFamily = new FontFamily("Segoe MDL2 Assets");
        icon.Foreground = Brushes.White;
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        return new Border
        {
            Child = icon, Width = 25, Height = 25, CornerRadius = new CornerRadius(6),
            Background = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(start),
                (Color)ColorConverter.ConvertFromString(end), 80)
        };
    }

    private void AddTab(int index, string code, string start, string end)
    {
        var tab = new DockPanel();
        tab.Children.Add(Glyph(code, start, end));
        var name = LabelText(Titles[index]);
        name.Margin = new Thickness(10, 0, 0, 0);
        tab.Children.Add(name);
        AutomationProperties.SetName(tab, Titles[index]);
        Navigation.Items.Add(new ListBoxItem { Content=tab });
    }

    private void SelectPage(object sender, SelectionChangedEventArgs e)
    {
        if (InstallingUpdate)
        {
            Navigation.SelectedIndex = 4;
            return;
        }
        RenderPage();
    }

    private void RenderPage()
    {
        int index = Navigation.SelectedIndex;
        if (index < 0) return;
        CancelRecording();
        diagnosis++;
        CancelUpdateCheck();
        PageBody.Children.Clear();
        Scroll.ScrollToTop();
        var title = LabelText(Titles[index], 22);
        title.FontWeight = FontWeights.SemiBold;
        title.Margin = new Thickness(0, 0, 0, 14);
        if (index!=3) PageBody.Children.Add(title);
        switch (index)
        {
            case 0: General(); break;
            case 1: Sources(); break;
            case 2: CommandPage(); break;
            case 4: VersionPanel(); break;
            case 3: PluginPage(); break;
        }
    }

    private void Heading(string text, bool first = false)
    {
        var label = LabelText(text);
        label.FontWeight = FontWeights.SemiBold;
        label.Margin = new Thickness(1, first ? 0 : 16, 0, 8);
        PageBody.Children.Add(label);
    }

    private static DockPanel Row(string title, string detail, FrameworkElement? control = null)
    {
        var row = new DockPanel { Margin = new Thickness(15, 8, 15, 8), MinHeight = 32 };
        if (control != null)
        {
            control.Margin = new Thickness(12, 0, 0, 0);
            DockPanel.SetDock(control, Dock.Right);
            row.Children.Add(control);
        }
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(LabelText(title));
        if (detail.Length > 0) words.Children.Add(Note(detail));
        row.Children.Add(words);
        return row;
    }

    private void Group(params UIElement[] rows)
    {
        var stack = new StackPanel();
        foreach (var row in rows)
        {
            if (stack.Children.Count > 0)
            {
                var rule = new Border { Height = 1, Margin = new Thickness(15, 0, 15, 0) };
                rule.SetResourceReference(BackgroundProperty, "SeparatorBrush");
                stack.Children.Add(rule);
            }
            stack.Children.Add(row);
        }
        var group = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Child = stack };
        group.SetResourceReference(BackgroundProperty, "PrefsBoxBrush");
        group.SetResourceReference(BorderBrushProperty, "SeparatorBrush");
        PageBody.Children.Add(group);
    }

    private static CheckBox Toggle(string title, bool initial, Action<CheckBox, bool> changed)
    {
        var toggle = new CheckBox { IsChecked = initial, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(toggle, title);
        toggle.Click += (_, _) => changed(toggle, toggle.IsChecked == true);
        return toggle;
    }

    private void General()
    {
        record = CommandButton("", () => ShowHotkey(!recording));
        record.MinWidth = 145;
        AutomationProperties.SetName(record, "录制全局唤起热键");
        record.LostKeyboardFocus += (_, _) => CancelRecording();
        ShowHotkey(false);
        var keys = new StackPanel { Orientation = Orientation.Horizontal };
        keys.Children.Add(record);
        var tray = CommandButton("仅托盘", () => ApplyHotkey(""));
        tray.Margin = new Thickness(6, 0, 0, 0);
        keys.Children.Add(tray);
        var enabled = model.GetStartup();
        var startup = Toggle("登录时启动", enabled == true, (toggle, value) =>
        {
            if (model.SetStartup(value) is string error)
            {
                toggle.IsChecked = model.GetStartup();
                toggle.IsEnabled = toggle.IsChecked.HasValue;
                MessageBox.Show(this, error, "无法更改开机自启", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        });
        startup.IsChecked = enabled;
        startup.IsEnabled = enabled.HasValue;
        Group(Row("唤起快捷键", "", keys), Row("登录时启动", enabled.HasValue
            ? "" : "无法读取启动项或启动项指向其他程序，已保留原值。", startup),
            Row("外观","",CommandButton("主题和强调色",()=>
            {
                CancelRecording();
                PageBody.Children.Clear();
                var back=CommandButton("‹  常规",RenderPage);
                back.Margin=new Thickness(0,0,0,16);
                back.HorizontalAlignment=HorizontalAlignment.Left;
                PageBody.Children.Add(back);
                Appearance();
            })));
        hint.Margin = new Thickness(2, 7, 2, 0);
        PageBody.Children.Add(hint);
        Heading("使用记录");
        var status = Note("");
        Group(Row("使用频次与首选项", "", CommandButton("清理记录…", () =>
        {
            if (MessageBox.Show(this, "清除全部使用频次和首选记录？此操作无法撤销。", "清理本地记录",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            status.Text = model.ClearHistory() ? "已清理本地使用频次与首选记录。" : "清理失败，请检查本地目录权限后重试。";
        })));
        PageBody.Children.Add(status);
    }

    private void CancelRecording()
    {
        if (recording) ShowHotkey(false);
    }

    private void ShowHotkey(bool active, string? error = null)
    {
        recording = active;
        record.Content = active ? "请按组合键…" : Settings.Hotkey.Length == 0 ? "录制热键…" : Settings.Hotkey.Replace("+", " + ");
        hint.Text = error ?? (active ? "按下新组合键，按 Esc 取消。" : "");
        hint.Visibility = hint.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        record.ToolTip = Settings.Hotkey == "Alt+Space" ? "替代 Windows 窗口菜单快捷键，点击更改" : "点击录制新的组合键";
        hint.SetResourceReference(ForegroundProperty, error != null || active ? "LinkCaretBrush" : "MutedBrush");
    }

    private void ApplyHotkey(string value)
    {
        if (model.SetHotkey(value) is string error)
        {
            ShowHotkey(false, error);
            return;
        }
        Settings.Hotkey = value;
        model.Changed();
        ShowHotkey(false);
    }

    private void OnPreviewKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape)
        {
            e.Handled = true;
            if (recording) CancelRecording();
            else if (!e.IsRepeat) Close();
            return;
        }
        if (!recording) return;
        e.Handled = true;
        if (e.IsRepeat || key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
            or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return;
        string value;
        try
        {
            var modifiers = Keyboard.Modifiers;
            if (modifiers == ModifierKeys.None || key is Key.None or Key.ImeProcessed or Key.DeadCharProcessed)
            {
                ShowHotkey(true, "请同时按住 Ctrl、Alt 或 Shift 再按其他键，按 Esc 取消。");
                return;
            }
            var gesture = new KeyGesture(key, modifiers);
            value = new KeyGestureConverter().ConvertToInvariantString(gesture)!;
        }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException or FormatException)
        {
            ShowHotkey(true, "不支持这个组合键，请重试或按 Esc 取消。");
            return;
        }
        ApplyHotkey(value);
    }

    private void Sources()
    {
        var status = Note("");
        status.Visibility = Visibility.Collapsed;
        DockPanel Source(string name, bool enabled, Action<bool> apply, string? tip = null)
        {
            var toggle = Toggle(name, enabled, (_, value) =>
            {
                apply(value);
                model.Changed();
                diagnosis++;
                status.Visibility = Visibility.Collapsed;
            });
            toggle.ToolTip = tip;
            return Row(name, "", toggle);
        }
        Group(Source("应用程序", Settings.Apps, v => Settings.Apps = v),
              Source("目录浏览", Settings.Directory, v => Settings.Directory = v, "输入 / 或本机目录路径"),
              Source("计算器", Settings.Calculator, v => Settings.Calculator = v));
        var header = new DockPanel { Margin = new Thickness(1, 12, 1, 8) };
        var diagnose = CommandButton("检查索引范围", () => _ = DiagnoseAsync(status));
        DockPanel.SetDock(diagnose, Dock.Right);
        header.Children.Add(diagnose);
        var caption = LabelText("文件搜索");
        caption.FontWeight = FontWeights.SemiBold;
        header.Children.Add(caption);
        PageBody.Children.Add(header);
        Group(Source("Windows Search", Settings.WindowsSearch, v => Settings.WindowsSearch = v, "仅搜索系统索引覆盖的位置"),
              Source("优先使用 Everything", Settings.Everything, v => Settings.Everything = v, "需在本机运行 Everything，未运行时回退到已启用的系统索引"));
        PageBody.Children.Add(status);
    }

    private async Task DiagnoseAsync(TextBlock status)
    {
        int current = ++diagnosis;
        status.Visibility = Visibility.Visible;
        status.Text = "正在检查本机搜索范围…";
        string result;
        try { result = await model.DescribeSources(); }
        catch (Exception) { result = "暂时无法读取搜索范围，请重试。"; }
        if (current == diagnosis) status.Text = result;
    }

    private static Image Hat(int size, int display) => new()
    {
        Source = new BitmapImage(new Uri($"pack://application:,,,/Anzu;component/Brand/anzu-{size}.png")),
        Width = display, Height = display
    };

    private static Border Miniature(bool dark)
    {
        var panel = new StackPanel();
        var query = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 4, 0, 4) };
        query.Children.Add(Hat(20, 18));
        var text = LabelText("  co", 13);
        text.Foreground = dark ? Brushes.White : Brushes.Black;
        query.Children.Add(text);
        panel.Children.Add(query);
        var selected = LabelText("  Visual Studio Code", 11);
        selected.SetResourceReference(TextBlock.ForegroundProperty, "SelectedTextBrush");
        selected.Padding = new Thickness(3);
        selected.SetResourceReference(TextBlock.BackgroundProperty, "AccentBrush");
        panel.Children.Add(selected);
        return new Border
        {
            Background = dark ? new SolidColorBrush(Color.FromRgb(36, 37, 42)) : Brushes.White,
            CornerRadius = new CornerRadius(7), Child = panel, Width = 128, Padding = new Thickness(4),
            BorderBrush = new SolidColorBrush(Color.FromArgb(55, 100, 100, 100)), BorderThickness = new Thickness(1)
        };
    }

    private void Appearance()
    {
        var themes = new UniformGrid { Rows = 1, Margin = new Thickness(-4, 0, -4, 12) };
        var accents = new StackPanel { Orientation = Orientation.Horizontal };
        var labels = new List<Action>();
        void Choice(Panel container, string title, FrameworkElement preview, Func<bool> selected, Action apply)
        {
            var button = CommandButton(title, () =>
            {
                apply();
                model.Changed();
                foreach (var update in labels) update();
            });
            var stack = new StackPanel { Orientation = container == themes ? Orientation.Vertical : Orientation.Horizontal };
            stack.Children.Add(preview);
            var label = LabelText(title, 13);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.Margin = container == themes ? new Thickness(0, 6, 0, 0) : new Thickness(6, 0, 0, 0);
            stack.Children.Add(label);
            button.Content = stack;
            button.Margin = new Thickness(4, 0, 4, 0);
            button.Padding = new Thickness(8, 8, 8, 8);
            labels.Add(() =>
            {
                bool active = selected();
                label.Text = active ? "✓ " + title : title;
                button.SetResourceReference(BorderBrushProperty, active ? "LinkCaretBrush" : "SeparatorBrush");
                AutomationProperties.SetName(button, label.Text);
            });
            container.Children.Add(button);
        }
        var system = new Grid { Height = 57, Width = 128 };
        var left = Miniature(true);
        left.Clip = new RectangleGeometry(new Rect(0, 0, 64, 57));
        var right = Miniature(false);
        right.Clip = new RectangleGeometry(new Rect(64, 0, 64, 57));
        system.Children.Add(left);
        system.Children.Add(right);
        Choice(themes, "深色", Miniature(true), () => Settings.Theme == "Dark", () => Settings.Theme = "Dark");
        Choice(themes, "浅色", Miniature(false), () => Settings.Theme == "Light", () => Settings.Theme = "Light");
        Choice(themes, "跟随系统", system, () => Settings.Theme == "System", () => Settings.Theme = "System");
        PageBody.Children.Add(themes);
        static Border Swatch(byte r, byte g, byte b) => new()
        {
            Width = 15, Height = 15, CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Color.FromRgb(r, g, b))
        };
        Choice(accents, "经典蓝", Swatch(37, 99, 235), () => Settings.Accent == "Blue", () => Settings.Accent = "Blue");
        Choice(accents, "绯红", Swatch(206, 35, 62), () => Settings.Accent == "Crimson", () => Settings.Accent = "Crimson");
        foreach (var update in labels) update();
        Group(Row("强调色", "", accents));
    }

}
