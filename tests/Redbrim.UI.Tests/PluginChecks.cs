using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Anzu.Plugins;
using Redbrim.App;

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
        text.Text="FY hello";
        await WaitForAsync(()=>rows.SelectedItem is Row { Item.Plugin:not null });
        Check(rows.SelectedItem is Row { Item.Plugin.Actions.Count:>=2 } prompt &&
            prompt.Item.Plugin.Actions[0].Settings, "fy manual, unconfigured, no transmission");
        await Task.Delay(150);
        Save(window,"translate");
        text.CaretIndex=text.Text.Length;
        key(Key.Right,false);
        Check(window.Context.IsVisible && rows.Items.Cast<Row>().Any(x=>x.Item.Command is { Web:not null,Confirmation:not null }),
            "translation menu requires explicit web consent");
        key(Key.Escape,false);
        Check(text.Text=="FY hello" && rows.SelectedItem is Row { Item.Plugin:not null },"back restores cached plugin batch");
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
            var helper=Path.Combine(AppContext.BaseDirectory,"Redbrim.UI.Tests.exe");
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
