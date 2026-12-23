using Anzu.Plugins;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Anzu.Core.Session;

namespace Anzu.App;

internal partial class LauncherWindow
{
    private sealed record Press(ExecutionTicket Ticket,Key Key,ModifierKeys Modifiers,MouseButton? Button,
        Verb Action,Hit Item,long Epoch,long? Modified,PluginAction? Command);
    private Press? press;
    private Row? preview;
    private bool finishingIme;
    private bool helpShown;
    private void BeginComposition()
    {
        composing=true;
        CancelPress();
        search?.Cancel();
        PreviewModifier();
    }
    private void EndComposition()
    {
        if (!composing) return;
        composing=false;
        finishingIme=true;
        _ = Dispatcher.InvokeAsync(()=>
        {
            finishingIme=false;
            if (!composing && IsVisible && gate.CurrentSnapshot.RawQuery!=Query.Text) Refresh();
        },DispatcherPriority.Background);
    }
    private void PreviewModifier()
    {
        if (preview!=null)
        {
            preview.Subtitle=preview.Item.Detail;
            preview.PreviewAppAction(ModifierKeys.None);
        }
        preview=Selected;
        if (preview==null || composing || target!=null) return;
        var hit=preview.Item;
        if (hit.Kind==Kind.App)
        {
            preview.PreviewAppAction(Keyboard.Modifiers);
            return;
        }
        if (hit.Plugin!=null)
        {
            var shortcut=Shortcut(EnterVerb(Keyboard.Modifiers));
            if (shortcut!=PluginShortcut.None && hit.Plugin.Actions.FirstOrDefault(a=>a.Shortcut==shortcut) is {} action)
                preview.Subtitle=action.Title;
            return;
        }
        if (Keyboard.Modifiers==ModifierKeys.Control && hit.Path!=null) preview.Subtitle="在资源管理器中显示";
        if (Keyboard.Modifiers==ModifierKeys.Shift)
        {
            if (hit.Path!=null) preview.Subtitle="复制完整路径";
            if (hit.Kind==Kind.Number) preview.Subtitle="复制计算结果";
        }
    }
    private void CancelPress()
    {
        press=null;
        gate.DisarmExecution();
    }
    private static long? Fingerprint(Hit item)
    {
        if (item.Kind!=Kind.Document || item.Restricted || item.Path==null || !Anzu.App.Sources.FileSources.DirectPath(item.Path)) return null;
        try
        {
            var file=new FileInfo(item.Path);
            if (file.Exists && ((int)file.Attributes & 0x00441400)==0) return file.LastWriteTimeUtc.Ticks;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return null;
    }
    private bool Visible(int index)
    {
        if (index<0 || index>=rows.Length || Rows.ItemContainerGenerator.ContainerFromIndex(index) is not ListBoxItem container ||
            !container.IsVisible || container.DataContext!=rows[index]) return false;
        var y=container.TranslatePoint(new Point(),Rows).Y;
        return y>=-1 && y+container.ActualHeight<=Rows.ActualHeight+1 &&
            container.TranslatePoint(new Point(),Under).Y+container.ActualHeight<=Under.ActualHeight+1;
    }
    private void Arm(int index,Key key,Verb verb,MouseButton? button=null)
    {
        CancelPress();
        if (!IsActive || !Query.IsKeyboardFocused || composing || finishingIme || presented!=gate.CurrentSnapshot.Stamp ||
            !Visible(index)) return;
        var hit=rows[index].Item;
        var item=target??hit;
        if (verb==Verb.Open) verb=hit.Verb;
        if (verb==Verb.Open && item.Kind==Kind.Number) verb=Verb.Copy;
        if (verb==Verb.Open && item.Restricted) verb=Verb.Reveal;
        PluginAction? command=null;
        if (item.Plugin is {} plugin)
        {
            if (verb!=Verb.Expand)
            {
                command=ResolvePluginAction(plugin,hit.Command,verb);
                if (command==null) return;
            }
        }
        else if (verb==Verb.Force || verb==Verb.Reveal && item.Path==null ||
            verb==Verb.Copy && item.Path==null && item.Value==null) return;
        if (gate.ArmExecution(index) is { } ticket)
            press=new(ticket,key,Keyboard.Modifiers,button,verb,item,sourceEpoch,Fingerprint(item),command);
    }
    private void Commit(Key key,MouseButton? button=null,int? index=null)
    {
        var p=press;
        press=null;
        if (p==null || composing || finishingIme || !IsActive || !Query.IsKeyboardFocused || key!=p.Key ||
            button!=p.Button || Keyboard.Modifiers!=p.Modifiers || p.Ticket.Stamp!=presented || p.Epoch!=sourceEpoch ||
            index.HasValue && index!=p.Ticket.ExpectedIndex || !Visible(p.Ticket.ExpectedIndex) ||
            !gate.TryCommitExecution(p.Ticket).Accepted) { CancelPress(); return; }
        try
        {
            var item=p.Item;
            if (p.Action==Verb.Expand) { Actions(item); return; }
            if (p.Command is {} command) { ExecutePlugin(command,p.Item.Plugin?.Id); return; }
            if (p.Action==Verb.Favorite)
            {
                if (item.Restricted || item.Kind==Kind.Number) return;
                string scope=Scope;
                var old=usage.Favorites.GetValueOrDefault(scope);
                if (old==item.Key) usage.Favorites.Remove(scope);
                else usage.Favorites[scope]=item.Key;
                if (!LocalStore.Save(usage))
                {
                    if (old==null) usage.Favorites.Remove(scope); else usage.Favorites[scope]=old;
                    FeedbackText("未能保存首选，请检查本地目录权限。");
                    return;
                }
                Back();
                return;
            }
            if (p.Action==Verb.Copy)
            {
                Clipboard.SetText(item.Value??item.Path!);
                Dismiss();
                return;
            }
            if (p.Action==Verb.Reveal)
            {
                if (!Anzu.App.Sources.FileSources.DirectPath(item.Path!,false) || !Desktop.Reveal(item.Path!)) throw new IOException();
                Dismiss();
                return;
            }
            if (item.Restricted || p.Action!=Verb.Open) return;
            if (item.Kind==Kind.Directory)
            {
                if (options.Directory) EnterFolder(item.Path!);
                else FeedbackText("目录浏览已关闭。",("打开偏好设置",OpenPreferences));
                return;
            }
            if (item.App is { } app && options.Apps)
            {
                if (!programs.Launch(app)) throw new IOException();
                usage.Launches[app.Id]=usage.Launches.GetValueOrDefault(app.Id)+1;
                LocalStore.Save(usage);
            }
            else if (item.Kind==Kind.Document && p.Modified!=null && Fingerprint(item)==p.Modified)
            {
                using var process=Process.Start(new ProcessStartInfo(item.Path!) { UseShellExecute=true,Verb="open" });
            }
            else throw new IOException();
            Dismiss();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            FeedbackText(p.Action==Verb.Copy ? "剪贴板暂不可用，请重试。" : "目标已变化或无法打开，请重新选择。",("刷新",()=>Refresh()));
        }
    }
    private static Key RealKey(KeyEventArgs e)=>e.Key==Key.System ? e.SystemKey : e.Key;
    private void KeyDownHandler(object sender,KeyEventArgs e)
    {
        if (composing || finishingIme || e.Key==Key.ImeProcessed) { CancelPress(); return; }
        var key=RealKey(e);
        if (pendingPower!=null && HandlePowerKey(key,e.IsRepeat,Keyboard.Modifiers)) { e.Handled=true; return; }
        if (key!=press?.Key) CancelPress();
        if (key!=Key.Escape) helpShown=false;
        var mods=Keyboard.Modifiers;
        PreviewModifier();
        if (key==Key.Escape)
        {
            if (!e.IsRepeat)
            {
                if (helpShown) { helpShown=false; FeedbackText(null); }
                else if (target==null && folder==null && plugins.Registry.Match(Query.Text,out _)?.Keyword=="fy") Dismiss();
                else if (Query.Text.Length!=0) ClearClick(sender,e);
                else Back();
            }
        }
        else if (key==Key.OemComma && mods==ModifierKeys.Control) OpenPreferences();
        else if (key==Key.F1) { helpShown=true; FeedbackText("↑ ↓ 选择    Enter 执行    Alt + 1–6 快速执行    Ctrl + K 动作\nCtrl + Enter 定位    Shift + Enter 复制    Ctrl + , 偏好设置\nfy 翻译    kill 进程    port 端口    关键词后输入空格"); }
        else if (key==Key.Left && mods==ModifierKeys.Alt && (folder!=null || target!=null) ||
                 key==Key.Back && Query.Text.Length==0 && folder!=null && target==null)
        {
            if (!e.IsRepeat) Back();
        }
        else if (key==Key.K && mods==ModifierKeys.Control || key==Key.Right && mods==0 && Query.SelectionLength==0 &&
            Query.CaretIndex==Query.Text.Length && Selected!=null && target==null)
        {
            if (!e.IsRepeat) Actions(Selected?.Item);
        }
        else if (key is Key.Up or Key.Down && mods==0)
        {
            var state=gate.MoveSelection(key==Key.Up ? -1 : 1);
            Rows.SelectedIndex=state.SelectedIndex;
            if (Selected!=null) Rows.ScrollIntoView(Selected);
            AwaitPresentation();
        }
        else if (key==Key.Enter && (mods is ModifierKeys.None or ModifierKeys.Control or ModifierKeys.Shift ||
            mods==(ModifierKeys.Control|ModifierKeys.Shift) && (target??Selected?.Item)?.Plugin!=null))
        {
            if (!e.IsRepeat) Arm(Rows.SelectedIndex,key,EnterVerb(mods));
        }
        else if (key==Key.C && mods==(ModifierKeys.Control|ModifierKeys.Shift))
        {
            if (!e.IsRepeat) Arm(Rows.SelectedIndex,key,Verb.Copy);
        }
        else if (key is >=Key.D1 and <=Key.D6 && mods==ModifierKeys.Alt)
        {
            if (!e.IsRepeat) Arm(FirstVisible+(key-Key.D1),key,Verb.Open);
        }
        else return;
        e.Handled=true;
    }
    private void KeyUpHandler(object sender,KeyEventArgs e)
    {
        PreviewModifier();
        if (press==null || press.Button!=null) return;
        if (e.Key==Key.ImeProcessed) { CancelPress(); return; }
        Commit(RealKey(e));
        e.Handled=true;
    }
    private int PointerIndex(MouseButtonEventArgs e,out bool tail)
    {
        tail=false;
        for (var element=e.OriginalSource as DependencyObject; element!=null && element!=Rows; element=VisualTreeHelper.GetParent(element))
        {
            if (element is FrameworkElement { Name:"Tail", DataContext:Row { IsCommand:false } }) tail=true;
            if (element is ListBoxItem row) return Rows.ItemContainerGenerator.IndexFromContainer(row);
        }
        return -1;
    }
    private void PointerDown(object sender,MouseButtonEventArgs e)
    {
        var index=PointerIndex(e,out bool tail);
        if (index<0 || e.ChangedButton is not (MouseButton.Left or MouseButton.Right)) return;
        if (target!=null && e.ChangedButton==MouseButton.Right) { e.Handled=true; Back(); return; }
        e.Handled=true;
        Query.Focus();
        bool expand=target==null && (tail || e.ChangedButton==MouseButton.Right);
        var mods=Keyboard.Modifiers;
        if (!expand && (mods & (ModifierKeys.Alt|ModifierKeys.Windows))!=0) { CancelPress(); return; }
        Arm(index,Key.None,expand ? Verb.Expand : EnterVerb(mods),e.ChangedButton);
    }
    private void PointerUp(object sender,MouseButtonEventArgs e)
    {
        int index=PointerIndex(e,out _);
        Commit(Key.None,e.ChangedButton,index);
        e.Handled=true;
    }
}
