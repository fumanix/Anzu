using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Redbrim.App;

internal partial class PreferencesWindow
{
    private AppPlugins? fallbackPlugins;
    private AppPlugins Extensions => model.Plugins ?? (fallbackPlugins ??= new AppPlugins(Settings));

    private void PluginPage()
    {
        var slots=Extensions.Registry.Slots;
        Heading("输入关键词和空格即可使用",true);
        Group(slots.Select(slot =>
        {
            var toggle=Toggle(slot.Name,Extensions.Registry.IsEnabled(slot),(_,value)=>
            {
                if (value) Settings.DisabledPlugins.Remove(slot.Keyword);
                else Settings.DisabledPlugins.Add(slot.Keyword);
                model.Changed();
            });
            var name=LabelText(slot.Keyword,14);
            name.FontFamily=new FontFamily("Consolas");
            name.FontWeight=FontWeights.SemiBold;
            name.HorizontalAlignment=HorizontalAlignment.Center;
            name.SetResourceReference(ForegroundProperty,"LinkCaretBrush");
            var badge=new Border { Child=name, Width=51, Height=28, CornerRadius=new CornerRadius(6),
                VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(14,0,0,0) };
            badge.SetResourceReference(BackgroundProperty,"PrefsControlBrush");
            var line=new DockPanel();
            line.Children.Add(badge);
            line.Children.Add(Row(slot.Name,slot.Example,toggle));
            return line;
        }).ToArray());
        Heading("翻译服务");
        Group(Row("Azure Translator","配置密钥后可在搜索框内翻译。也可通过 Ctrl + K 使用网页翻译。",
            CommandButton("翻译设置",ShowTranslationSettings)));
        PageBody.Children.Add(Note("仅加载随 Anzu 发布的插件。进程与端口查询在本机执行，不会持续监控。"));
    }

    internal void ShowTranslationSettings()
    {
        Navigation.SelectedIndex=3;
        Scroll.ScrollToTop();
        PageBody.Children.Clear();
        var header=new DockPanel { Margin=new Thickness(0,0,0,16) };
        var back=CommandButton("‹  插件扩展",()=>
        {
            PageBody.Children.Clear();
            var label=LabelText("插件扩展",22);
            label.FontWeight=FontWeights.SemiBold;
            label.Margin=new Thickness(0,0,0,14);
            PageBody.Children.Add(label);
            PluginPage();
        });
        back.Margin=new Thickness(0,0,14,0);
        header.Children.Add(back);
        var title=LabelText("翻译设置",21);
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
        Heading("Azure Translator",true);
        Group(Row("订阅密钥","仅用于请求微软翻译服务。",key),
              Row("资源区域","如 eastus，全局资源可留空。",region),
              Row("本机凭据","",buttons));
        PageBody.Children.Add(status);
        Heading("发送方式");
        Group(Row("输入后自动翻译","仅在 fy 模式停顿 0.5 秒后发给微软。关闭时按 Enter 发送。",auto));
        PageBody.Children.Add(Note("不保存翻译记录。使用网页翻译前会单独确认，网址可能保留在浏览器历史记录中。"));
    }
}
