using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Anzu.Plugins;
using Anzu.App.Sources;

namespace Anzu.App;

internal partial class LauncherWindow
{
    private readonly AppPlugins plugins;
    // Keep just the active batch for Ctrl+K / back. Do not resubmit a completed translation.
    private PluginResult? pluginBatch;

    internal static PluginAction? ResolvePluginAction(PluginItem item, PluginAction? selected, Verb verb)
    {
        if (verb==Verb.Open) return selected??item.Actions.FirstOrDefault();
        var shortcut=Shortcut(verb);
        if (shortcut==PluginShortcut.None) return null;
        // In the filtered action layer never reach outside the selected row.
        if (selected!=null) return selected.Shortcut==shortcut ? selected : null;
        return item.Actions.FirstOrDefault(a=>a.Shortcut==shortcut);
    }

    internal static Verb EnterVerb(ModifierKeys mods) => mods switch
    {
        ModifierKeys.Control => Verb.Reveal,
        ModifierKeys.Shift => Verb.Copy,
        ModifierKeys.Control | ModifierKeys.Shift => Verb.Force,
        _ => Verb.Open
    };
    private static PluginShortcut Shortcut(Verb verb) => verb switch
    {
        Verb.Copy => PluginShortcut.Copy, Verb.Reveal => PluginShortcut.Reveal,
        Verb.Force => PluginShortcut.Force, _ => PluginShortcut.None
    };

    private static string ActionDetail(PluginAction a) => a.Shortcut switch
    {
        PluginShortcut.Copy => "Shift + Enter    "+a.Detail,
        PluginShortcut.Reveal => "Ctrl + Enter    "+a.Detail,
        PluginShortcut.Force => "Ctrl + Shift + Enter    "+a.Detail,
        _ => a.Detail
    };

    private async Task ShowTranslationProgressAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(510,token);
            if (!token.IsCancellationRequested && pluginBatch==null && IsVisible && !composing)
                FeedbackText("正在翻译…");
        }
        catch (OperationCanceledException) { }
    }

    private void OpenCommands()
    {
        OpenPreferences();
        if (preferences!=null) preferences.Navigation.SelectedIndex=2;
    }

    internal void ExecutePlugin(PluginAction action,string? itemId)
    {
        var input=beforeActions?.Text??Query.Text;
        var slot=plugins.Registry.Match(input,out _);
        if (slot==null || !plugins.Registry.IsEnabled(slot) || search==null || search.IsCancellationRequested) return;
        if (slot.AcceptsBareKeyword)
        {
            if (itemId==null || !plugins.Commands.TryGetValue(itemId,out var commandSlot) ||
                !plugins.Registry.IsEnabled(commandSlot)) return;
            if (itemId is "shutdown" or "reboot")
            {
                if (slot==commandSlot && !string.IsNullOrWhiteSpace(action.Confirmation))
                    ShowPowerPrompt(action,slot,itemId);
                return;
            }
        }
        if ((action.Shortcut==PluginShortcut.Force || action.Web!=null) && string.IsNullOrWhiteSpace(action.Confirmation)) return;
        if (action.Confirmation is {} warning)
        {
            var generation=gate.CurrentSnapshot.Stamp;
            suspended=true;
            try
            {
                if (MessageBox.Show(this,warning,action.Title+" · Anzu",MessageBoxButton.YesNo,
                    MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
            }
            finally
            {
                suspended=false;
                if (!disposing && IsVisible) Query.Focus();
            }
            if (disposing || !IsVisible || generation!=gate.CurrentSnapshot.Stamp ||
                search.IsCancellationRequested || !plugins.Registry.IsEnabled(slot)) return;
        }
        if (action.Settings) { OpenSettings(true,plugins.HasTranslationSettings(slot)); return; }
        if (action.CopyText is {} text) { Clipboard.SetText(text); Dismiss(); return; }
        if (action.RevealPath is {} path)
        {
            if (!FileSources.DirectPath(path) || !Desktop.Reveal(path)) throw new IOException();
            Dismiss();
            return;
        }
        if (action.Web is {} url)
        {
            if (url.Scheme!=Uri.UriSchemeHttps || !plugins.AllowsWeb(slot,url.IdnHost) || !url.IsDefaultPort ||
                url.UserInfo.Length!=0) throw new InvalidOperationException();
            using var browser=Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute=true });
            Dismiss();
            return;
        }
        if (action.Run==null) return;
        RunPluginAction(action,input);
    }

    private void RunPluginAction(PluginAction action,string input)
    {
        if (target!=null)
        {
            target=null;
            beforeActions=null;
            SetInput(input);
        }
        Refresh(operation:action);
    }
}
