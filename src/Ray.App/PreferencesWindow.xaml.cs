using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Ray.App;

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
    private int diagnosis;
    private static readonly string[] Titles = ["常规", "搜索", "命令", "插件", "关于"];

    public PreferencesWindow(PreferencesModel model)
    {
        this.model = model;
        InitializeComponent();
        if (model.AvailableUpdate is { } latest) OfferUpdate(latest);
        Closing += (_, e) => { if (InstallingUpdate) e.Cancel = true; };
        Deactivated += (_, _) => { if (Recording) Dismiss(); };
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
        record = CommandButton("", OpenHotkeyMenu);
        ShowHotkey();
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

    private void ShowPrompt(string title, string description, FrameworkElement action, UIElement? body = null)
    {
        previousFocus = Keyboard.FocusedElement;
        var heading = LabelText(title, 19);
        heading.FontWeight = FontWeights.SemiBold;
        Prompt.Children.Add(heading);
        var detail = Note(description);
        detail.Margin = new Thickness(0, 10, 0, 0);
        Prompt.Children.Add(detail);
        if (body != null) Prompt.Children.Add(body);
        var footer = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 22, 0, 0) };
        var cancel = CommandButton("取消", Dismiss);
        DockPanel.SetDock(cancel, Dock.Right);
        DockPanel.SetDock(action, body != null ? Dock.Left : Dock.Right);
        action.Margin = new Thickness(body != null ? 0 : 12, 0, 0, 0);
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
        Recording = false;
        pendingGesture = null;
        Prompt.Children.Clear();
        Overlay.Visibility = Visibility.Collapsed;
        SettingsPane.IsEnabled = true;
        previousFocus?.Focus();
        previousFocus = null;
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
        Source = new BitmapImage(new Uri($"pack://application:,,,/Ray;component/Brand/ray-{size}.png")),
        Width = display, Height = display
    };

    private static Viewbox Miniature(string theme, string accent)
    {
        // Fixed coordinates keep the split view aligned as the window shrinks.
        var picture = new Grid { Width = 256, Height = 132 };
        void Layer(bool dark, Rect clip)
        {
            static Color Paint(string hex) => (Color)ColorConverter.ConvertFromString(hex);
            var scene = new Grid { Clip = new RectangleGeometry(clip) };
            var background = new LinearGradientBrush(
                Paint(dark ? "#3863B6" : "#AED6FF"), Paint(dark ? "#202F63" : "#CFD8FF"), 35);
            scene.Children.Add(new Border { CornerRadius = new CornerRadius(11), Background = background });
            scene.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M94 132Q160 65 256 54V121Q256 132 245 132Z"),
                Fill = new LinearGradientBrush(Paint(dark ? "#294A97" : "#78A3F7"), Paint(dark ? "#13295A" : "#486FD4"), 50)
            });
            var mode = dark ? "Dark" : "Light";
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri($"pack://application:,,,/Ray;component/Appearance/{accent}-{mode}.png");
            image.DecodePixelWidth = 512;
            image.EndInit();
            image.Freeze();
            scene.Children.Add(new Image { Source = image, Stretch = Stretch.Uniform,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius=10, ShadowDepth=3, Opacity=.25 } });
            picture.Children.Add(scene);
        }
        if (theme=="System")
        {
            Layer(false, new Rect(0, 0, 128, 132));
            Layer(true, new Rect(128, 0, 128, 132));
        }
        else Layer(theme=="Dark", new Rect(0, 0, 256, 132));
        return new Viewbox { Child = picture, Stretch = Stretch.Uniform };
    }

    private void Appearance()
    {
        var refreshAccent = new List<Action>();
        var themes = new UniformGrid { Rows=1, Margin=new Thickness(-8,0,-8,0) };
        foreach (var (theme, title) in new[] { ("System","跟随系统"), ("Light","浅色"), ("Dark","深色") })
        {
            var choice = new RadioButton
            {
                Tag=title, IsChecked=Settings.Theme==theme,
                Cursor=Cursors.Hand, Margin=new Thickness(8,0,8,0), FontSize=15,
                Template=(ControlTemplate)FindResource("ThemeChoice")
            };
            choice.SetResourceReference(ForegroundProperty, "TextBrush");
            AutomationProperties.SetName(choice, title);
            choice.Checked += (_, _) => { Settings.Theme=theme; model.Changed(); };
            refreshAccent.Add(() => choice.Content=Miniature(theme, Settings.Accent));
            themes.Children.Add(choice);
        }
        PageBody.Children.Add(themes);

        var accents = new StackPanel { Orientation=Orientation.Horizontal, Margin=new Thickness(0,18,0,24) };
        accents.Children.Add(LabelText("强调色"));
        foreach (var (accent, title, color) in new[] { ("Blue","经典蓝","#2563EB"), ("Crimson","绯红","#CE233E") })
        {
            var check = Symbol("M4 13l5 5L20 6", 16, "SelectedTextBrush");
            var dot = new Border { Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)),
                Child = check, CornerRadius = new CornerRadius(12), Width = 23, Height = 23 };
            var button = LinkButton(title, () =>
            {
                if (Settings.Accent==accent) return;
                Settings.Accent=accent;
                model.Changed();
                foreach (var refresh in refreshAccent) refresh();
            });
            button.Content=dot;
            refreshAccent.Add(() => check.Visibility=Settings.Accent==accent ? Visibility.Visible : Visibility.Hidden);
            button.Margin=new Thickness(12,0,0,0);
            button.BorderThickness=new Thickness(0);
            button.Padding=new Thickness(2);
            button.ToolTip=title;
            AutomationProperties.SetName(button, title);
            accents.Children.Add(button);
        }
        foreach (var refresh in refreshAccent) refresh();
        PageBody.Children.Add(accents);
    }
}
