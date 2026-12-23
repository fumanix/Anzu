using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Anzu.App;

internal partial class PreferencesWindow
{
    private static TextBlock CommandNote(string text)
    {
        var note = LabelText(text, 13);
        note.SetResourceReference(ForegroundProperty, "PrefsMutedBrush");
        return note;
    }

    private void CommandPage()
    {
        if (Extensions.Commands.Count == 0)
        {
            PageBody.Children.Add(Note("命令组件暂不可用，请重新安装 Anzu。"));
            return;
        }
        var children = PageBody.Children;
        var header = new DockPanel { Height = 19, Margin = new Thickness(19, 0, 19, 10) };
        var enabled = CommandNote("启用");
        enabled.Width = 36;
        enabled.TextAlignment = TextAlignment.Center;
        DockPanel.SetDock(enabled, Dock.Right);
        header.Children.Add(enabled);
        var keyword = CommandNote("关键词");
        keyword.Width = 108;
        keyword.Margin = new Thickness(0, 0, 28, 0);
        keyword.TextAlignment = TextAlignment.Center;
        DockPanel.SetDock(keyword, Dock.Right);
        header.Children.Add(keyword);
        header.Children.Add(CommandNote("操作"));
        children.Add(header);

        var status = CommandNote(CommandTip);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        var terminals = new List<UIElement>();
        var others = new List<UIElement>();
        foreach (var id in Extensions.Commands.Keys)
        {
            var group = id is "cmd" or "cmda" or "psh" or "psha" ? terminals : others;
            group.Add(CommandRow(id, status));
        }
        if (terminals.Count > 0) Group(terminals.ToArray());
        if (terminals.Count > 0 && others.Count > 0) children.Add(new Border { Height = 14 });
        if (others.Count > 0) Group(others.ToArray());

        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0), Height = 30 };
        var link = LinkButton("预览命令效果", CommandPreview);
        DockPanel.SetDock(link, Dock.Right);
        footer.Children.Add(link);
        var info = CommandNote("\uE946");
        info.FontFamily = new FontFamily("Segoe MDL2 Assets");
        info.FontSize = 14;
        info.Margin = new Thickness(1, 0, 8, 0);
        footer.Children.Add(info);
        footer.Children.Add(status);
        children.Add(footer);
    }

    private void CommandPreview()
    {
        PageBody.Children.Clear();
        Scroll.ScrollToTop();
        Heading("命令预览", RenderPage);
        var examples = new WrapPanel { Margin = new Thickness(0, 0, 0, 16) };
        PageBody.Children.Add(examples);
        var body = new StackPanel();
        var frame = new Border
        {
            Child = body, CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 0, 16), Padding = new Thickness(0, 0, 0, 6)
        };
        frame.SetResourceReference(BackgroundProperty, "SurfaceBrush");
        frame.SetResourceReference(Border.BorderBrushProperty, "PrefsBorderBrush");
        PageBody.Children.Add(frame);
        PageBody.Children.Add(Note("选择关键词查看下拉结果。预览不会执行命令。"));
        var plugins = Extensions;
        Button? selected = null;
        foreach (var slot in plugins.Commands.Values)
        {
            var button = new Button { Content = slot.Keyword, Margin = new Thickness(0, 0, 7, 6),
                FontFamily = new FontFamily("Consolas"), IsEnabled = plugins.Registry.IsEnabled(slot) };
            examples.Children.Add(button);
            button.Click += async (_, _) =>
            {
                selected?.ClearValue(BackgroundProperty);
                selected?.ClearValue(ForegroundProperty);
                selected = button;
                button.SetResourceReference(BackgroundProperty, "PrefsTileBrush");
                button.SetResourceReference(ForegroundProperty, "LinkCaretBrush");
                body.Children.Clear();
                var header = new DockPanel { Height = 64, Margin = new Thickness(15, 0, 15, 0) };
                header.Children.Add(new Image { Source = Icon, Width = 36, Height = 36, Margin = new Thickness(0,0,12,0) });
                header.Children.Add(LabelText(slot.Example, 29));
                body.Children.Add(header);
                var line = new Border { Height = 1, Margin = new Thickness(0,0,0,6) };
                line.SetResourceReference(BackgroundProperty, "SeparatorBrush");
                body.Children.Add(line);
                // Only query built-in commands. No actions or execution handlers are attached to these results.
                var result = await plugins.QueryAsync(slot, slot.Example[slot.Keyword.Length..].Trim(), default);
                if (selected != button) return;
                if (result.Items.Count == 0)
                {
                    var message = Note(result.Message ?? "暂无结果");
                    message.Margin = new Thickness(16, 8, 16, 8);
                    body.Children.Add(message);
                }
                for (int i = 0; i < result.Items.Count; i++)
                {
                    var item = result.Items[i];
                    var row = new DockPanel { Height = 52, Margin = new Thickness(10,0,13,0) };
                    var tile = new Border { Child = row, Margin = new Thickness(6,0,6,0), CornerRadius = new CornerRadius(7) };
                    if (i == 0) tile.SetResourceReference(BackgroundProperty, "AccentBrush");
                    row.Children.Add(new Image { Source = CommandArt.Get(item.Id), Width = 33, Height = 33, Margin = new Thickness(0,0,12,0) });
                    var hint = LabelText(i == 0 ? "Enter" : $"Alt+{i+1}", 13);
                    hint.Margin = new Thickness(8,0,0,0);
                    DockPanel.SetDock(hint, Dock.Right);
                    row.Children.Add(hint);
                    var title = LabelText(item.Title, 16);
                    title.FontWeight = FontWeights.SemiBold;
                    var detail = LabelText(item.Detail, 12.5);
                    foreach (var text in new[] { title, detail, hint })
                    {
                        text.TextWrapping = TextWrapping.NoWrap;
                        text.TextTrimming = TextTrimming.CharacterEllipsis;
                        text.SetResourceReference(ForegroundProperty, i == 0 ? "SelectedTextBrush" : text == title ? "TextBrush" : "MutedBrush");
                    }
                    row.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, detail } });
                    body.Children.Add(tile);
                }
            };
            if (selected == null && button.IsEnabled) button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        if (selected == null) body.Children.Add(Note("请先启用一条命令。"));
    }

    private const string CommandTip = "点击关键词可修改，按 Enter 保存。";

    private DockPanel CommandRow(string id, TextBlock status)
    {
        var plugins = Extensions;
        var slot = plugins.Commands[id];
        var enabled = plugins.Registry.IsEnabled(slot);
        var name = id == "reboot" ? "重启计算机" : slot.Name;
        var row = new DockPanel { Height = 56 };
        var label = new DockPanel { Opacity = enabled ? 1 : .5 };
        label.Children.Add(new Image
        {
            Source = CommandArt.Get(id), Width = 28, Height = 28, Margin = new Thickness(0, 0, 18, 0)
        });

        var toggle = Toggle(name, enabled, (_, on) =>
        {
            plugins.SetEnabled(plugins.Commands[id], on);
            label.Opacity = on ? 1 : .5;
            model.Changed();
        });
        toggle.Margin = new Thickness(28, 0, 0, 0);
        DockPanel.SetDock(toggle, Dock.Right);
        row.Children.Add(toggle);
        var field = CommandKeyword(id, status);
        DockPanel.SetDock(field, Dock.Right);
        row.Children.Add(field);
        var detail = CommandNote(id switch
        {
            "touch" => "当前文件夹", "shutdown" or "reboot" => "执行前确认", _ => ""
        });
        detail.Margin = new Thickness(0, 0, 34, 0);
        DockPanel.SetDock(detail, Dock.Right);
        label.Children.Add(detail);
        label.Children.Add(LabelText(name, 15));
        row.Children.Add(label);
        return row;
    }

    private Border CommandKeyword(string id, TextBlock status)
    {
        var plugins = Extensions;
        var slot = plugins.Commands[id];
        var alias = new TextBox
        {
            VerticalContentAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center,
            BorderThickness = new Thickness(0), Background = Brushes.Transparent,
            Text = slot.Keyword, FontFamily = new FontFamily("Consolas"), FontSize = 14.5,
            CharacterCasing = CharacterCasing.Lower, ToolTip = "按 Enter 保存关键词"
        };
        AutomationProperties.SetName(alias, slot.Name + "关键词");
        alias.SetResourceReference(ForegroundProperty, "TextBrush");
        alias.SetResourceReference(TextBox.CaretBrushProperty, "LinkCaretBrush");
        var field = new Border
        {
            Child = alias, Width = 108, Height = 30, CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center
        };
        field.SetResourceReference(BackgroundProperty, "PrefsTintBrush");
        void Outline()
        {
            if (alias.IsKeyboardFocused || field.IsMouseOver)
                field.SetResourceReference(Border.BorderBrushProperty, alias.IsKeyboardFocused ? "LinkCaretBrush" : "PrefsBorderBrush");
            else field.ClearValue(Border.BorderBrushProperty);
        }
        void Commit()
        {
            string previous = plugins.Commands[id].Keyword;
            if (alias.Text == previous) return;
            var problem = plugins.RenameCommand(id, alias.Text);
            alias.Text = plugins.Commands[id].Keyword;
            status.Text = problem ?? CommandTip;
            if (problem == null && previous != alias.Text) model.Changed();
        }
        field.MouseEnter += (_, _) => Outline();
        field.MouseLeave += (_, _) => Outline();
        alias.GotKeyboardFocus += (_, _) => Outline();
        alias.LostKeyboardFocus += (_, _) => { Outline(); Commit(); };
        alias.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            Commit();
            alias.SelectAll();
        };
        return field;
    }
}
