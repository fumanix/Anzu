using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Anzu.Plugins;
using Anzu.App;

internal static partial class Program
{
    // This helper is the only process used by the live close/terminate checks.
    private static int OwnedTestWindow()
    {
        using var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        var app=new Application();
        var test=new Window { Title="Anzu-QA-"+((IPEndPoint)listener.LocalEndpoint).Port, ShowActivated=false, Width=110, Height=45,
            WindowStyle=WindowStyle.ToolWindow, Left=-8000, Top=-8000 };
        var timer=new DispatcherTimer { Interval=TimeSpan.FromSeconds(25) };
        timer.Tick+=(_,_)=>test.Close();
        timer.Start();
        return app.Run(test);
    }

    private static async Task VerifyMissingPlugins()
    {
        LocalStore.Root=Directory.CreateTempSubdirectory("AnzuMissing-").FullName;
        var opts=new Options {Hotkey="", WindowsSearch=false};
        opts.ApplyTheme();
        using var window=new LauncherWindow(opts,false);
        window.Start(false);
        foreach (string query in new[]{"fy hello","kill test","port 80"})
        {
            window.Query.Text=query;
            await WaitForAsync(()=>window.Notice.Text.Contains("暂不可用"));
            Check(window.Notice.Text.Contains("暂不可用"),"missing optional provider stays isolated: "+query);
        }
        window.Query.Text="=6*7";
        Check(window.Rows.SelectedItem is Row { Title:"42" },"base functionality after missing plugins");
    }

    private static async Task VerifyPlugins(LauncherWindow window,Options options,Action<Key,bool> key)
    {
        var text=window.Query;
        var rows=window.Rows;
        var commands=new AppPlugins(new Options(),directory:()=>LocalStore.Root);
        Check(commands.Commands.Count==7 && commands.Registry.Match("fy",out _)==null &&
              commands.Registry.Match("CMD",out _)?.Keyword=="cmd","bare keywords are exclusive to commands");
        Check(commands.RenameCommand("cmd","fy")!=null && commands.RenameCommand("cmd","reboot")!=null &&
              commands.RenameCommand("cmd","two words")!=null && commands.RenameCommand("cmd","term")==null &&
              commands.Registry.Match("term",out _)?.Keyword=="term" && commands.Registry.Match("cmd",out _)==null,
              "command aliases reject conflicts and reroute immediately");
        commands.SetEnabled(commands.Commands["cmd"],false);
        Check(commands.Registry.Match("term",out _)==null,"disabled command does not intercept ordinary search");
        var touch=commands.Registry.Match("touch 会议记录.md",out var filename)!;
        var create=(await commands.QueryAsync(touch,filename,default)).Items.Single().Actions[0];
        var path=Path.Combine(LocalStore.Root,filename);
        Check(!File.Exists(path),"preview never creates a file");
        await create.Run!(default);
        Check(File.Exists(path) && (await create.Run!(default)).Message!.Contains("已存在"),"touch creates once in captured directory");
        var oldTheme=options.Theme;
        var oldAccent=options.Accent;
        options.Theme="Dark";
        options.Accent="Blue";
        options.ApplyTheme();
        text.Text="cmd";
        await WaitForAsync(()=>rows.Items.Count==2);
        Check(rows.Items.Cast<Row>().Select(x=>x.Item.Plugin?.Id).SequenceEqual(["cmd","cmda"]),
            "bare cmd shows standard and elevated rows");
        await Task.Delay(160);
        Save(window,"commands");
        Check(rows.Items.Cast<Row>().All(x=>x.Icon!=null && x.Icon==CommandArt.Get(x.Item.Plugin?.Id)),"launcher and preferences use the same command art");
        text.Text="psh";
        await WaitForAsync(()=>rows.SelectedItem is Row {Item.Plugin.Id:"psh"} && rows.Items.Count==2);
        Check(rows.Items.Cast<Row>().Select(x=>x.Item.Plugin?.Id).SequenceEqual(["psh","psha"]),"PowerShell administrator pair");
        await Task.Delay(160);
        Save(window,"powershell");
        text.Text="cmd";
        await WaitForAsync(()=>rows.SelectedItem is Row {Item.Plugin.Id:"cmd"});
        options.DisabledCommands.Add("psha");
        text.Text="psh";
        await WaitForAsync(()=>rows.Items.Count==1);
        Check(rows.Items.Cast<Row>().Single().Item.Plugin?.Id=="psh","disabled elevated action omitted");
        options.DisabledCommands.Clear();
        var fakeCalls=0;
        // Supply a harmless action even if the default-selection test ever regresses.
        var fake=new PluginAction("重启","", _=>
        {
            Interlocked.Increment(ref fakeCalls);
            return Task.FromResult(new PluginResult([],"模拟重启"));
        },Confirmation:"确定要立即重启吗？请先保存所有工作。");
        text.Text="reboot";
        await WaitForAsync(()=>rows.SelectedItem is Row { Item.Plugin.Id:"reboot" });
        window.ExecutePlugin(fake,"reboot");
        await Task.Delay(160);
        Check(window.PowerPrompt.IsVisible && rows.Items.Count==0,"power prompt replaces actionable results");
        Save(window,"power-confirmation");
        // Use explicit modifiers so unrelated system keyboard input cannot change the simulated decision.
        window.HandlePowerKey(Key.Enter,false,ModifierKeys.None);
        await WaitForAsync(()=>rows.SelectedItem is Row { Item.Plugin.Id:"reboot" });
        Check(!window.PowerPrompt.IsVisible && fakeCalls==0,"default power confirmation is cancel");
        window.ExecutePlugin(fake,"reboot");
        window.HandlePowerKey(Key.Right,false,ModifierKeys.None);
        window.HandlePowerKey(Key.Enter,true,ModifierKeys.None);
        window.HandlePowerKey(Key.Enter,false,ModifierKeys.Control);
        Check(window.PowerPrompt.IsVisible && fakeCalls==0,"repeat or modified Enter cannot confirm power requests");
        window.HandlePowerKey(Key.Enter,false,ModifierKeys.None);
        await WaitForAsync(()=>window.Notice.Text=="模拟重启");
        Check(fakeCalls==1 && !window.PowerPrompt.IsVisible,"explicit selection executes mock once");
        options.Theme=oldTheme;
        options.Accent=oldAccent;
        options.ApplyTheme();
        text.Text="FY hello";
        await WaitForAsync(()=>rows.SelectedItem is Row { Item.Plugin:not null });
        Check(rows.SelectedItem is Row { Item.Plugin.Actions.Count:1 } prompt &&
            prompt.Item.Plugin.Actions[0].Settings, "fy manual, unconfigured, no transmission");
        await Task.Delay(150);
        Save(window,"translate");
        Check(rows.Items.Cast<Row>().All(x=>x.Item.Plugin?.Actions.All(a=>a.Web==null)==true),
            "translation stays inside Anzu");
        options.DisabledPlugins.Add("fy");
        text.Text="fy private";
        Check(rows.Items.Count==0 && window.Notice.Text.Contains("已关闭"),"disabled fy does not fall through to file search");
        options.DisabledPlugins.Clear();
        text.Text="port 65536";
        await WaitForAsync(()=>window.Notice.Text.Contains("65535"));
        Check(rows.Items.Count==0 && window.Notice.Text.Contains("65535"),"port rejects invalid number");
        text.Text="kill ";
        text.Text="=24*7";
        await Task.Delay(250);
        Check(rows.SelectedItem is Row { Title:"168" },"cancelled process batch cannot replace calculation");
        if (Environment.GetCommandLineArgs().Contains("--preview-process-icons"))
        {
            options.Accent="Blue";
            options.ApplyTheme();
            text.Text="kill a";
            await WaitForAsync(()=>rows.Items.Count>0 && rows.Items.Cast<Row>().Take(6).All(r=>r.Icon!=null));
            await Task.Delay(160);
            Check(rows.Items.Count>0 && rows.Items.Cast<Row>().All(r=>r.Subtitle=="" && !r.Title.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)),
                "process list shows names only");
            Save(window,"process-icons");
            var folder=Directory.CreateDirectory(Path.Combine(LocalStore.Root,"Documents"));
            folder.CreateSubdirectory("项目资料");
            File.WriteAllText(Path.Combine(folder.FullName,"会议纪要.txt"),"");
            text.Text=folder.FullName;
            await WaitForAsync(()=>rows.Items.Count==2 && rows.Items.Cast<Row>().All(r=>r.Icon!=null));
            await Task.Delay(160);
            Check(rows.Items.Count==2 && rows.Items.Cast<Row>().All(r=>r.Subtitle==r.Item.Path),
                "file and folder retain their full paths");
            Save(window,"file-paths");
        }
        if (!Environment.GetCommandLineArgs().Contains("--check-owned-process")) return;
        foreach (var force in new[]{false,true})
        {
            var helper=Path.ChangeExtension(typeof(Program).Assembly.Location,".exe");
            using var child=Process.Start(new ProcessStartInfo(helper,"--owned-test-window")
                { UseShellExecute=false, CreateNoWindow=true })!;
            var pid=child.Id.ToString();
            await WaitForAsync(()=>{child.Refresh();return child.HasExited || child.MainWindowTitle.StartsWith("Anzu-QA-");});
            if (child.HasExited) throw new Exception("Test helper exited "+child.ExitCode);
            var port=child.MainWindowTitle.Replace("Anzu-QA-","");
            Check(ushort.TryParse(port,out _) && !child.HasExited,"isolated window and local listener ready");
            text.Text="port "+port;
            await WaitForAsync(()=>rows.Items.Count>0 || window.Notice.Text.Length!=0);
            Check(rows.Items.Cast<Row>().Any(x=>x.Item.Plugin?.Actions[0].CopyText==pid && x.Subtitle.Contains("TCP") && !x.Subtitle.Contains(helper)),
                "real loopback listener maps to owned PID, defaults to copy");
            if (!force)
            {
                await WaitForAsync(()=>rows.SelectedItem is Row { Icon:not null });
                Check(rows.SelectedItem is Row { Icon:not null, GlyphVisibility:Visibility.Collapsed } portRow &&
                      portRow.Item.Plugin?.AppIconPath==helper, "port displays the owning executable icon");
                await Task.Delay(160);
                Save(window,"port");
            }
            text.Text="kill "+pid;
            await WaitForAsync(()=>rows.Items.Count>0 || window.Notice.Text.Length!=0);
            var item=(rows.SelectedItem as Row)?.Item.Plugin;
            Check(item!=null && item.Actions.Single(x=>x.Shortcut==PluginShortcut.Copy).CopyText==pid
                && item.Actions[0].Title=="请求关闭主窗口" && !child.HasExited,
                "exact PID isolated and normal close is default: "+window.Notice.Text);
            await WaitForAsync(()=>rows.SelectedItem is Row { Icon:not null });
            Check(rows.SelectedItem is Row { Icon:not null, GlyphVisibility:Visibility.Collapsed } processRow &&
                  processRow.Item.Plugin?.AppIconPath==helper && processRow.Item.Path==null,
                  "process icon replaces glyph without creating a launch target");
            await Task.Delay(160);
            Save(window,"process");
            var copy=LauncherWindow.ResolvePluginAction(item!,null,LauncherWindow.EnterVerb(ModifierKeys.Shift));
            Check(copy?.CopyText==pid && LauncherWindow.ResolvePluginAction(item!,copy,Verb.Force)==null,
                "modifier chooses PID copy and filtered actions cannot force a hidden target");
            text.CaretIndex=text.Text.Length;
            key(Key.Right,false);
            var action=rows.Items.Cast<Row>().Single(x=>x.Item.Command?.Shortcut==PluginShortcut.Force).Item.Command!;
            Check(action.Confirmation?.Contains(pid)==true,"force has target-specific confirmation");
            await Task.Delay(160);
            Save(window,"process-actions");
            key(Key.Escape,false);
            if (child.HasExited || child.MainModule?.FileName!=helper) throw new InvalidOperationException("Test helper changed");
            if (force)
            {
                // Only exercise the isolated helper's exact PID, never an arbitrary process row.
                var result=await action.Run!(default);
                Check(result.Message?.Contains("1 个进程")==true,"force action for owned test process");
            }
            else
            {
                await Task.Delay(160);
                key(Key.Enter,false);
                key(Key.Enter,true);
            }
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Check(child.ExitCode==(force?1:0),force?"owned process terminated":"owned window closed normally");
            text.Text="port "+port;
            await WaitForAsync(()=>window.Notice.Text.Contains("没有"));
            Check(!rows.Items.Cast<Row>().Any(x=>x.Item.Plugin?.Actions[0].CopyText==pid) &&
                window.Notice.Text.Contains("没有"),"process released test port");
        }
    }
}
