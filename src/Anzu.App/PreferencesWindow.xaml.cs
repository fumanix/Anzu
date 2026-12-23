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
        MaxWidth = Math.Max(640, SystemParameters.WorkArea.Width);
        MaxHeight = Math.Max(340, SystemParameters.WorkArea.Height);
        for (int i=0; i<Titles.Length; i++) AddTab(i);
        Navigation.SelectedIndex = 0;
    }

    private void ClosePreferences(object sender, RoutedEventArgs e) => Close();

    private static TextBlock LabelText(string text, double size = 15) =>
        new() { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

    private static TextBlock Note(string text)
    {
        var note = LabelText(text, 13);
        note.SetResourceReference(ForegroundProperty, "PrefsMutedBrush");
        note.LineHeight = 19;
        note.Margin = new Thickness(0, 3, 0, 0);
        return note;
    }

    private static Button CommandButton(string title, Action action)
    {
        var button = new Button { Content = title, VerticalAlignment = VerticalAlignment.Center, FontSize = 14 };
        button.Click += (_, _) => action();
        return button;
    }

    private static Button LinkButton(string title, Action action)
    {
        var link = CommandButton(title, action);
        link.Background = Brushes.Transparent;
        link.BorderBrush = Brushes.Transparent;
        link.SetResourceReference(ForegroundProperty, "LinkCaretBrush");
        link.Padding = new Thickness(4, 1, 4, 1);
        link.MinHeight = 25;
        return link;
    }

    private static Button PrimaryButton(string title, Action action)
    {
        var button = CommandButton(title, action);
        Promote(button);
        return button;
    }

    private static void Promote(Button button)
    {
        button.SetResourceReference(BackgroundProperty, "AccentBrush");
        button.SetResourceReference(ForegroundProperty, "SelectedTextBrush");
        button.BorderBrush = Brushes.Transparent;
    }

    // All navigation drawings use the 24-unit view box from the approved layout.
    private static readonly string[] TabIcons =
    [
        "M4 7h3m5 0h8M4 17h9m5 0h2 M12 7a2.5 2.5 0 1 1 -5 0 2.5 2.5 0 1 1 5 0 M18 17a2.5 2.5 0 1 1 -5 0 2.5 2.5 0 1 1 5 0",
        "M18.5 10.7a7.7 7.7 0 1 1 -15.4 0 7.7 7.7 0 1 1 15.4 0M16.5 16.5l5 5",
        "M5 4h14q2 0 2 2v12q0 2-2 2H5q-2 0-2-2V6q0-2 2-2z M7 9l3.5 3L7 15m6 0h4",
        "M9 5H5q-1 0-1 1v4a2.6 2.6 0 1 1 0 5v4q0 1 1 1h4a2.6 2.6 0 1 1 5 0h4q1 0 1-1v-4a2.6 2.6 0 1 0 0-5V6q0-1-1-1h-4a2.6 2.6 0 1 0 -5 0Z",
        "M21.5 12a9.5 9.5 0 1 1 -19 0 9.5 9.5 0 1 1 19 0 M11 11.5h1v5h1M12 7.7v.3"
    ];

    private static Viewbox Symbol(string data, double size, string? brush = null)
    {
        var path = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(data), StrokeThickness = 1.8, StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Width = 24, Height = 24
        };
        if (brush == null)
            path.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground")
            { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(ListBoxItem), 1) });
        else path.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, brush);
        return new Viewbox { Child = path, Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
    }

    private void AddTab(int index)
    {
        var tab = new DockPanel();
        tab.Children.Add(Symbol(TabIcons[index], 20));
        var name = LabelText(Titles[index]);
        name.Margin = new Thickness(14, 0, 0, 0);
        tab.Children.Add(name);
        var entry = new ListBoxItem { Content = tab };
        AutomationProperties.SetName(entry, Titles[index]);
        Navigation.Items.Add(entry);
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
        Dismiss();
        diagnosis++;
        CancelUpdateCheck();
        PageBody.Children.Clear();
        Scroll.ScrollToTop();
        if (index != 3) Heading(Titles[index]);
        switch (index)
        {
            case 0: General(); break;
            case 1: Sources(); break;
            case 2: CommandPage(); break;
            case 4: VersionPanel(); break;
            case 3: PluginPage(); break;
        }
    }

    private Action? backAction;
    private void Heading(string text, Action? back = null)
    {
        backAction = back;
        var header = new DockPanel { Height = 81 };
        if (back != null)
        {
            var button = LinkButton("", back);
            button.Content = Symbol("M15 5l-7 7 7 7", 20, "TextBrush");
            button.Margin = new Thickness(-6, 0, 12, 0);
            AutomationProperties.SetName(button, "返回" + Titles[Navigation.SelectedIndex]);
            header.Children.Add(button);
        }
        var title = LabelText(text, 25);
        title.FontWeight = FontWeights.SemiBold;
        header.Children.Add(title);
        PageBody.Children.Add(header);
    }

    private void Section(string title, FrameworkElement? action = null, bool first = false)
    {
        var line = new DockPanel { MinHeight = 25, Margin = new Thickness(0, first ? 0 : 24, 0, 8) };
        if (action != null)
        {
            DockPanel.SetDock(action, Dock.Right);
            line.Children.Add(action);
        }
        var caption = LabelText(title, 14);
        caption.SetResourceReference(ForegroundProperty, "PrefsMutedBrush");
        caption.FontWeight = FontWeights.SemiBold;
        line.Children.Add(caption);
        PageBody.Children.Add(line);
    }

    private static DockPanel Row(string title, string detail, FrameworkElement? control = null, TextBlock? status = null)
    {
        var row = new DockPanel { MinHeight = 60 };
        if (control != null)
        {
            control.Margin = new Thickness(12, 0, 0, 0);
            DockPanel.SetDock(control, Dock.Right);
            row.Children.Add(control);
        }
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(LabelText(title));
        if (detail.Length > 0) words.Children.Add(Note(detail));
        if (status != null) words.Children.Add(status);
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
                var rule = new Border { Height = 1 };
                rule.SetResourceReference(BackgroundProperty, "PrefsLineBrush");
                stack.Children.Add(rule);
            }
            stack.Children.Add(row);
        }
        var group = new Border { CornerRadius = new CornerRadius(13), Padding = new Thickness(18, 0, 18, 0), BorderThickness = new Thickness(1), Child = stack };
        group.SetResourceReference(BackgroundProperty, "PrefsBoxBrush");
        group.SetResourceReference(BorderBrushProperty, "PrefsLineBrush");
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
        record = CommandButton("", BeginRecording);
        AutomationProperties.SetName(record, "录制全局唤起热键");
        ShowHotkey(false);
        var enabled = model.GetStartup();
        var startup = Toggle("登录时启动", enabled == true, (toggle, value) =>
        {
            if (model.SetStartup(value) is not string error) return;
            toggle.IsChecked = model.GetStartup();
            toggle.IsEnabled = toggle.IsChecked.HasValue;
            MessageBox.Show(this, error, "无法更改开机自启", MessageBoxButton.OK, MessageBoxImage.Warning);
        });
        startup.IsChecked = enabled;
        startup.IsEnabled = enabled.HasValue;
        Section("启动与唤起", first: true);
        Group(Row("唤起快捷键", "", record), Row("登录 Windows 时启动", enabled.HasValue
            ? "" : "无法读取启动项或启动项指向其他程序，已保留原值。", startup));
        Section("外观");
        Appearance();
        Section("使用记录", first: true);
        var status = Note("");
        status.Visibility = Visibility.Collapsed;
        var clear = CommandButton("清理记录…", () =>
        {
            var confirm = CommandButton("清理记录", () =>
            {
                Dismiss();
                status.Text = model.ClearHistory() ? "已清理本地使用频次与首选记录。" : "清理失败，请检查目录权限后重试。";
                status.Visibility = Visibility.Visible;
                status.BringIntoView();
            });
            confirm.SetResourceReference(ForegroundProperty, "DangerTextBrush");
            confirm.SetResourceReference(BackgroundProperty, "DangerSurfaceBrush");
            ShowPrompt("清理使用记录？", "清除使用频次和首选记录，搜索结果将恢复默认排序。此操作无法撤销。", confirm);
        });
        Group(Row("搜索排序", "根据使用频次和以往选择调整结果顺序。", clear));
        PageBody.Children.Add(status);
    }

    private IInputElement? previousFocus;

    private void ShowPrompt(string title, string description, Button action, bool hotkey = false)
    {
        previousFocus = Keyboard.FocusedElement;
        var heading = LabelText(title, 19);
        heading.FontWeight = FontWeights.SemiBold;
        Prompt.Children.Add(heading);
        var detail = Note(description);
        detail.Margin = new Thickness(0, 10, 0, 0);
        Prompt.Children.Add(detail);
        if (hotkey)
        {
            hint.HorizontalAlignment = HorizontalAlignment.Center;
            var frame = new Border { Padding = new Thickness(12), CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 14, 0, 0), Child = hint };
            frame.SetResourceReference(BackgroundProperty, "PrefsTileBrush");
            Prompt.Children.Add(frame);
        }
        var footer = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 22, 0, 0) };
        var cancel = CommandButton("取消", Dismiss);
        DockPanel.SetDock(cancel, Dock.Right);
        DockPanel.SetDock(action, hotkey ? Dock.Left : Dock.Right);
        action.Margin = new Thickness(hotkey ? 0 : 12, 0, 0, 0);
        footer.Children.Add(action);
        footer.Children.Add(cancel);
        Prompt.Children.Add(footer);
        SettingsPane.IsEnabled = false;
        Overlay.Visibility = Visibility.Visible;
        cancel.Focus();
    }

    private void Dismiss()
    {
        if (Overlay.Visibility != Visibility.Visible) return;
        recording = false;
        if (hint.Parent is Border frame) frame.Child = null;
        Prompt.Children.Clear();
        Overlay.Visibility = Visibility.Collapsed;
        SettingsPane.IsEnabled = true;
        previousFocus?.Focus();
        previousFocus = null;
    }

    private void BeginRecording()
    {
        ShowHotkey(true);
        ShowPrompt("唤起快捷键", "按下新的组合键，按 Esc 保留原设置。",
            LinkButton("仅从托盘唤起", () => ApplyHotkey("")), hotkey: true);
    }

    private void CancelRecording()
    {
        if (recording) Dismiss();
    }

    private void ShowHotkey(bool active, string? error = null)
    {
        recording = active;
        var value = Settings.Hotkey.Length == 0 ? "仅托盘" : Settings.Hotkey.Replace("+", "  +  ");
        var keys = new StackPanel { Orientation = Orientation.Horizontal };
        keys.Children.Add(LabelText(value, 14));
        var arrow = Symbol("M6 9l6 6 6-6", 14, "PrefsMutedBrush");
        arrow.Margin = new Thickness(9, 0, 0, 0);
        keys.Children.Add(arrow);
        record.Content = keys;
        record.ToolTip = Settings.Hotkey == "Alt+Space" ? "替代 Windows 窗口菜单快捷键，点击更改" : "点击录制新的组合键";
        hint.Text = error ?? value;
        hint.SetResourceReference(ForegroundProperty, "LinkCaretBrush");
    }

    private void ApplyHotkey(string value)
    {
        if (model.SetHotkey(value) is string error)
        {
            ShowHotkey(true, error);
            return;
        }
        Settings.Hotkey = value;
        model.Changed();
        ShowHotkey(false);
        Dismiss();
    }

    private void OnPreviewKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape)
        {
            e.Handled = true;
            if (e.IsRepeat) return;
            if (Overlay.IsVisible) Dismiss();
            else if (backAction != null) backAction();
            else Close();
            return;
        }
        if (!recording || key is Key.Tab or Key.Enter) return;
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
        var everything = Note("");
        void DescribeFallback() => everything.Text = Settings.WindowsSearch
            ? "Everything 未运行时使用 Windows Search。"
            : "需要先启动 Everything 才能查找文件。";
        DescribeFallback();

        DockPanel Source(string name, bool enabled, Action<bool> apply, string detail, string? symbol = null, TextBlock? liveDetail = null)
        {
            var toggle = Toggle(name, enabled, (_, value) =>
            {
                apply(value);
                model.Changed();
                diagnosis++;
                DescribeFallback();
                status.Visibility = !Settings.WindowsSearch && !Settings.Everything ? Visibility.Visible : Visibility.Collapsed;
                status.Text = "已关闭文件搜索。";
            });
            var row = Row(name, detail, toggle, liveDetail);
            row.MinHeight = 66;
            if (symbol != null)
            {
                var icon = new Border
                {
                    Child = Symbol(symbol, 21, "LinkCaretBrush"), Width = 35, Height = 35,
                    CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 15, 0)
                };
                icon.SetResourceReference(BackgroundProperty, "PrefsTileBrush");
                row.Children.Insert(0, icon);
            }
            return row;
        }
        Section("搜索内容", first: true);
        Group(Source("应用程序", Settings.Apps, v => Settings.Apps = v, "按名称或拼音首字母查找应用。",
                    "M3 3h7v7H3zM14 3h7v7h-7zM3 14h7v7H3zM14 14h7v7h-7z"),
              Source("目录浏览", Settings.Directory, v => Settings.Directory = v, "输入路径即可浏览文件夹。",
                    "M2 8V5Q2 4 4 4H9L12 7H20Q22 7 22 9V18Q22 20 20 20H4Q2 20 2 18Z M2 10h20"),
              Source("计算器", Settings.Calculator, v => Settings.Calculator = v, "在搜索框中输入算式，按 Enter 复制结果。",
                    "M6 2h12q2 0 2 2v16q0 2-2 2H6q-2 0-2-2V4q0-2 2-2zM8 6h8M8 11h.1m4 0h.1m4 0h.1M8 15h.1m4 0h.1m4 0v3M8 18h.1m4 0h.1"));
        var diagnose = LinkButton("检查索引范围  ›", () => _ = DiagnoseAsync(status));
        Section("文件搜索", diagnose);
        var priority = Source("优先使用 Everything", Settings.Everything, v => Settings.Everything = v, "", liveDetail: everything);
        Group(Source("Windows Search", Settings.WindowsSearch, v => Settings.WindowsSearch = v,
                    "搜索 Windows 已索引的文件和文件夹。"), priority);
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

    private static Viewbox Miniature(string theme)
    {
        var picture = new Grid { Width = 184, Height = 81 };
        static Brush Paint(string color) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        void Half(bool dark, Rect clip)
        {
            var scene = new Grid { Clip = new RectangleGeometry(clip) };
            var wallpaper = new Border
            {
                CornerRadius = new CornerRadius(9),
                Background = new LinearGradientBrush(
                    (Color)ColorConverter.ConvertFromString(dark ? "#204785" : "#D0EAFF"),
                    (Color)ColorConverter.ConvertFromString(dark ? "#133B99" : "#86BFFF"), 55)
            };
            scene.Children.Add(wallpaper);
            scene.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M0 44Q70 45 94 0H175Q184 0 184 9V72Q184 81 175 81H9Q0 81 0 72Z"),
                Fill = new LinearGradientBrush(
                    (Color)ColorConverter.ConvertFromString(dark ? "#527CFF" : "#568FDF"),
                    (Color)ColorConverter.ConvertFromString(dark ? "#1F3EAA" : "#C5E3FF"), 72)
            });
            scene.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M92 81Q117 45 184 41V72Q184 81 175 81Z"),
                Fill = Paint(dark ? "#1C3583" : "#69A7F4")
            });
            var stack = new StackPanel();
            for (var i=0; i<3; i++)
            {
                var strip = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(5, 0, 0, 0) };
                if (i == 0) strip.Children.Add(Hat(32, 13));
                else strip.Children.Add(new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(2),
                    Background = i == 1 ? Brushes.White : Paint("#FFBC48"), Margin = new Thickness(1, 0, 3, 0) });
                strip.Children.Add(new Border { Width = i == 1 ? 53 : 35, Height = 3,
                    Background = Paint(i == 1 ? "#EBF3FF" : dark ? "#BCCBE4" : "#8798B5"),
                    CornerRadius = new CornerRadius(2), Margin = new Thickness(4, 0, 0, 0) });
                var band = new Border { Height = 14, Child = strip, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 1, 0, 0) };
                if (i == 1) band.SetResourceReference(BackgroundProperty, "AccentBrush");
                stack.Children.Add(band);
            }
            scene.Children.Add(new Border { Width = 132, Height = 55, Background = Paint(dark ? "#222633" : "#FCFDFF"),
                CornerRadius = new CornerRadius(7), Child = stack, Padding = new Thickness(5, 4, 5, 4) });
            picture.Children.Add(scene);
        }
        if (theme == "System")
        {
            Half(false, new Rect(0, 0, 92, 81));
            Half(true, new Rect(92, 0, 92, 81));
        }
        else Half(theme == "Dark", new Rect(0, 0, 184, 81));
        return new Viewbox { Child = picture, Stretch = Stretch.Fill };
    }

    private void Appearance()
    {
        var themes = new UniformGrid { Rows = 1, Margin = new Thickness(-5, 0, -5, 0) };
        var accents = new StackPanel { Orientation = Orientation.Horizontal };
        var refresh = new List<Action>();
        void AddChoice(Panel panel, string title, FrameworkElement content, Action apply)
        {
            var button = LinkButton(title, () =>
            {
                apply();
                model.Changed();
                foreach (var update in refresh) update();
            });
            button.Content = content;
            button.ToolTip = title;
            button.Padding = new Thickness(0);
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Margin = panel == themes ? new Thickness(4,0,4,0) : new Thickness(10,0,0,0);
            AutomationProperties.SetName(button, title);
            panel.Children.Add(button);
        }
        foreach (var (theme, title) in new[] { ("System","跟随系统"), ("Light","浅色"), ("Dark","深色") })
        {
            var label = LabelText(title, 13);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.Margin = new Thickness(0, 6, 0, 0);
            var outline = new Border { Child = Miniature(theme), Height = 89, BorderThickness = new Thickness(2),
                Padding = new Thickness(2), CornerRadius = new CornerRadius(12) };
            var stack = new StackPanel();
            stack.Children.Add(outline);
            stack.Children.Add(label);
            AddChoice(themes, title, stack, () => Settings.Theme = theme);
            refresh.Add(() =>
            {
                bool chosen = Settings.Theme == theme;
                if (chosen) outline.SetResourceReference(BorderBrushProperty, "AccentBrush");
                else outline.BorderBrush = Brushes.Transparent;
                label.SetResourceReference(ForegroundProperty, chosen ? "LinkCaretBrush" : "PrefsMutedBrush");
                label.FontWeight = chosen ? FontWeights.SemiBold : FontWeights.Normal;
            });
        }
        PageBody.Children.Add(themes);
        foreach (var (accent, title, color) in new[] { ("Blue","经典蓝","#2563EB"), ("Crimson","绯红","#CE233E") })
        {
            var check = Symbol("M4 13l5 5L20 6", 16, "SelectedTextBrush");
            var dot = new Border { Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)),
                Child = check, CornerRadius = new CornerRadius(12), Width = 23, Height = 23 };
            var outline = new Border { Child = dot, CornerRadius = new CornerRadius(16),
                Padding = new Thickness(3), BorderThickness = new Thickness(1) };
            AddChoice(accents, title, outline, () => Settings.Accent = accent);
            refresh.Add(() =>
            {
                bool chosen = accent == Settings.Accent;
                check.Visibility = chosen ? Visibility.Visible : Visibility.Hidden;
                if (chosen) outline.SetResourceReference(BorderBrushProperty, "AccentBrush");
                else outline.BorderBrush = Brushes.Transparent;
            });
        }
        foreach (var update in refresh) update();
        PageBody.Children.Add(Row("强调色", "", accents));
    }
}
