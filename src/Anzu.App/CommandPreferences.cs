using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Anzu.App;

internal partial class PreferencesWindow
{
    private void CommandPage()
    {
        var plugins=Extensions;
        if (plugins.Commands.Count==0)
        {
            PageBody.Children.Add(Note("命令组件暂不可用，请重新安装 Anzu。"));
            return;
        }
        const string tip="点击关键词即可修改。终端会在当前资源管理器文件夹打开。";
        var status=Note(tip);
        status.Margin=new Thickness(2,9,0,0);
        AutomationProperties.SetLiveSetting(status,AutomationLiveSetting.Polite);
        var entries=new List<UIElement>();
        foreach (var (id,slot) in plugins.Commands)
        {
            var alias=new TextBox
            {
                Width=96, Height=27, Margin=new Thickness(13,0,12,0),
                VerticalContentAlignment=VerticalAlignment.Center, VerticalAlignment=VerticalAlignment.Center,
                TextAlignment=TextAlignment.Center, BorderThickness=new Thickness(0),
                Text=slot.Keyword, FontFamily=new FontFamily("Consolas"), FontWeight=FontWeights.SemiBold,
                CharacterCasing=CharacterCasing.Lower, ToolTip="按 Enter 保存关键词"
            };
            AutomationProperties.SetName(alias,slot.Name+"关键词");
            alias.SetResourceReference(BackgroundProperty,"PrefsControlBrush");
            alias.SetResourceReference(ForegroundProperty,"LinkCaretBrush");
            alias.SetResourceReference(TextBox.CaretBrushProperty,"LinkCaretBrush");
            void Commit()
            {
                string previous=plugins.Commands[id].Keyword;
                if (alias.Text==previous) return;
                var problem=plugins.RenameCommand(id,alias.Text);
                alias.Text=plugins.Commands[id].Keyword;
                status.Text=problem??tip;
                if (problem==null && previous!=alias.Text) model.Changed();
            }
            alias.LostKeyboardFocus+=(_,_)=>Commit();
            alias.PreviewKeyDown+=(_,e)=>
            {
                if (e.Key!=Key.Enter) return;
                e.Handled=true;
                Commit();
                alias.SelectAll();
            };
            var toggle=Toggle(slot.Name,plugins.Registry.IsEnabled(slot),(_,enabled)=>
            {
                plugins.SetEnabled(plugins.Commands[id],enabled);
                model.Changed();
            });
            toggle.Margin=new Thickness(12,0,0,0);
            var row=new DockPanel { Height=40,Margin=new Thickness(13,0,15,0) };
            DockPanel.SetDock(toggle,Dock.Right);
            row.Children.Add(toggle);
            var icon=LabelText(id switch
            {
                "touch"=>"\uE8A5","shutdown"=>"\uE7E8","reboot"=>"\uE777",
                "cmda" or "psha"=>"\uEA18",_=>"\uE756"
            },18);
            icon.FontFamily=new FontFamily("Segoe MDL2 Assets");
            icon.Width=21;
            icon.SetResourceReference(ForegroundProperty,id is "shutdown" or "reboot" ? "TextBrush" : "LinkCaretBrush");
            row.Children.Add(icon);
            row.Children.Add(alias);
            var detail=Note(id switch
            {
                "touch"=>"当前文件夹","shutdown" or "reboot"=>"执行前确认",_=>""
            });
            detail.Margin=new Thickness(0);
            DockPanel.SetDock(detail,Dock.Right);
            row.Children.Add(detail);
            row.Children.Add(LabelText(slot.Name));
            entries.Add(row);
        }
        Group(entries.ToArray());
        PageBody.Children.Add(status);
    }
}
