using Anzu.Plugins;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Anzu.App.Sources;
using Anzu.Core.Calculator;
using Anzu.Core.Modifiers;
using Anzu.Core.Session;

namespace Anzu.App;

internal enum Kind { App, Document, Directory, Number, Action, Plugin }
internal enum Verb { Open, Reveal, Copy, Favorite, Expand, Force }

internal sealed record Hit(string Key,string Name,string Detail,Kind Kind,string? Path=null,
    ProgramHit? App=null,string? Value=null,Verb Verb=Verb.Open, PluginItem? Plugin=null, PluginAction? Command=null)
{
    public bool Restricted => Kind==Kind.Document && AnzuModifierPolicy.IsRiskyFilePath(Path);
    public string? CommandId { get; init; }
}

internal partial class LauncherWindow
{
    private sealed record Frame(string? Directory,string Text,string? Selected,string? Top,double Offset,int Limit);
    private readonly Stack<Frame> history=new();
    private string? folder;
    private Hit? target;
    private Frame? beforeActions;
    private int limit=500;
    private string Scope => Digest((folder??"")+"\n"+(beforeActions?.Text??Query.Text).Trim());
    private static string Digest(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s.ToUpperInvariant())));
    private ScrollViewer? scroll;
    private QueryStamp? presented;
    private Row[] rows=[];
    private Row? Selected => Rows.SelectedItem as Row;

    private Frame Capture()
    {
        double offset=scroll?.VerticalOffset??0;
        return new(folder,Query.Text,Selected?.Item.Key,rows.ElementAtOrDefault((int)(offset/52))?.Item.Key,offset%52,limit);
    }
    private void Restore(Frame frame)
    {
        target=null;
        beforeActions=null;
        folder=frame.Directory;
        limit=frame.Limit;
        SetInput(frame.Text);
        Refresh(frame,replay:pluginBatch);
    }
    private void EnterFolder(string path)
    {
        history.Push(beforeActions??Capture());
        beforeActions=null;
        target=null;
        folder=path;
        limit=500;
        SetInput("");
        Refresh();
    }
    private void Actions(Hit? hit)
    {
        if (beforeActions!=null) { Restore(beforeActions); return; }
        if (hit==null || hit.Plugin?.Actions.Count==0) return;
        beforeActions=Capture() with { Selected=hit.Key };
        target=hit;
        SetInput("");
        Refresh();
    }
    private void Back()
    {
        if (beforeActions!=null) Restore(beforeActions);
        else if (history.TryPop(out var old)) Restore(old);
        else Dismiss();
    }
    private void BackClick(object sender,RoutedEventArgs e)=>Back();
    private void ClearClick(object sender,RoutedEventArgs e)
    {
        SetInput("");
        Refresh();
        Query.Focus();
    }
    private IEnumerable<Hit> ActionList(Hit item)
    {
        Hit Act(Verb v,string name,string detail) => new(item.Key+":"+v,name,detail,Kind.Action,Verb:v);
        if (item.Plugin is {} plugin)
        {
            int i=0;
            foreach (var a in plugin.Actions)
                yield return new(item.Key+":"+(i++),a.Title,ActionDetail(a),Kind.Action,Command:a);
            yield break;
        }
        if (item.Kind==Kind.Number) { yield return Act(Verb.Copy,"复制计算结果",item.Name); yield break; }
        if (!item.Restricted && (item.Kind!=Kind.Directory || options.Directory))
            yield return Act(Verb.Open,item.Kind==Kind.Directory ? "进入目录" : item.Kind==Kind.App ? "打开应用" : "打开文件",item.Name);
        if (item.Path!=null)
        {
            yield return Act(Verb.Reveal,"在资源管理器中显示","Ctrl + Enter    "+item.Path);
            yield return Act(Verb.Copy,"复制完整路径","Shift + Enter");
        }
        if (!item.Restricted) yield return Act(Verb.Favorite,usage.Favorites.GetValueOrDefault(Scope)==item.Key ? "取消首选" : "设为首选",item.Name);
    }

    private void Refresh(Frame? restore=null, PluginResult? replay=null, PluginAction? operation=null)
    {
        ResetPowerPrompt();
        CancelPress();
        if (target==null) { everythingMonitor.Stop(); everythingOnline=null; }
        search?.Cancel();
        search?.Dispose();
        _ = RefreshAsync(restore,replay,operation);
    }
    private async Task RefreshAsync(Frame? restore, PluginResult? replay, PluginAction? operation)
    {
        search=new CancellationTokenSource();
        var token=search.Token;
        long epoch=sourceEpoch;
        var text=Query.Text.Trim();
        var stamp=gate.BeginQuery(Query.Text,preferredRestoreKey:restore?.Selected);
        presented=null;
        InputState();
        ShowRows([]);
        FeedbackText(null);
        if (target==null) pluginBatch=null;
        var favorite=usage.Favorites.GetValueOrDefault(Scope);
        bool Current()=>!token.IsCancellationRequested && epoch==sourceEpoch && !composing && IsVisible;
        void Publish(IEnumerable<Hit> items,string source,bool final=true)
        {
            var batch=items.Select((x,i)=>new QueryCandidate(x.Key,x.Name,x.Detail,(source=="app" ? 100000 : 0)-i,source,
                x.Key==favorite,x)).ToArray();
            var applied=gate.ApplyBatch(stamp.SessionId,stamp.Generation,source,batch,final);
            if (!applied.Accepted) return;
            var snap=applied.Snapshot;
            var previous=presented==null && restore==null ? null : Selected?.Item.Key;
            var offset=scroll?.VerticalOffset??0;
            ShowRows(snap.Items.Select(x=>new Row((Hit)x.Payload!,x.IsPinned)).ToArray());
            if (rows.Length==0) return;
            var desired=previous ?? restore?.Selected;
            var index=desired==null ? snap.SelectedIndex : Array.FindIndex(rows,r=>r.Item.Key==desired);
            if (index<0 && final) FeedbackText("来源已变化，请重新选择。");
            Rows.SelectedIndex=index;
            if (index>=0 && desired!=null) gate.SelectIndex(index);
            if (restore?.Top!=null && previous==null)
            {
                var top=Array.FindIndex(rows,r=>r.Item.Key==restore.Top);
                if (top>=0) offset=top*52+restore.Offset;
            }
            if (offset>0) _ = Dispatcher.InvokeAsync(()=> { if (Current()) scroll?.ScrollToVerticalOffset(offset); },DispatcherPriority.Loaded);
            AwaitPresentation();
        }

        try
        {
            if (target!=null)
            {
                Publish(ActionList(target).Where(x=>(x.Name+x.Detail).Contains(text,StringComparison.OrdinalIgnoreCase)),"actions");
                if (rows.Length==0) FeedbackText("没有匹配的动作，清空筛选词可查看全部动作。");
                return;
            }
            if (folder==null && text=="") return;
            if (folder!=null || text is "/" or "~" || text.StartsWith(@"~\") || text.StartsWith("~/") ||
                text.Length>=3 && text[1]==':' && text[2] is '\\' or '/')
            {
                if (!options.Directory) { FeedbackText("目录浏览已关闭。",("打开偏好设置",OpenPreferences)); return; }
                var path=folder??text;
                var data=await files.BrowseAsync(path,folder==null ? "" : text,limit,token);
                if (!Current()) return;
                Publish(data.Items.Select(FileItem),"folder");
                if (data.HasMore) FeedbackText(data.Message,("继续加载",()=> { limit+=500; Refresh(Capture()); }));
                else if (data.Message!=null) FeedbackText(data.Message);
                return;
            }
            if (plugins.Registry.Match(Query.Text,out var argument) is {} slot)
            {
                if (!plugins.Registry.IsEnabled(slot))
                {
                    if (slot.AcceptsBareKeyword) FeedbackText(slot.Name+"已关闭。",("命令",OpenCommands));
                    else FeedbackText(slot.Name+"已关闭。",("插件",PluginPreferences));
                    return;
                }
                if (operation!=null) FeedbackText("正在执行 · "+operation.Title);
                if (slot.Keyword=="fy" && replay==null && operation==null)
                    _ = ShowTranslationProgressAsync(token);
                var response=replay ?? await (operation?.Run is {} action
                    ? plugins.Registry.DispatchAsync(slot,action,token)
                    : plugins.QueryAsync(slot,argument,token));
                if (!Current() || !plugins.Registry.IsEnabled(slot)) return;
                if (slot.AcceptsBareKeyword && operation!=null && response.Items.Count==0 && response.Message==null)
                {
                    Dismiss();
                    return;
                }
                pluginBatch=response;
                Publish(response.Items.Select(x=>new Hit("plugin:"+slot.Keyword+":"+x.Id,x.Title,x.Detail,
                    Kind.Plugin,Plugin:x) { CommandId=slot.AcceptsBareKeyword ? x.Id : null }),"plugin:"+slot.Keyword);
                if (operation!=null && response.Items.Count==0 && response.Message!=null)
                    FeedbackText(response.Message,("刷新结果",()=>Refresh()));
                else FeedbackText(response.Message);
                return;
            }
            var calc=SafeDecimalCalculator.Evaluate(text);
            if (calc.ErrorKind!=CalculatorErrorKind.NotAnExpression)
            {
                if (!options.Calculator) FeedbackText("计算器已关闭。",("打开偏好设置",OpenPreferences));
                else if (!calc.IsSuccess) FeedbackText(calc.ErrorMessage);
                else Publish([new("number:"+calc.RawValue,calc.FormattedValue!,"按 Enter 复制计算结果",Kind.Number,Value:calc.RawValue)],"calc");
                return;
            }
            bool fileEnabled=options.WindowsSearch || options.Everything;
            if (options.Everything)
            {
                everythingOnline=FileSources.IsEverythingRunning();
                everythingMonitor.Start();
            }
            var result=fileEnabled ? files.SearchAsync(text,options.Everything,options.WindowsSearch,token) : null;
            if (options.Apps)
            {
                if (!ready.IsCompleted) FeedbackText("正在读取已安装的应用…");
                try { await ready.WaitAsync(token); }
                catch (Exception ex) when (ex is not OperationCanceledException) { if (Current()) FeedbackText("应用列表暂不可用。"); }
                if (!Current()) return;
                FeedbackText(null);
                var matches=programs.Search(text).OrderByDescending(x=>usage.Launches.GetValueOrDefault(x.Id));
                // Wait for an explicit file favorite before presenting the first row.
                if (favorite?.StartsWith("file:",StringComparison.Ordinal)==true && result!=null)
                {
                    await result;
                    if (!Current()) return;
                }
                Publish(matches.Select(a=>new Hit("app:"+a.Id,a.Name,a.DisplayPath,Kind.App,a.Path,a)),"app",!fileEnabled);
            }
            if (result==null)
            {
                if (rows.Length==0) FeedbackText("没有匹配的应用，文件名搜索已关闭。",("打开偏好设置",OpenPreferences));
                return;
            }
            if (rows.Length==0) FeedbackText("正在搜索文件…");
            var batch=await result;
            if (!Current()) return;
            FeedbackText(null);
            if (batch.Items.Count>0 || rows.Length==0 || restore?.Selected!=null)
                Publish(batch.Items.Select(FileItem),options.Everything && !batch.FellBack ? "everything" : "windows");
            if (rows.Length==0 || batch.FellBack || batch.Message!=null && batch.Items.Count>0)
            {
                var links=new List<(string,Action)>();
                if (options.Directory) links.Add(("浏览目录",()=>EnterFolder(batch.BrowsePath??"/")));
                if (batch.Message?.Contains("重试")==true) links.Add(("重试",()=>Refresh()));
                links.Add(("搜索设置",OpenPreferences));
                FeedbackText(batch.Message??"已搜索的位置没有匹配项。",links.ToArray());
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (Current()) FeedbackText("当前来源不可用，已保留输入。",("重试",()=>Refresh()),("偏好设置",OpenPreferences));
        }
    }
    private static Hit FileItem(FileHit item)=>new("file:"+Digest(item.Path),item.Name,
        item.IsDirectory && item.Name==item.Path ? "" :
        !item.IsDirectory && AnzuModifierPolicy.IsRiskyFilePath(item.Path) ? "仅定位 · "+item.Path : item.Path,
        item.IsDirectory ? Kind.Directory : Kind.Document,item.Path);

    private void ShowRows(Row[] items)
    {
        rows=items;
        // A file batch replaces the rows even when WPF reuses the visible image controls.
        foreach (var row in items.Take(visibleCount))
            if (row.Item.Kind==Kind.App) _ = UpdateIconAsync(row);
        Rows.ItemsSource=items;
        Rows.Visibility=items.Length==0 ? Visibility.Collapsed : Visibility.Visible;
        Rows.Height=Math.Min(visibleCount,items.Length)*52;
        scroll?.ScrollToTop();
        UpdatePanel();
        NumberRows();
    }
    private void AwaitPresentation()
    {
        presented=null;
        CompositionTarget.Rendering-=Presented;
        CompositionTarget.Rendering+=Presented;
        Rows.InvalidateVisual();
        PreviewModifier();
    }
    private void Presented(object? sender,EventArgs args)
    {
        CompositionTarget.Rendering-=Presented;
        if (!IsVisible || composing || rows.Length==0) return;
        var snapshot=gate.CurrentSnapshot;
        if (snapshot.Items.Count==rows.Length && Rows.ItemsSource==rows) presented=snapshot.Stamp;
    }
    private void Scrolled(object sender,ScrollChangedEventArgs args)
    {
        if (args.OriginalSource is not ScrollViewer viewer) return;
        scroll=viewer;
        NumberRows();
    }
    private int FirstVisible=>(int)Math.Ceiling((scroll?.VerticalOffset??0)/52);
    private void NumberRows()
    {
        var first=FirstVisible;
        var end=(int)Math.Floor(((scroll?.VerticalOffset??0)+Rows.Height)/52);
        for (int i=0;i<rows.Length;i++)
            rows[i].Hint=i>=first && i<end ? $"Alt+{i-first+1}" : "";
    }
}
