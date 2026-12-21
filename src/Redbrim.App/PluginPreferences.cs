using Anzu.Plugins;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Redbrim.App;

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
        var slots=Extensions.Registry.Slots;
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
            var row=Row(slot.Name,slot.Example,toggle);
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
        Section("内置插件",true,CommandButton("翻译设置",ShowTranslationSettings));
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

    internal void ShowTranslationSettings()
    {
        Navigation.SelectedIndex=3;
        Scroll.ScrollToTop();
        PageBody.Children.Clear();
        var header=new DockPanel { Margin=new Thickness(0,0,0,12) };
        var back=CommandButton("‹  插件",()=>RedrawPlugins());
        back.Margin=new Thickness(0,0,14,0);
        header.Children.Add(back);
        var title=LabelText("Azure 翻译设置",21);
        title.FontWeight=FontWeights.SemiBold;
        header.Children.Add(title);
        PageBody.Children.Add(header);
        try { AzureForm(); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            PageBody.Children.Add(Note("翻译组件暂不可用，请重新安装 Anzu。"));
        }
    }

    private void AzureForm()
    {
        var service=Extensions.Translation;
        var key=new PasswordBox { MaxLength=512 };
        var region=new TextBox { Text=service.Region, MaxLength=64, IsUndoEnabled=false };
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
        StyleField(key,"Azure 翻译密钥");
        StyleField(region,"Azure 资源区域");
        var status=Note(service.HasKey ? "已保存密钥，输入新密钥可替换。" : "尚未配置。密钥由 Windows 按当前用户加密保存。");
        var auto=Toggle("输入后自动翻译",service.HasKey && Settings.AutoTranslate,(_,value)=>
        {
            Settings.AutoTranslate=service.AutoTranslate=value;
            model.Changed();
        });
        auto.IsEnabled=service.HasKey;
        var clear=CommandButton("移除密钥",()=>
        {
            if (MessageBox.Show(this,"移除已保存的 Azure 密钥并关闭自动翻译？","翻译设置",
                MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
            try
            {
                service.Clear();
                Settings.AutoTranslate=service.AutoTranslate=false;
                model.Changed();
                ShowTranslationSettings();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { status.Text="未能移除密钥，请检查本地目录权限。"; }
        });
        clear.IsEnabled=service.HasKey;
        var save=CommandButton("保存密钥",()=>
        {
            try
            {
                service.Save(key.Password,region.Text);
                key.Clear();
                clear.IsEnabled=auto.IsEnabled=true;
                status.Text="密钥已加密保存。按 Esc 返回，输入 fy hello 测试。";
            }
            catch (ArgumentException ex) { status.Text=ex.Message; }
            catch (Exception ex) when (ex is not OutOfMemoryException) { status.Text="未能保存密钥，请检查本地目录权限。"; }
        });
        var buttons=new StackPanel { Orientation=Orientation.Horizontal };
        save.Margin=new Thickness(8,0,0,0);
        buttons.Children.Add(clear);
        buttons.Children.Add(save);
        Group(Row("订阅密钥","",key),
              Row("资源区域","全局资源可留空。",region),
              Row("本机凭据","",buttons));
        PageBody.Children.Add(status);
        status.Margin=new Thickness(0,4,0,12);
        Group(Row("输入后自动翻译","仅在 fy 模式停顿 0.5 秒后发给微软。关闭时按 Enter 发送。",auto));
        PageBody.Children.Add(Note("Anzu 不保存翻译记录。网页翻译会先确认，原文可能留在浏览器历史中。"));
    }
}
