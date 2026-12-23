using Anzu.Plugins;
using Anzu.Plugins.Translation;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Anzu.App;

internal partial class PreferencesWindow
{
    private AppPlugins? fallbackPlugins;
    private AppPlugins Extensions => model.Plugins ?? (fallbackPlugins ??= new AppPlugins(Settings));

    private void RedrawPlugins(string? feedback=null)
    {
        PageBody.Children.Clear();
        Scroll.ScrollToTop();
        PluginPage(feedback);
    }

    private void RefreshPlugins(bool examples=false)
    {
        var message="";
        if (examples)
        {
            try
            {
                int added=Extensions.AddExamples();
                message=added==0 ? "同名目录已存在，未覆盖原文件。" : $"已添加 {added} 个示例，请开启后使用。";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                message="未能添加全部示例，请检查目录权限。";
            }
        }
        if (Extensions.Reload()) model.Changed();
        if (!examples && Extensions.Issues.Count==0)
            message=Extensions.External.Count==0 ? "未发现插件，请检查目录层级后刷新。" : $"已刷新，发现 {Extensions.External.Count} 个插件。新插件和改动过的插件需重新开启。";
        RedrawPlugins(message);
    }

    private void OpenPluginFolder()
    {
        try
        {
            var folder=Directory.CreateDirectory(Extensions.PluginFolder);
            if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException();
            using var explorer=Process.Start(new ProcessStartInfo(folder.FullName) { UseShellExecute=true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            MessageBox.Show(this,"无法打开插件目录，请检查目录权限。\n"+Extensions.PluginFolder,"Anzu");
        }
    }

    private static FrameworkElement PluginGlyph(string path, double size, string? color="LinkCaretBrush")
    {
        var icon=new System.Windows.Shapes.Path
        {
            Data=Geometry.Parse(path), StrokeThickness=1.8, Stroke=Brushes.White,
            StrokeLineJoin=PenLineJoin.Round, StrokeStartLineCap=PenLineCap.Round, StrokeEndLineCap=PenLineCap.Round
        };
        if (color!=null) icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,color);
        var canvas=new Canvas { Width=24, Height=24, Children={ icon } };
        return new Viewbox { Child=canvas, Width=size, Height=size, IsHitTestVisible=false };
    }

    private static Border PluginTile(string keyword)
    {
        var (path,start,end)=keyword switch
        {
            "fy"=>("M2 6H14M8 3V6M5 9Q7 14 12 16M12 6Q10 14 3 17M12 21L17 8L22 21M14 17H20","#52a9ff","#2456dc"),
            "kill"=>("M2 12H7L10 5L14 19L17 12H22","#40c5ac","#048775"),
            "port"=>("M4 4H20V15H4ZM7 12V10M10 12V10M14 12V10M17 12V10M12 15V20M6 20H18","#9f8aff","#6654d9"),
            _=>("M9 5H4V10A2.6 2.6 0 1 1 4 15V20H9A2.6 2.6 0 1 1 14 20H19V15A2.6 2.6 0 1 0 19 10V5H14A2.6 2.6 0 1 0 9 5Z","","")
        };
        var tile=new Border { Width=35, Height=35, CornerRadius=new CornerRadius(10), Margin=new Thickness(0,0,15,0),
            Child=PluginGlyph(path,20,start=="" ? "LinkCaretBrush" : null) };
        if (start=="") tile.SetResourceReference(BackgroundProperty,"PrefsTintBrush");
        else tile.Background=new LinearGradientBrush((Color)ColorConverter.ConvertFromString(start),
            (Color)ColorConverter.ConvertFromString(end),50);
        return tile;
    }

    private static Grid PluginAction(Button button, string path, bool framed=false)
    {
        var icon=PluginGlyph(path,16,framed ? "TextBrush" : "LinkCaretBrush");
        icon.HorizontalAlignment=HorizontalAlignment.Left;
        icon.Margin=new Thickness(framed ? 13 : 0,0,0,0);
        button.Padding=framed ? new Thickness(34,5,13,5) : new Thickness(22,0,0,0);
        return new Grid { Children={ button, icon } };
    }

    private void PluginPage(string? feedback=null)
    {
        Heading("插件");
        var slots=Extensions.Registry.Slots.Where(slot=>!slot.AcceptsBareKeyword);
        bool IsExternal(PluginSlot slot)=>Extensions.External.ContainsKey(slot.Keyword);
        DockPanel Entry(PluginSlot slot)
        {
            var toggle=Toggle(slot.Name,Extensions.Registry.IsEnabled(slot),(_,value)=>
            {
                Extensions.SetEnabled(slot,value);
                model.Changed();
            });
            var name=LabelText(slot.Keyword,14);
            name.FontFamily=new FontFamily("Consolas");
            name.HorizontalAlignment=HorizontalAlignment.Center;
            var badge=new Border { Child=name, MinWidth=54, Padding=new Thickness(8,0,8,0), Height=25, CornerRadius=new CornerRadius(5),
                VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(22,0,25,0) };
            badge.SetResourceReference(BackgroundProperty,"PrefsTintBrush");
            var tools=new StackPanel { Orientation=Orientation.Horizontal };
            if (Extensions.HasTranslationSettings(slot))
            {
                var setup=LinkButton("设置  ›",ShowTranslationSettings);
                AutomationProperties.SetName(setup,"快速翻译设置");
                tools.Children.Add(setup);
            }
            tools.Children.Add(badge);
            tools.Children.Add(toggle);
            var detail=slot.Keyword switch
            {
                "fy"=>"中英互译，也可指定目标语言。",
                "kill"=>"按名称或 PID 查找并结束进程。",
                "port"=>"查看占用本机端口的进程。",
                _=>slot.Example
            };
            return new DockPanel { MinHeight=72, ToolTip=slot.Example,
                Children={ PluginTile(slot.Keyword), Row(slot.Name,detail,tools) } };
        }
        Section("内置插件",first:true);
        Group(slots.Where(s=>!IsExternal(s)).Select(Entry).ToArray());
        var actions=new StackPanel { Orientation=Orientation.Horizontal };
        bool empty=Extensions.External.Count==0 && Extensions.Issues.Count==0;
        Action add=()=>RefreshPlugins(true);
        if (!empty) actions.Children.Add(LinkButton("添加示例",add));
        var folder=PluginAction(LinkButton("打开插件目录",OpenPluginFolder),"M2 19V5Q2 3 4 3H9L12 6H20Q22 6 22 8V19H2ZM2 10H22");
        folder.Margin=new Thickness(empty ? 0 : 20,0,20,0);
        actions.Children.Add(folder);
        actions.Children.Add(PluginAction(LinkButton("刷新",()=>RefreshPlugins()),"M20 10A8 8 0 1 0 19.3 16M20 4V10H14"));
        Section("外部插件",actions);
        if (!string.IsNullOrEmpty(feedback)) PageBody.Children.Add(Note(feedback));
        foreach (var issue in Extensions.Issues) PageBody.Children.Add(Note(issue));
        if (empty)
        {
            var outline=new System.Windows.Shapes.Rectangle { RadiusX=12, RadiusY=12, StrokeDashArray=new DoubleCollection { 3,2 } };
            outline.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,"PrefsBorderBrush");
            var example=PluginAction(CommandButton("添加示例",add),"M12 4V20M4 12H20",true);
            var line=new DockPanel { Margin=new Thickness(19,0,19,0),
                Children={ PluginTile(""), Row("还没有外部插件","将插件文件夹放入插件目录，刷新后即可启用。",example) } };
            PageBody.Children.Add(new Grid { MinHeight=87, Margin=new Thickness(0,4,0,0), Children={ outline,line } });
        }
        if (Extensions.External.Count>0)
            Group(slots.Where(IsExternal).OrderBy(s=>s.Keyword).Select(Entry).ToArray());
    }

    internal bool TrialRequested { get; private set; }

    internal void ShowTranslationSettings()
    {
        Navigation.SelectedIndex=3;
        Scroll.ScrollToTop();
        PageBody.Children.Clear();
        Heading("快速翻译",()=>RedrawPlugins());
        try { TranslationForm(); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            PageBody.Children.Add(Note("翻译组件暂不可用，请重新安装 Anzu。"));
        }
    }

    private void TranslationForm()
    {
        var service=Extensions.Translation;
        var provider=service.Provider;
        bool baidu=provider==TranslationProvider.Baidu;
        Section("翻译服务",first:true);
        var choices=new System.Windows.Controls.Primitives.UniformGrid { Rows=1 };
        var segments=new Border { CornerRadius=new CornerRadius(10), Padding=new Thickness(4),
            Margin=new Thickness(0,0,0,21), Child=choices };
        segments.SetResourceReference(BackgroundProperty,"PrefsTintBrush");
        PageBody.Children.Add(segments);
        void Choice(string name,TranslationProvider next)
        {
            var button=CommandButton(name,()=>
            {
                if (provider==next) return;
                service.Select(next,Extensions.Automatic(next));
                Settings.TranslationService=next.ToString();
                Settings.UseBaiduTranslation=next==TranslationProvider.Baidu;
                model.Changed();
                ShowTranslationSettings();
            });
            button.Height=button.MinHeight=33;
            button.FontSize=14;
            button.BorderThickness=new Thickness(1);
            button.BorderBrush=Brushes.Transparent;
            button.Background=Brushes.Transparent;
            button.SetResourceReference(ForegroundProperty,"PrefsMutedBrush");
            if (next==provider)
            {
                button.SetResourceReference(BackgroundProperty,"PrefsControlBrush");
                button.SetResourceReference(ForegroundProperty,"TextBrush");
                button.FontWeight=FontWeights.SemiBold;
                button.Effect=new System.Windows.Media.Effects.DropShadowEffect
                    { BlurRadius=4, ShadowDepth=1, Direction=270, Opacity=.14 };
                AutomationProperties.SetItemStatus(button,"已选择");
                if (System.Windows.Input.InputManager.Current.MostRecentInputDevice is System.Windows.Input.KeyboardDevice)
                    button.Loaded+=(_,_)=>button.Focus();
            }
            choices.Children.Add(button);
        }
        Choice("DeepSeek",TranslationProvider.DeepSeek);
        Choice("通义千问",TranslationProvider.Qwen);
        Choice("Azure",TranslationProvider.Azure);
        Choice("百度翻译",TranslationProvider.Baidu);
        var key=new PasswordBox { MaxLength=512 };
        var account=new TextBox { Text=service.Account, MaxLength=64, IsUndoEnabled=false };
        Grid Field(Control box,string name,string hint)
        {
            box.FontSize=14;
            box.Padding=new Thickness(9,0,9,0);
            box.VerticalContentAlignment=VerticalAlignment.Center;
            box.Background=Brushes.Transparent;
            box.BorderThickness=new Thickness(0);
            box.SetResourceReference(ForegroundProperty,"TextBrush");
            AutomationProperties.SetName(box,name);
            var frame=new Border { Child=box, CornerRadius=new CornerRadius(7), BorderThickness=new Thickness(1) };
            frame.SetResourceReference(BackgroundProperty,"PrefsControlBrush");
            void Highlight()=>frame.SetResourceReference(BorderBrushProperty,box.IsKeyboardFocusWithin?"LinkCaretBrush":"PrefsBorderBrush");
            box.IsKeyboardFocusWithinChanged+=(_,_)=>Highlight();
            Highlight();
            var placeholder=LabelText(hint,14);
            placeholder.IsHitTestVisible=false;
            placeholder.Margin=new Thickness(12,0,0,0);
            placeholder.SetResourceReference(ForegroundProperty,"PrefsMutedBrush");
            void UpdateHint()
            {
                using var password=box==key ? key.SecurePassword : null;
                placeholder.Visibility=(password?.Length ?? account.Text.Length)==0 ? Visibility.Visible : Visibility.Hidden;
            }
            if (box==key) key.PasswordChanged+=(_,_)=>UpdateHint();
            else account.TextChanged+=(_,_)=>UpdateHint();
            UpdateHint();
            return new Grid { Width=260, Height=36, Children={ frame,placeholder } };
        }
        var status=Note(service.HasKey ? "已保存密钥，输入新密钥可替换。" : "尚未配置。密钥由 Windows 按当前用户加密保存。");
        var mode=Note("");
        void Describe(bool enabled)=>mode.Text=enabled
            ? $"停顿 0.5 秒后将原文发送至{service.ServiceName}，可能产生费用。"
            : $"按 Enter 后将原文发送至{service.ServiceName}。";
        Describe(service.AutoTranslate);
        var auto=Toggle("输入后自动翻译",service.AutoTranslate,(_,value)=>
        {
            Extensions.SetAutomatic(value);
            Describe(value);
            model.Changed();
        });

        var clear=LinkButton("移除密钥",()=>
        {
            if (MessageBox.Show(this,$"移除{service.ServiceName}密钥并关闭该服务的自动翻译？","翻译设置",
                MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
            try
            {
                service.Clear();
                Extensions.SetAutomatic(false);
                model.Changed();
                ShowTranslationSettings();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { status.Text="未能移除密钥，请检查本地目录权限。"; }
        });
        clear.Visibility=service.HasKey ? Visibility.Visible : Visibility.Collapsed;
        var trial=CommandButton("试译",()=>
        {
            if (Settings.DisabledPlugins.Contains("fy")) { status.Text="请先在插件中开启快速翻译。"; return; }
            using var pending=key.SecurePassword;
            if (!service.HasKey || pending.Length>0 || service.Account!=account.Text.Trim())
            { status.Text="请先保存密钥再试译。"; return; }
            TrialRequested=true;
            Close();
        });
        trial.ToolTip="在搜索框中试译 See you tomorrow.";
        var save=PrimaryButton(service.HasKey ? "替换密钥" : "保存密钥",()=>
        {
            try
            {
                service.Save(key.Password,account.Text);
                key.Clear();
                clear.Visibility=Visibility.Visible;
                account.Text=service.Account;
                status.Text="密钥已加密保存。点击试译可在搜索框中验证。";
            }
            catch (ArgumentException ex) { status.Text=ex.Message; }
            catch (Exception ex) when (ex is not OutOfMemoryException) { status.Text="未能保存密钥，请检查本地目录权限。"; }
        });
        save.Click+=(_,_)=> { if (service.HasKey) save.Content="替换密钥"; };
        var rows=new List<UIElement>();
        if (baidu) rows.Add(Row("APP ID","",Field(account,"百度 APP ID","百度通用文本翻译 APP ID")));
        if (provider==TranslationProvider.Azure) rows.Add(Row("资源区域","",Field(account,"Azure 资源区域","全局资源可留空")));
        var keyHint=provider==TranslationProvider.Qwen ? "百炼北京地域 API 密钥" : $"输入{service.ServiceName}密钥";
        rows.Add(Row(baidu ? "密钥" : "API 密钥","",Field(key,service.ServiceName+"密钥",keyHint)));
        Group(rows.ToArray());

        var padlock=PluginGlyph("M5 10H19V21H5ZM8 10V7A4 4 0 1 1 16 7V10M12 14V17",15,"PrefsMutedBrush");
        status.Margin=new Thickness(6,0,0,0);
        AutomationProperties.SetLiveSetting(status,AutomationLiveSetting.Polite);
        PageBody.Children.Add(new DockPanel { Margin=new Thickness(0,13,0,19), Children={ padlock,status } });
        var buttons=new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Right };
        save.Margin=new Thickness(12,0,0,0);
        buttons.Children.Add(trial);
        buttons.Children.Add(save);
        clear.HorizontalAlignment=HorizontalAlignment.Left;
        PageBody.Children.Add(new DockPanel { Children={ clear,buttons } });

        Section("翻译方式");
        DockPanel.SetDock(auto,Dock.Right);
        var description=new StackPanel { VerticalAlignment=VerticalAlignment.Center,
            Children={ LabelText("输入后自动翻译",15),mode } };
        Group(new DockPanel { MinHeight=65, Children={ auto,description } });
    }
}
