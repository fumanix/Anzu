using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Redbrim.App;

internal static partial class Program
{
    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T:DependencyObject
    {
        for (int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
        {
            var child=VisualTreeHelper.GetChild(parent,i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private static async Task VerifyExternalPlugins()
    {
        var options=new Options { Theme="Dark", Hotkey="" };
        options.ApplyTheme();
        var plugins=new AppPlugins(options);
        var page=new PreferencesWindow(new PreferencesModel
        {
            Plugins=plugins, Options=options, SetHotkey=_=>null, SetStartup=_=>null, Changed=()=>LocalStore.Save(options),
            ClearHistory=()=>true, DescribeSources=()=>Task.FromResult("")
        }) { ShowActivated=false };
        page.Show();
        page.Navigation.SelectedIndex=3;
        void Click(string title)
        {
            page.UpdateLayout();
            Descendants<Button>(page.PageBody).Single(b=>b.Content is string s && s==title)
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            page.UpdateLayout();
        }
        void Toggle(string name,bool value)
        {
            var box=Descendants<CheckBox>(page.PageBody).Single(b=>System.Windows.Automation.AutomationProperties.GetName(b)==name);
            box.IsChecked=value;
            box.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        var root=plugins.PluginFolder;
        Check(!Directory.Exists(root),"no external folder creation at startup");
        Click("添加示例");
        await Task.Delay(80);
        Check(page.Scroll.ScrollableHeight<1,"two templates fit after adding examples");
        var gh=plugins.Registry.Match("GH 插件",out _)!;
        var hi=plugins.Registry.Match("hi Anzu",out _)!;
        Check(plugins.External.Count==2 && !plugins.Registry.IsEnabled(gh) && !plugins.Registry.IsEnabled(hi)
            && (await plugins.Registry.QueryAsync(hi,"private",default)).Items.Count==0,"external templates default off");
        Toggle("GitHub 搜索",true);
        Toggle("问候语",true);
        var web=(await plugins.Registry.QueryAsync(gh,"a &测试?#",default)).Items.Single().Actions.Single();
        Check(web.Web?.AbsoluteUri=="https://github.com/search?q="+Uri.EscapeDataString("a &测试?#")
            && web.Confirmation?.Contains("github.com")==true && plugins.AllowsWeb(gh,"github.com")
            && !plugins.AllowsWeb(gh,"example.org") && web.Run==null,"external search escapes input and requires confirmation");
        var copy=(await plugins.Registry.QueryAsync(hi,"Anzu",default)).Items.Single().Actions.Single();
        Check(copy.CopyText=="你好，Anzu！" && copy.Run==null && copy.Web==null,"external copy template");
        var saved=LocalStore.Load<Options>();
        var restored=new AppPlugins(saved);
        Check(restored.Registry.IsEnabled(restored.Registry.Match("hi test",out _)!),"external enable persists");
        using (var launcher=new LauncherWindow(saved,false))
        {
            launcher.Start(false);
            launcher.Query.Text="hi Anzu";
            await WaitForAsync(()=>launcher.Rows.SelectedItem is Row { Title:"你好，Anzu！" });
            Check(launcher.Rows.SelectedItem is Row { Title:"你好，Anzu！" },"launcher routes external keyword");
        }
        Toggle("问候语",false);
        Check(!plugins.Registry.IsEnabled(hi) && plugins.Registry.IsEnabled(gh),"external toggles isolated");
        page.Navigation.SelectedIndex=0;
        page.Navigation.SelectedIndex=3;
        await Task.Delay(100);
        Check(page.Scroll.ScrollableHeight<1,"two templates fit");
        Save(page,"external-plugins");
        var github=Path.Combine(root,"github","plugin.json");
        string sample=File.ReadAllText(github);
        File.WriteAllText(github,sample.Replace("github.com","example.org"));
        Click("添加示例");
        Check(File.ReadAllText(github).Contains("example.org") && !plugins.Registry.IsEnabled(plugins.Registry.Match("gh private",out _)!),
            "templates preserve edits, changed content requires opt-in");
        void Manifest(string folder,string content)
        {
            var dir=Directory.CreateDirectory(Path.Combine(root,folder));
            File.WriteAllText(Path.Combine(dir.FullName,"plugin.json"),content);
        }
        File.WriteAllText(github,sample);
        Click("刷新");
        Check(!plugins.Registry.IsEnabled(plugins.Registry.Match("gh input",out _)!),"old template does not silently regain consent");
        Manifest("bad","{");
        Manifest("reserved",sample.Replace("\"gh\"","\"fy\""));
        Manifest("duplicate",sample);
        Manifest("http",sample.Replace("https:","http:").Replace("\"gh\"","\"unsafe\""));
        Manifest("exec",sample.Replace("\"search\"","\"exec\"").Replace("\"gh\"","\"cmd\""));
        Manifest("host",sample.Replace("github.com/search?q={query}","{query}.example.org").Replace("\"gh\"","\"host\""));
        Manifest("null",sample.Replace("\"gh\"","null"));
        Manifest("extra",sample.Replace("\"schema\"", "\"exe\":\"test\", \"schema\""));
        Manifest("large",new string('x',16385));
        Click("刷新");
        Check(plugins.Issues.Count==9 && plugins.External.Keys.SequenceEqual(["hi"]) &&
            plugins.Registry.Match("fy hello",out _)?.Name=="快速翻译","external conflicts and invalid manifests isolated");
        Directory.Move(Path.Combine(root,"greeting"),Path.Combine(LocalStore.Root,"removed-template"));
        Click("刷新");
        Check(plugins.Registry.Match("hi hello",out _)==null,"refresh removes uninstalled plugin");
        page.Close();
    }
}
