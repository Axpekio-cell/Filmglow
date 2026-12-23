using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using OpenRevelare.Gui.Services;

namespace OpenRevelare.Gui.Views;

public sealed partial class PreferencesDialog
{
    private readonly Dictionary<string, string> _editingKeys = new(Settings.Current.EditingKeys ?? new());

    private Control BuildShortcutPage()
    {
        var search = new TextBox { Name = "ShortcutSearch", Watermark = Loc.T("搜索功能或按键") };
        var reset = new Button { Content = Loc.T("全部恢复默认") };
        var tools = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(reset, 1);
        search.Margin = new Thickness(0, 0, 8, 0);
        tools.Children.Add(search);
        tools.Children.Add(reset);
        var empty = Description(Loc.T("没有匹配的快捷键"));
        var sections = new List<Control> { tools, empty };
        var groups = new List<(Border Card, StackPanel Rows)>();
        var controls = new Dictionary<EditingShortcut, (Control Row, Button Record, Button Restore, TextBlock Error)>();
        EditingShortcut? recording = null;

        void Refresh()
        {
            string query = search.Text?.Trim() ?? "";
            foreach (var (action, row) in controls)
            {
                string value = EditingShortcuts.Binding(action, _editingKeys);
                string display = EditingShortcuts.Display(value);
                bool active = recording == action;
                row.Record.Content = active ? Loc.T("请按快捷键…") : display;
                row.Record.Classes.Set("primary", active);
                row.Restore.IsEnabled = value != EditingShortcuts.Chord(action.Key, action.Mods);
                row.Error.IsVisible = active && !string.IsNullOrEmpty(row.Error.Text);
                string terms = $"{Loc.T(action.Label)} {Loc.T(EditingShortcuts.Group(action.Id))} {display}";
                if (action.Id is EditCommand.RotateLeft or EditCommand.RotateRight) terms += " 旋转 rotate";
                if (action.Id is EditCommand.FlipH or EditCommand.FlipV) terms += " 镜像 翻转 垂直 mirror flip";
                row.Row.IsVisible = terms.Contains(query, StringComparison.OrdinalIgnoreCase);
            }
            foreach (var group in groups) group.Card.IsVisible = group.Rows.Children.Any(c => c.IsVisible);
            empty.IsVisible = !groups.Any(g => g.Card.IsVisible);
        }

        foreach (var group in EditingShortcuts.Commands.OrderBy(c =>
                     EditingShortcuts.Group(c.Id) == "旋转与镜像" ? 0 : 1).GroupBy(c => EditingShortcuts.Group(c.Id)))
        {
            var rows = new StackPanel { Spacing = 6 };
            var card = PreferenceCard(Loc.T(group.Key), rows);
            sections.Add(card);
            groups.Add((card, rows));
            foreach (var action in group)
            {
                string label = Loc.T(action.Label);
                var button = new Button { Name = $"Record{action.Id}", HorizontalAlignment = HorizontalAlignment.Stretch };
                AutomationProperties.SetName(button, label);
                var restore = new Button { Content = "↺", Name = $"Restore{action.Id}", Margin = new Thickness(6, 0, 0, 0) };
                var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Classes = { "dialogNote" } };
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto") };
                row.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
                Grid.SetColumn(button, 1);
                Grid.SetColumn(restore, 2);
                Grid.SetRow(error, 1);
                Grid.SetColumnSpan(error, 3);
                row.Children.Add(button);
                row.Children.Add(restore);
                row.Children.Add(error);
                rows.Children.Add(row);
                controls[action] = (row, button, restore, error);
                string defaultChord = EditingShortcuts.Chord(action.Key, action.Mods);
                string resetLabel = Loc.T("恢复默认") + " · " + EditingShortcuts.Display(defaultChord);
                ToolTip.SetTip(restore, resetLabel);
                AutomationProperties.SetName(restore, label + " · " + resetLabel);
                void Record(string message = "")
                {
                    recording = action;
                    error.Text = message;
                    Refresh();
                    button.Focus();
                }
                void Assign(Key key, KeyModifiers modifiers)
                {
                    var other = EditingShortcuts.Find(key, modifiers, _editingKeys);
                    if (other is not null && other != action)
                    {
                        Record(Loc.F($"此组合已用于「{Loc.T(other.Label)}」。"));
                        return;
                    }
                    string chord = EditingShortcuts.Chord(key, modifiers);
                    if (chord == defaultChord) _editingKeys.Remove(action.Id.ToString());
                    else _editingKeys[action.Id.ToString()] = chord;
                    recording = null;
                    Refresh();
                }
                restore.Click += (_, _) => Assign(action.Key, action.Mods);
                button.Click += (_, _) => Record();
                button.LostFocus += (_, _) =>
                {
                    if (recording == action) { recording = null; Refresh(); }
                };
                button.AddHandler(InputElement.KeyDownEvent, (_, e) =>
                {
                    if (recording != action || e.Key == Key.Tab) return;
                    e.Handled = true;
                    if (e.Key is Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl or
                        Key.LWin or Key.RWin or Key.LeftAlt or Key.RightAlt) return;
                    if (e.Key == Key.Escape) { recording = null; Refresh(); return; }
                    if (e.Key is Key.Back or Key.Delete) { Assign(Key.None, KeyModifiers.None); return; }
                    if (!EditingShortcuts.CanRecord(e.Key, e.KeyModifiers))
                    { Record(Loc.T("此按键已保留或不支持，请换一个组合。")); return; }
                    Assign(e.Key, e.KeyModifiers);
                }, RoutingStrategies.Tunnel);
            }
        }
        search.TextChanged += (_, _) => Refresh();
        reset.Click += (_, _) => { _editingKeys.Clear(); recording = null; Refresh(); };
        Refresh();
        return CategoryPage(Loc.T("快捷键"), Loc.T("点击组合后按键。Esc 取消录入，退格清除，保存后生效。"), sections.ToArray());
    }
}
