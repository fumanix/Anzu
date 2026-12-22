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

    private void PluginPage(string? feedback=null)
    {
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
            name.FontWeight=FontWeights.SemiBold;
            name.HorizontalAlignment=HorizontalAlignment.Center;
            name.SetResourceReference(ForegroundProperty,"LinkCaretBrush");
            var badge=new Border { Child=name, Width=Math.Max(51,slot.Keyword.Length*9+12), Height=28, CornerRadius=new CornerRadius(6),
                VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(14,0,0,0) };
            badge.SetResourceReference(BackgroundProperty,"PrefsControlBrush");
            var line=new DockPanel();
            line.Children.Add(badge);
            var tools=new StackPanel { Orientation=Orientation.Horizontal };
            if (slot.Keyword=="fy")
            {
                var setup=CommandButton("翻译设置  ›",ShowTranslationSettings);
                setup.Margin=new Thickness(0,0,12,0);
                tools.Children.Add(setup);
            }
            tools.Children.Add(toggle);
            var row=Row(slot.Name,slot.Keyword=="fy"?"fy hello    中英互译":slot.Example,tools);
            row.Margin=new Thickness(15,4,15,4);
            line.Children.Add(row);
            return line;
        }
        void Section(string title, bool first, params Button[] actions)
        {
            var header=new DockPanel { Margin=new Thickness(1,first ? 0 : 10,0,8) };
            var tools=new StackPanel { Orientation=Orientation.Horizontal };
            DockPanel.SetDock(tools,Dock.Right);
            foreach (var button in actions)
            {
                button.Margin=new Thickness(8,0,0,0);
                tools.Children.Add(button);
            }
            header.Children.Add(tools);
            var caption=LabelText(title,18);
            caption.FontWeight=FontWeights.SemiBold;
            header.Children.Add(caption);
            PageBody.Children.Add(header);
        }
        Section("内置插件",true);
        Group(slots.Where(s=>!IsExternal(s)).Select(Entry).ToArray());
        Section("外部插件",false,CommandButton("添加示例",()=>RefreshPlugins(true)),
            CommandButton("打开插件目录",OpenPluginFolder),CommandButton("刷新",()=>RefreshPlugins()));
        if (!string.IsNullOrEmpty(feedback)) PageBody.Children.Add(Note(feedback));
        foreach (var issue in Extensions.Issues) PageBody.Children.Add(Note(issue));
        if (Extensions.External.Count==0 && Extensions.Issues.Count==0)
            PageBody.Children.Add(Note("将含 plugin.json 的文件夹放入插件目录，刷新后开启。"));
        if (Extensions.External.Count>0)
            Group(slots.Where(IsExternal).OrderBy(s=>s.Keyword).Select(Entry).ToArray());
    }

    internal bool TrialRequested { get; private set; }

    internal void ShowTranslationSettings()
    {
        Navigation.SelectedIndex=3;
        Scroll.ScrollToTop();
        PageBody.Children.Clear();
        var header=new DockPanel { Margin=new Thickness(0,0,0,12) };
        var back=CommandButton("‹  插件",()=>RedrawPlugins());
        back.Margin=new Thickness(0,0,14,0);
        header.Children.Add(back);
        var title=LabelText("翻译设置",21);
        title.FontWeight=FontWeights.SemiBold;
        header.Children.Add(title);
        PageBody.Children.Add(header);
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
        var choices=new StackPanel { Orientation=Orientation.Horizontal };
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
            button.Margin=new Thickness(4,0,0,0);
            if (next==provider)
            {
                button.SetResourceReference(BackgroundProperty,"AccentBrush");
                button.SetResourceReference(ForegroundProperty,"SelectedTextBrush");
                button.FontWeight=FontWeights.SemiBold;
            }
            choices.Children.Add(button);
        }
        Choice("DeepSeek",TranslationProvider.DeepSeek);
        Choice("通义千问",TranslationProvider.Qwen);
        Choice("Azure",TranslationProvider.Azure);
        Choice("百度翻译",TranslationProvider.Baidu);
        var key=new PasswordBox { MaxLength=512 };
        var account=new TextBox { Text=service.Account, MaxLength=64, IsUndoEnabled=false };
        void StyleField(Control box,string name)
        {
            box.Width=240;
            box.Padding=new Thickness(8,5,8,5);
            box.VerticalContentAlignment=VerticalAlignment.Center;
            box.SetResourceReference(BackgroundProperty,"PrefsControlBrush");
            box.SetResourceReference(ForegroundProperty,"TextBrush");
            box.SetResourceReference(BorderBrushProperty,"SeparatorBrush");
            AutomationProperties.SetName(box,name);
        }
        StyleField(key,service.ServiceName+"密钥");
        StyleField(account,baidu ? "百度 APP ID" : "Azure 资源区域");
        var status=Note(service.HasKey ? "已保存密钥，输入新密钥可替换。" : "尚未配置。密钥由 Windows 按当前用户加密保存。");
        var auto=Toggle("输入后自动翻译",service.AutoTranslate,(_,value)=>
        {
            Extensions.SetAutomatic(value);
            model.Changed();
        });

        var clear=CommandButton("移除密钥",()=>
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
        clear.IsEnabled=service.HasKey;
        var trial=CommandButton("试译",()=>
        {
            if (Settings.DisabledPlugins.Contains("fy")) { status.Text="请先在插件中开启快速翻译。"; return; }
            if (!service.HasKey || key.Password.Length>0 || service.Account!=account.Text.Trim())
            { status.Text="请先保存密钥再试译。"; return; }
            TrialRequested=true;
            Close();
        });
        trial.ToolTip="在搜索框中试译 See you tomorrow.";
        var save=CommandButton("保存密钥",()=>
        {
            try
            {
                service.Save(key.Password,account.Text);
                key.Clear();
                clear.IsEnabled=true;
                account.Text=service.Account;
                status.Text="密钥已加密保存。点击试译可在搜索框中验证。";
            }
            catch (ArgumentException ex) { status.Text=ex.Message; }
            catch (Exception ex) when (ex is not OutOfMemoryException) { status.Text="未能保存密钥，请检查本地目录权限。"; }
        });
        var buttons=new StackPanel { Orientation=Orientation.Horizontal };
        save.Margin=new Thickness(8,0,0,0);
        trial.Margin=new Thickness(8,0,0,0);
        buttons.Children.Add(clear);
        buttons.Children.Add(trial);
        buttons.Children.Add(save);
        var rows=new List<UIElement> { Row("翻译服务","",choices) };
        if (baidu) rows.Add(Row("APP ID","百度通用文本翻译",account));
        if (provider==TranslationProvider.Azure) rows.Add(Row("资源区域","全局资源可留空",account));
        rows.Add(Row(baidu ? "密钥" : "API 密钥",provider==TranslationProvider.Qwen?"百炼北京地域":"",key));
        rows.Add(Row("输入后自动翻译",$"停顿 0.5 秒后将原文发给{service.ServiceName}，关闭时按 Enter 发送。",auto));
        rows.Add(Row("本机凭据","",buttons));
        Group(rows.ToArray());
        PageBody.Children.Add(status);
        status.Margin=new Thickness(0,7,0,0);
    }
}
