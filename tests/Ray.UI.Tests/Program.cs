using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Security.Cryptography;
using System.Text;
using Ray.Plugins.Translation;
using Ray.App;
using Ray.App.Sources;

internal static partial class Program
{
    private static readonly string Output=Path.Combine(AppContext.BaseDirectory,"snapshots");
    private static void Check(bool ok,string test)
    {
        if (!ok) throw new Exception("FAILED "+test);
        Console.WriteLine("PASS "+test);
    }
    private static void Save(FrameworkElement element,string name)
    {
        element.UpdateLayout();
        var bitmap=new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth),(int)Math.Ceiling(element.ActualHeight),96,96,PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(Output);
        using var stream=File.Create(Path.Combine(Output,name+".png"));
        encoder.Save(stream);
    }
    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (int i=0;i<120 && !condition();i++) await Task.Delay(25);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }
    [STAThread]
    private static int Main()
    {
        if (Environment.GetCommandLineArgs().Contains("--hold-image"))
        {
            Console.WriteLine("ready");
            Console.ReadLine();
            return 0;
        }
        if (Environment.GetCommandLineArgs().Contains("--owned-test-window")) return OwnedTestWindow();
        var host=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
        var result=1;
        host.Startup+=async (_,_) =>
        {
            try
            {
                if (Environment.GetCommandLineArgs().Contains("--missing-plugins")) await VerifyMissingPlugins();
                else await VerifyAsync();
                result=0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally { host.Shutdown(); }
        };
        host.Run();
        return result;
    }
    private static void VerifyMigration()
    {
        var parent=Path.Combine(LocalStore.Root,"migration");
        var source=Path.Combine(parent,"Anzu");
        var target=Path.Combine(parent,"Ray");
        Directory.CreateDirectory(Path.Combine(source,"settings"));
        Directory.CreateDirectory(Path.Combine(source,"plugins","sample"));
        File.WriteAllText(Path.Combine(source,"plugins","sample","plugin.json"),"{}");
        File.WriteAllText(Path.Combine(source,"settings","Options.json"),"""{"Theme":"Light"}""");
        const string file="translator-deepseek.dpapi";
        var blob=ProtectedData.Protect(Encoding.UTF8.GetBytes("\nexample-only"),
            Encoding.UTF8.GetBytes("Anzu.DeepSeek"),DataProtectionScope.CurrentUser);
        File.WriteAllBytes(Path.Combine(source,file),blob);
        Check(ProfileMigration.TryMove(target,()=>true) && !Directory.Exists(source) &&
            File.Exists(Path.Combine(target,"plugins","sample","plugin.json")) &&
            File.Exists(Path.Combine(target,"settings","Options.json")),"profile migration with consent");
        var translation=new TranslationSettings(target,TranslationProvider.DeepSeek);
        Check(translation.HasKey && File.ReadAllBytes(Path.Combine(target,file)).SequenceEqual(blob),
            "legacy translation credential works without rewriting it");
        translation.Save("new-example-only","");
        Check(new TranslationSettings(target,TranslationProvider.DeepSeek).HasKey,"Ray credential reload");
        Directory.CreateDirectory(Path.Combine(source,"plugins"));
        Check(!ProfileMigration.TryMove(target,()=>throw new Exception("duplicate prompt")),"never overwrite a Ray profile");
        Check(!ProfileMigration.TryMove(Path.Combine(parent,"decline"),()=>false) && Directory.Exists(source),
            "decline preserves prior configuration");
    }
    private static async Task VerifyAsync()
    {
        LocalStore.Root=Directory.CreateTempSubdirectory("Ray.UI.Tests-").FullName;
        VerifyMigration();
        VerifyUpdatePayload();
        await VerifyUpdateInstallAsync();
        VerifyExplorerDirectory();
        var state=Path.Combine(LocalStore.Root,"state","Usage.json");
        Directory.CreateDirectory(Path.GetDirectoryName(state)!);
        File.WriteAllText(state,"""{"Launches":null,"Favorites":{"x":null}}""");
        var a=LocalStore.Load<Usage>();
        Check(a.Launches.Count==0 && a.Favorites.Count==0,"normalize null history");
        a.Launches["old"]=1;
        Check(LocalStore.Save(a),"save history");
        var stale=LocalStore.Load<Usage>();
        Check(LocalStore.ClearHistory(out var empty) && !LocalStore.Save(stale) &&
            LocalStore.Load<Usage>().Launches.Count==0 && LocalStore.Save(empty),"old session cannot restore cleared history");
        using (var guard=File.Open(state+".lock",FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            Check(!LocalStore.Save(empty) && !Directory.EnumerateFiles(LocalStore.Root,"*.tmp",SearchOption.AllDirectories).Any(),"locked history fails cleanly");
        var settings=Path.Combine(LocalStore.Root,"settings","Options.json");
        Directory.CreateDirectory(Path.GetDirectoryName(settings)!);
        File.WriteAllText(settings,"""{"Hotkey":"Ctrl+Alt+R","Theme":"Light","Accent":"Crimson","Apps":false}""");
        Check(LocalStore.Load<Options>() is { Hotkey:"Ctrl+Alt+R",Theme:"Light",Accent:"Crimson",Apps:false },
            "legacy preferences retain shortcut, appearance and unrelated settings");
        File.WriteAllText(settings,"""{"Hotkey":"","Theme":"Dark","Accent":"Blue"}""");
        Check(LocalStore.Load<Options>() is { Hotkey:"",Theme:"Dark",Accent:"Blue" },"legacy tray-only preference");
        File.WriteAllText(settings,"""{"Hotkey":null,"Theme":null,"Accent":null}""");
        Check(LocalStore.Load<Options>() is { Hotkey:"", Theme:"Dark", Accent:"Blue" },"normalize null preferences");
        File.Delete(settings);
        Check(LocalStore.Load<Options>() is { Hotkey:"Alt+Space",Theme:"System" },"new profile starts with default shortcut and system theme");
        Check(FileSources.DirectPath(typeof(Program).Assembly.Location) &&
            !FileSources.DirectPath(@"\\server\share\x.txt") && !FileSources.DirectPath(@"C:\foo:bar.txt") &&
            !FileSources.DirectPath(@"C:\x\..\file.txt"),"enforce local direct paths");
        Check(new Options() is { WindowsSearch:true, Everything:false, Apps:true, Directory:true, Calculator:true },
            "default providers require neither Everything nor Listary");
        var aliases=ProgramSource.Keys("微信","音乐","银行","重庆");
        Check(new[]{"WEIXIN","WX","YINYUE","YY","YINHANG","CHONGQING"}.All(aliases.Contains),"full pinyin, initials, alternate readings");
        var options=new Options { Hotkey="",WindowsSearch=false };
        options.ApplyTheme();
        using var window=new LauncherWindow(options,integrateDesktop:false);
        VerifyDoubleCtrl(window);
        Check(window.Title=="Ray" && window.Icon!=null && window.Hat.Source!=null &&
            typeof(Options).Assembly.GetName().Name=="Ray", "Ray launcher identity and icons");
        window.Start(true);
        window.Wake();
        window.UpdateLayout();
        await Task.Delay(120);
        var text=window.Query;
        var rows=window.Rows;
        void KeyDown(Key key,bool up=false)
        {
            var input=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(text),Environment.TickCount,key)
                { RoutedEvent=up ? Keyboard.PreviewKeyUpEvent : Keyboard.PreviewKeyDownEvent };
            text.RaiseEvent(input);
        }
        Console.WriteLine($"Panel {window.PanelBody.ActualWidth} x {window.PanelBody.ActualHeight}");
        Check(window.PanelBody.ActualWidth==640 && window.PanelBody.ActualHeight==66 && rows.Items.Count==0,"empty 640 x 66");
        Save(window,"empty");
        text.Text="0.1+0.2";
        await Task.Delay(155);
        Check(rows.SelectedItem is Row { Title:"0.3" },"decimal");
        var first=(ListBoxItem)rows.ItemContainerGenerator.ContainerFromIndex(0);
        Console.WriteLine($"First row {first.TranslatePoint(new Point(),rows).Y}, height {first.ActualHeight}, viewport {rows.ActualHeight}");
        Save(window,"decimal");
        text.CaretIndex=text.Text.Length;
        KeyDown(Key.Right);
        Check(rows.SelectedItem is Row { Title:"复制计算结果" },"action layer");
        KeyDown(Key.Escape);
        Check(text.Text=="0.1+0.2","restore query");
        text.Clear();
        Check(rows.Items.Count==0,"clear");
        text.Text="/";
        await WaitForAsync(()=>rows.Items.Count>0);
        await Task.Delay(190);
        Console.WriteLine($"Drives {rows.Items.Count} {window.PanelBody.ActualHeight} {rows.ActualHeight} {window.Notice.Text}");
        Check(rows.Items.Count>0 && Math.Abs(window.PanelBody.ActualHeight-(79+52*Math.Min(6,rows.Items.Count)))<1,"drives");
        Save(window,"drives");
        await Task.Delay(155);
        Check(window.IsActive && text.IsKeyboardFocused,"native input focus");
        KeyDown(Key.Enter);
        text.Text="=1+1";
        KeyDown(Key.Enter,true);
        Check(!window.Context.IsVisible,"stale return cancelled");
        text.Text="/";
        await WaitForAsync(()=>rows.Items.Count>0);
        await Task.Delay(160);
        KeyDown(Key.Enter);
        KeyDown(Key.Enter,true);
        await WaitForAsync(()=>window.Context.IsVisible);
        Check(window.Context.IsVisible && text.Text=="","enter local drive by return");
        text.Text="2025";
        await Task.Delay(120);
        Check(!rows.Items.Cast<Row>().Any(r=>r.Item.Kind==Kind.Number),"directory filter bypasses calculator");
        KeyDown(Key.Escape);
        KeyDown(Key.Back);
        await WaitForAsync(()=>text.Text=="/" && rows.Items.Count>0);
        Check(text.Text=="/" && rows.SelectedIndex==0,"directory return restores selection");
        text.Text="re";
        await WaitForAsync(()=>rows.Items.Count>0);
        Check(rows.Items.Count>0,"installed apps");
        Check(rows.Items.Cast<Row>().All(r=>r.Item.Kind==Kind.App &&
            (r.Item.Path!=null ? r.Subtitle==r.Item.Path : r.Subtitle==@"shell:AppsFolder\"+r.Item.App!.AppId) &&
            !r.Title.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)), "app names above launch paths");
        var packaged=new ProgramHit("Example","app-key",null,"Example_123!App");
        Check(packaged.DisplayPath==@"shell:AppsFolder\Example_123!App" && packaged.Path==null,
            "packaged shell address is not a filesystem target");
        const string exe=@"C:\Program Files\Example\Example.exe";
        var appRow=new Row(new Hit("example","Example",exe,Kind.App,exe),false){Hint="Alt+1"};
        appRow.PreviewAppAction(ModifierKeys.Shift);
        Check(appRow.Subtitle==exe && appRow.Hint=="复制","Shift keeps application path visible");
        appRow.PreviewAppAction(ModifierKeys.Control);
        Check(appRow.Subtitle==exe && appRow.Hint=="定位","Ctrl keeps application path visible");
        appRow.PreviewAppAction(ModifierKeys.None);
        Check(appRow.Hint=="Alt+1","release restores the row shortcut");
        Check(!FileSources.IncludeSearchResult("ExampleSetup.EXE",false,"Example") &&
            !FileSources.IncludeSearchResult("Example.msi",false,"Example") &&
            !FileSources.IncludeSearchResult("Example.lnk",false,"Example") &&
            FileSources.IncludeSearchResult("Example.EXE",false,".exe") &&
            FileSources.IncludeSearchResult("Example.msi",true,"Example") &&
            FileSources.IncludeSearchResult("Example.pdf",false,"Example"), "filter installers only in default searches");
        text.CaretIndex=text.Text.Length;
        await Task.Delay(180);
        Save(window,"apps");
        KeyDown(Key.Right);
        Check(window.Context.IsVisible && rows.Items.Count>0,"actions");
        await Task.Delay(175);
        Save(window,"actions");
        KeyDown(Key.Escape);
        Check(text.Text=="re","back to list");
        if (Environment.GetCommandLineArgs().Contains("--check-app-icons"))
        {
            await VerifyApplicationIcons(window, options);
            options.WindowsSearch=false;
        }
        if (Environment.GetCommandLineArgs().Contains("--preview-app-paths"))
        {
            foreach (var (query,theme) in new[]{("co","Dark"),("微信","Light")})
            {
                options.Theme=theme;
                options.ApplyTheme();
                text.Text=query;
                await WaitForAsync(()=>rows.Items.Count>0 && rows.Items.Cast<Row>().Take(6).All(r=>r.Item.Path==null || r.Icon!=null));
                await Task.Delay(180);
                if (rows.Items.Count>0) Save(window,"app-paths-"+theme);
            }
            options.Theme="Dark";
            options.ApplyTheme();
        }
        options.WindowsSearch=true;
        for (int i=0;i<50;i++) text.Text="unmatched"+i;
        text.Text="(1280+320)/4";
        await Task.Delay(350);
        Check(rows.SelectedItem is Row { Title:"400" } && rows.Items.Count==1,"stale batches discarded");
        options.Apps=false;
        text.Text="年报";
        await WaitForAsync(()=>window.Notice.Text!="正在搜索文件…");
        Check(rows.Items.Count!=0 || window.Notice.Text.Length!=0,"real file search diagnosis");
        await Task.Delay(160);
        Save(window,"scope");
        options.Theme="Light";
        options.Accent="Crimson";
        options.ApplyTheme();
        text.Text="=24*365";
        await Task.Delay(160);
        Save(window,"light");
        if (Environment.GetCommandLineArgs().Contains("--benchmark"))
        {
            options.WindowsSearch=false;
            options.Apps=true;
            var times=new List<double>();
            for (int i=0;i<200;i++)
            {
                var draw=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                void Frame(object? s,EventArgs e)
                {
                    CompositionTarget.Rendering-=Frame;
                    draw.TrySetResult();
                }
                CompositionTarget.Rendering+=Frame;
                var watch=Stopwatch.StartNew();
                text.Text=i%2==0 ? "re" : "e";
                await draw.Task.WaitAsync(TimeSpan.FromSeconds(3));
                times.Add(watch.Elapsed.TotalMilliseconds);
            }
            Console.WriteLine($"App input-to-render P95 {times.Order().ElementAt(189):F1} ms for {times.Count} searches");
        }
        await VerifyPlugins(window,options,KeyDown);
        window.Hide();
        using var files=new FileSources();
        var indexed=await files.SearchAsync("Windows",false,true,default);
        Console.WriteLine($"Windows Search returned {indexed.Items.Count} hits; {indexed.Message}");
        if (Environment.GetCommandLineArgs().Contains("--benchmark") && indexed.Items.Count>0)
        {
            var times=new List<double>();
            int count=0;
            foreach(var i in Enumerable.Range(0,200))
            {
                var watch=Stopwatch.StartNew();
                var hits=await files.SearchAsync(i%2==0 ? "Windows" : "Microsoft",false,true,default);
                if (hits.Items.Count>0) count++;
                times.Add(watch.Elapsed.TotalMilliseconds);
            }
            Console.WriteLine($"Index including debounce P95 {times.Order().ElementAt(189):F1} ms for {times.Count} searches ({count} nonempty)");
        }
        var batch=await files.BrowseAsync(AppContext.BaseDirectory,"Ray",500,default);
        Check(batch.Items.Count>0 && batch.Items.All(x=>x.Name.Contains("Ray",StringComparison.OrdinalIgnoreCase)),"filter local folder");
        foreach (var bad in new[]{@"\\host\share",@"\\.\C:",@"C:\file:ads"})
            Check((await files.BrowseAsync(bad,"",10,default)).Items.Count==0,"reject non-local/alternate stream");
        var fallback=await files.SearchAsync("nonexistent-ray-test",true,true,default);
        Check(fallback.Message!=null || fallback.Items.Count>0,"optional Everything or fallback");
        if (!FileSources.IsEverythingRunning())
            Check(fallback.FellBack,"Everything absent, Windows Search fallback");
        options.Theme="Dark"; options.Accent="Blue"; options.Hotkey="Alt+Space"; options.Apps=true; options.ApplyTheme();
        bool? startupState=false;
        var prefs=new PreferencesWindow(new PreferencesModel
        {
            Options=options, SetHotkey=v=>v=="Ctrl+Space" ? "组合键已被占用，请换一组。原设置已保留。" : null,
            SetStartup=v=>{startupState=v;return null;}, GetStartup=()=>startupState, Changed=options.ApplyTheme,
            ClearHistory=()=>true, DescribeSources=()=>files.DescribeAsync(default)
        }) { ShowActivated=false };
        Check(prefs.Title=="Ray 偏好设置" && prefs.Icon!=null,"Ray preferences identity");
        prefs.Show();
        for(int i=0;i<5;i++)
        {
            prefs.Navigation.SelectedIndex=i;
            await Task.Delay(135);
            Save(prefs,"prefs"+i);
            Check(prefs.PageBody.Children.Count>0 && prefs.ActualWidth==Math.Min(1060,prefs.MaxWidth) &&
                  prefs.ActualHeight==Math.Min(684,prefs.MaxHeight) && (prefs.ActualHeight<684 || prefs.Scroll.ScrollableHeight<1),
                  "preferences "+i+" scroll="+prefs.Scroll.ScrollableHeight);
        }
        options.Theme="Light"; options.ApplyTheme();
        for (int i=0;i<5;i++)
        {
            prefs.Navigation.SelectedIndex=i;
            await Task.Delay(90);
            Save(prefs,"prefs-light-"+i);
            void PressKey(UIElement target, Key key) =>
                target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(prefs),Environment.TickCount,key)
                    { RoutedEvent=Keyboard.PreviewKeyDownEvent });
            void ClickSetting(string name) => Descendants<Button>(prefs.PageBody)
                .Single(b=>System.Windows.Automation.AutomationProperties.GetName(b)==name || b.Content as string==name)
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (i==0)
            {
                await VerifyHotkeyPreferences(prefs,options);
                ClickSetting("清理记录…");
                Check(prefs.Overlay.IsVisible,"clearing history requires confirmation");
                PressKey(prefs,Key.Escape);
                var choices=Descendants<RadioButton>(prefs.PageBody).ToArray();
                Check(choices.Length==3 && choices.Select(c=>c.TranslatePoint(new Point(),prefs).Y).Distinct().Count()==1 &&
                      Descendants<Image>(prefs.PageBody).Count(im=>im.Source.Width>0)==4,"three aligned themes with split system preview");
                choices[0].IsChecked=true;
                Check(options.Theme=="System" && choices.Count(c=>c.IsChecked==true)==1,"system theme is exclusive");
                Save(prefs,"prefs-system");
                choices[2].IsChecked=true;
                ClickSetting("绯红");
                Save(prefs,"prefs-crimson");
                Check(options.Theme=="Dark" && options.Accent=="Crimson" &&
                      Descendants<Image>(prefs.PageBody).All(im=>im.Source.ToString()!.Contains("Crimson-")),"theme and accent change in place");
                Check(LocalStore.Save(options) && LocalStore.Load<Options>() is { Theme:"Dark",Accent:"Crimson",Hotkey:DoubleCtrl.Gesture },
                    "appearance and double Ctrl persist together");
                choices[1].IsChecked=true;
                ClickSetting("经典蓝");
                var originalSize=new Size(prefs.Width,prefs.Height);
                prefs.Width=640;
                prefs.Height=480;
                await Task.Delay(90);
                Save(prefs,"prefs-compact");
                Check(choices.All(c=>c.ActualWidth>90 && c.TranslatePoint(new Point(c.ActualWidth,0),prefs).X<=prefs.ActualWidth)
                    && prefs.Scroll.ScrollableHeight>0,"compact themes fit and remaining settings scroll");
                prefs.Width=originalSize.Width;
                prefs.Height=originalSize.Height;
                await Task.Delay(90);
            }
            if (i==2)
            {
                var drawings=Descendants<Image>(prefs.PageBody).Select(icon=>icon.Source).ToArray();
                Check(drawings.Length==7 && drawings.Distinct().Count()==7 &&
                    drawings.All(icon=>icon is DrawingImage && icon.IsFrozen),"seven distinct vector command icons");
                var fields=Descendants<TextBox>(prefs.PageBody).ToArray();
                Check(fields.Length==7 && fields.All(box=>CommandArt.Get(box.Text)!=null),"keyword fields match command art");
                var field=fields.Single(b=>b.Text=="cmd");
                field.Text="psh";
                PressKey(field,Key.Enter);
                Check(field.Text=="cmd" && !options.CommandKeywords.ContainsKey("cmd"),"conflicting keyword restored");
                field.Text="term";
                PressKey(field,Key.Enter);
                Check(options.CommandKeywords["cmd"]=="term","edited keyword applied on Enter");
                field.Text="cmd";
                PressKey(field,Key.Enter);
                ClickSetting("预览命令效果");
                await Task.Delay(90);
                prefs.UpdateLayout();
                Save(prefs,"command-preview");
                Check(Descendants<TextBlock>(prefs.PageBody).Any(t=>t.Text=="以管理员身份打开命令提示符"),"preview includes elevated command");
                ClickSetting("shutdown");
                await Task.Delay(90);
                Check(Descendants<TextBlock>(prefs.PageBody).Any(t=>t.Text=="按 Enter 后需要再次确认"),"power preview only shows a warning");
                PressKey(prefs,Key.Escape);
                Check(Descendants<TextBox>(prefs.PageBody).Count()==7,"Escape returns to commands");
                ClickSetting("预览命令效果");
                prefs.UpdateLayout();
                Check(!Descendants<TextBox>(prefs.PageBody).Any() && !Descendants<CheckBox>(prefs.PageBody).Any(),"command examples are read-only");
            }
        }
        prefs.Navigation.SelectedIndex=3;
        await Task.Delay(130);
        Check(Descendants<CheckBox>(prefs.PageBody).Count()==3,"independent plugin toggles");
        var translation=Descendants<CheckBox>(prefs.PageBody).Single(x=>System.Windows.Automation.AutomationProperties.GetName(x)=="快速翻译");
        translation.IsChecked=false;
        translation.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(options.DisabledPlugins.SetEquals(["fy"]),"translation toggle isolated");
        prefs.ShowTranslationSettings();
        await Task.Delay(130);
        Save(prefs,"translation-settings");
        Check(prefs.Scroll.ScrollableHeight<1,"translation settings fit");
        void SelectTranslator(string name) => Descendants<Button>(prefs.PageBody)
            .Single(b=>b.Content as string==name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        SelectTranslator("通义千问");
        await Task.Delay(100);
        Save(prefs,"qwen-settings");
        Check(options.TranslationService=="Qwen" && !Descendants<TextBox>(prefs.PageBody).Any() &&
            Descendants<PasswordBox>(prefs.PageBody).Count()==1,"Qwen needs only an API key");
        var auto=Descendants<CheckBox>(prefs.PageBody).Single();
        auto.IsChecked=false;
        auto.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        SelectTranslator("DeepSeek");
        Check(options.TranslationService=="DeepSeek" && !options.QwenAutoTranslate &&
              Descendants<CheckBox>(prefs.PageBody).Single().IsChecked==true,"provider auto settings are independent");
        SelectTranslator("百度翻译");
        await Task.Delay(120);
        Save(prefs,"baidu-settings");
        Check(options.UseBaiduTranslation && prefs.Scroll.ScrollableHeight<1 &&
            Descendants<TextBox>(prefs.PageBody).Any(x=>System.Windows.Automation.AutomationProperties.GetName(x)=="百度 APP ID"),
            "Baidu translation settings fit and expose APP ID");
        SelectTranslator("Azure");
        Check(!options.UseBaiduTranslation && options.TranslationService=="Azure","switch back to Azure");
        await Task.Delay(100);
        Save(prefs,"azure-settings");
        foreach (var stateToRead in new bool?[]{true,null,false})
        {
            startupState=stateToRead;
            prefs.Navigation.SelectedIndex=1;
            prefs.Navigation.SelectedIndex=0;
            await Task.Delay(110);
            var startup=Descendants<CheckBox>(prefs.PageBody).Single(x=>System.Windows.Automation.AutomationProperties.GetName(x)=="登录时启动");
            Check(startup.IsChecked==startupState && startup.IsEnabled==startupState.HasValue,
                "startup readback "+(startupState?.ToString()??"unavailable"));
        }
        prefs.Close();
        await VerifyUpdates(options);
        await VerifyExternalPlugins();
    }
}
