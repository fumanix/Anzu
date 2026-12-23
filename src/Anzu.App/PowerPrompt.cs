using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Anzu.Plugins;

namespace Anzu.App;

internal partial class LauncherWindow
{
    private (PluginAction Action,PluginSlot Slot,string Input)? pendingPower;
    private bool confirmSelected;

    private void ShowPowerPrompt(PluginAction action,PluginSlot slot,string id)
    {
        var input=beforeActions?.Text??Query.Text;
        if (target!=null)
        {
            target=null;
            beforeActions=null;
            SetInput(input);
            InputState();
        }
        pendingPower=(action,slot,input);
        PowerIcon.Source=CommandArt.Get(id);
        PowerWarning.Text=id=="reboot" ? "现在重启计算机？" : "现在关闭计算机？";
        ConfirmPower.Content=action.Title;
        SelectConfirmation(false);
        PowerPrompt.Visibility=Visibility.Visible;
        presented=null;
        ShowRows([]);
        FeedbackText(null);
    }

    private void SelectConfirmation(bool yes)
    {
        confirmSelected=yes;
        void Select(Button button,bool selected)
        {
            bool danger=button==ConfirmPower;
            button.SetResourceReference(BackgroundProperty,selected?"AccentBrush":danger?"DangerSurfaceBrush":"PrefsControlBrush");
            button.SetResourceReference(ForegroundProperty,selected?"SelectedTextBrush":danger?"DangerTextBrush":"TextBrush");
            button.SetResourceReference(BorderBrushProperty,selected?"LinkCaretBrush":"SeparatorBrush");
        }
        Select(CancelPower,!yes);
        Select(ConfirmPower,yes);
    }

    private void ResetPowerPrompt()
    {
        pendingPower=null;
        PowerPrompt.Visibility=Visibility.Collapsed;
    }

    internal bool HandlePowerKey(Key key,bool repeat,ModifierKeys modifiers)
    {
        if (pendingPower==null || key is not (Key.Escape or Key.Enter or Key.Left or Key.Right or Key.Tab)) return false;
        if (repeat || modifiers!=ModifierKeys.None) return true;
        if (key==Key.Escape || key==Key.Enter && !confirmSelected) Refresh();
        else if (key==Key.Enter) ConfirmPowerRequest();
        else SelectConfirmation(key==Key.Right || key==Key.Tab && !confirmSelected);
        return true;
    }

    private void CancelPowerClick(object sender,RoutedEventArgs args)=>Refresh();
    private void ConfirmPowerClick(object sender,RoutedEventArgs args)=>ConfirmPowerRequest();

    private void ConfirmPowerRequest()
    {
        if (pendingPower is not {} request || !IsVisible || !IsActive || suspended || composing ||
            search is not { IsCancellationRequested:false } || Query.Text!=request.Input ||
            plugins.Registry.Match(Query.Text,out _)!=request.Slot || !plugins.Registry.IsEnabled(request.Slot)) return;
        ResetPowerPrompt();
        RunPluginAction(request.Action,request.Input);
    }
}
