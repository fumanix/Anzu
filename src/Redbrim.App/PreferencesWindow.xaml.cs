using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Redbrim.App;

internal sealed class PreferencesModel
{
    public AppPlugins? Plugins { get; init; }
    public required Options Options { get; init; }
    public required Func<string, string?> SetHotkey { get; init; }
    public required Func<bool, string?> SetStartup { get; init; }
    public Func<bool?> GetStartup { get; init; } = () => false;
    public required Action Changed { get; init; }
    public required Func<bool> ClearHistory { get; init; }
    public required Action TestSearch { get; init; }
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
    private static readonly string[] Titles = ["常规", "搜索与文件", "外观主题", "插件扩展", "Workflows"];

    public PreferencesWindow(PreferencesModel model)
    {
        this.model = model;
        InitializeComponent();
        Deactivated += (_, _) => CancelRecording();
        Closed += (_, _) => diagnosis++;
        AddTab(0, "\uE713", "#A5ACB6", "#636975");
        AddTab(1, "\uE8B7", "#53BAFF", "#1269EB");
        AddTab(2, "\uE790", "#FF937D", "#E3306A");
        AddTab(3, "\uEA86", "#B68AFF", "#7252DE");
        AddTab(4, "\uE8CE", "#48D7AD", "#139772", "v2");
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

    private void AddTab(int index, string code, string start, string end, string version = "")
    {
        var tab = new DockPanel();
        var badge = LabelText(version, 12);
        badge.Opacity = 0.85;
        DockPanel.SetDock(badge, Dock.Right);
        tab.Children.Add(badge);
        tab.Children.Add(Glyph(code, start, end));
        var name = LabelText(Titles[index]);
        name.Margin = new Thickness(10, 0, 0, 0);
        tab.Children.Add(name);
        AutomationProperties.SetName(tab, Titles[index]);
        Navigation.Items.Add(new ListBoxItem { Content=tab });
    }

    private void SelectPage(object sender, SelectionChangedEventArgs e)
    {
        int index = Navigation.SelectedIndex;
        if (index < 0) return;
        CancelRecording();
        diagnosis++;
        PageBody.Children.Clear();
        Scroll.ScrollToTop();
        var title = LabelText(Titles[index], 22);
        title.FontWeight = FontWeights.SemiBold;
        title.Margin = new Thickness(0, 0, 0, 14);
        PageBody.Children.Add(title);
        switch (index)
        {
            case 0: General(); break;
            case 1: Sources(); break;
            case 2: Appearance(); break;
            case 3: PluginPage(); break;
            case 4: Workflows(); break;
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
        record.ToolTip = "点击录制新的组合键";
        AutomationProperties.SetName(record, "录制全局唤起热键");
        record.LostKeyboardFocus += (_, _) => CancelRecording();
        Heading("唤起与启动", true);
        ShowHotkey(false);
        var keys = new StackPanel { Orientation = Orientation.Horizontal };
        keys.Children.Add(record);
        var tray = CommandButton("仅托盘", () => ApplyHotkey(""));
        tray.Margin = new Thickness(6, 0, 0, 0);
        keys.Children.Add(tray);
        var enabled = model.GetStartup();
        var startup = Toggle("开机静默自启", enabled == true, (toggle, value) =>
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
        Group(Row("全局唤起热键", "", keys), Row("开机静默自启", enabled.HasValue
            ? "登录 Windows 后驻留托盘，不弹出搜索框。" : "无法读取启动项或启动项指向其他程序，已保留原值。", startup));
        hint.Margin = new Thickness(2, 7, 2, 0);
        PageBody.Children.Add(hint);
        Heading("与其他工具共存");
        Group(Row("可与 Listary 同时使用", "Anzu 不占用双击 Ctrl，也不接管打开与另存为对话框。"));
        Heading("本地使用记录");
        var status = Note("");
        Group(Row("使用频次与首选", "清理后保留热键、外观和搜索设置。", CommandButton("清理记录…", () =>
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
        hint.Text = error ?? (active ? "按下带 Ctrl、Alt 或 Shift 的组合键，按 Esc 取消。" :
            Settings.Hotkey.Length == 0 ? "已关闭全局热键，可从托盘打开 Anzu。" :
            Settings.Hotkey == "Alt+Space" ? "Alt + Space 会替代 Windows 的窗口菜单快捷键。点击热键可重新录制。" :
            "点击热键重新录制，或选择仅从托盘打开。");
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
        void Refresh() => _ = DiagnoseAsync(status);
        DockPanel Source(string name, string info, bool enabled, Action<bool> apply)
        {
            var toggle = Toggle(name, enabled, (_, value) =>
            {
                apply(value);
                model.Changed();
                Refresh();
            });
            return Row(name, info, toggle);
        }

        var apps = Source("应用程序", "查找开始菜单与已注册的应用。", Settings.Apps, v => Settings.Apps = v);
        var files = Source("Windows Search 系统索引", "在 Windows 已收录的位置查找文件。", Settings.WindowsSearch, v => Settings.WindowsSearch = v);
        var folders = Source("目录浏览", "输入 / 查看磁盘，或输入绝对路径直达目录。", Settings.Directory, v => Settings.Directory = v);
        var math = Source("十进制计算器", "支持四则运算与括号。", Settings.Calculator, v => Settings.Calculator = v);
        Group(apps, files, Source("按需接入 Everything", "可选。开启后优先用本机运行的 Everything；不可用时回退到已启用的系统索引。",
            Settings.Everything, v => Settings.Everything = v));
        var line = new DockPanel { Margin = new Thickness(2, 10, 2, 10) };
        var test = CommandButton("试搜“年报”", model.TestSearch);
        test.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(test, Dock.Right);
        line.Children.Add(test);
        var refresh = CommandButton("刷新", Refresh);
        refresh.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(refresh, Dock.Right);
        line.Children.Add(refresh);
        line.Children.Add(status);
        PageBody.Children.Add(line);
        Group(folders, math);
        Refresh();
    }

    private async Task DiagnoseAsync(TextBlock status)
    {
        int current = ++diagnosis;
        status.Text = "正在检查本机搜索范围…";
        string result;
        try { result = await model.DescribeSources(); }
        catch (Exception) { result = "暂时无法读取搜索范围，请刷新重试。"; }
        if (current == diagnosis) status.Text = result;
    }

    private static Image Hat(int size, int display) => new()
    {
        Source = new BitmapImage(new Uri($"pack://application:,,,/Anzu;component/Brand/redbrim-{size}.png")),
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
        selected.SetResourceReference(ForegroundProperty, "SelectedTextBrush");
        selected.Padding = new Thickness(3);
        selected.SetResourceReference(BackgroundProperty, "AccentBrush");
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
        Choice(themes, "Alfred Dark", Miniature(true), () => Settings.Theme == "Dark", () => Settings.Theme = "Dark");
        Choice(themes, "Alfred Light", Miniature(false), () => Settings.Theme == "Light", () => Settings.Theme = "Light");
        Choice(themes, "跟随系统", system, () => Settings.Theme == "System", () => Settings.Theme = "System");
        PageBody.Children.Add(themes);
        static Border Swatch(byte r, byte g, byte b) => new()
        {
            Width = 15, Height = 15, CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Color.FromRgb(r, g, b))
        };
        Choice(accents, "经典蓝", Swatch(37, 99, 235), () => Settings.Accent == "Blue", () => Settings.Accent = "Blue");
        Choice(accents, "绯红", Swatch(206, 35, 62), () => Settings.Accent == "Crimson", () => Settings.Accent = "Crimson");
        foreach (var update in labels) update();
        Group(Row("选中行强调色", "", accents));
        Heading("01  绯红宽檐");
        var icons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 10, 0, 10) };
        foreach (int size in new[] { 256, 128, 96, 64, 48, 40, 32, 24, 20, 16 })
        {
            var icon = Hat(size, Math.Min(size, size switch { 256 => 80, 128 => 64, 96 => 52, 64 => 44, _ => 36 }));
            icon.Margin = new Thickness(5, 0, 5, 0);
            icon.ToolTip = $"{size} × {size} px";
            icons.Children.Add(icon);
        }
        Group(icons);
        PageBody.Children.Add(Note("256 至 16 px 多帧预览，32 px 及以下使用托盘专稿。"));
    }

    private void Workflows()
    {
        Heading("可视化编排     ·     v2 预留", true);
        PageBody.Children.Add(Note("通过关键词触发工作流，筛选结果后交给指定动作。"));
        var flow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 25, 0, 25) };
        void Step(Border glyph, string title, string sample)
        {
            if (flow.Children.Count > 0) flow.Children.Add(Note("  →  "));
            var step = new StackPanel { Width = 132 };
            glyph.Margin = new Thickness(0, 0, 0, 9);
            step.Children.Add(glyph);
            var name = LabelText(title);
            name.TextAlignment = TextAlignment.Center;
            var description = Note(sample);
            description.TextAlignment = TextAlignment.Center;
            step.Children.Add(name);
            step.Children.Add(description);
            flow.Children.Add(step);
        }
        Step(Glyph("\uE765", "#53BAFF", "#1269EB"), "关键词触发", "doc 项目");
        Step(Glyph("\uE943", "#B68AFF", "#7252DE"), "脚本过滤", "筛选匹配的文档");
        Step(Glyph("\uE8B7", "#48D7AD", "#139772"), "定位文件", "由用户确认目标");
        Heading("流程示例");
        Group(flow);
        Heading("独立编排器");
        Group(Row("按需启动", "计划作为可选插件，在独立的低权限进程中运行。"));
        PageBody.Children.Add(Note("当前版本仅展示示例，不加载编排器，也没有工作流后台进程。"));
    }
}
