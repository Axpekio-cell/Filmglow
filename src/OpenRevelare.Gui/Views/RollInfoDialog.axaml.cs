using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using OpenRevelare.Gui.Models;
using OpenRevelare.Gui.Services;

namespace OpenRevelare.Gui.Views;

/// <summary>
/// Edit a roll's annotation — the fields burned onto its contact sheet's info bar, and the source
/// of its subtitle in the catalog.
///
/// Reachable from the 图库 card, so it works on a roll that is NOT open: the caller loads the
/// values out of that roll's .ncproj and writes them back. The same nine fields also live in the
/// 印样 dialog, where you edit them while looking at the sheet they label; this is the way in when
/// you are looking at the wall instead.
/// </summary>
public sealed class RollInfoDialog : Window
{
    private readonly RollNotes _initial;
    private readonly TextBox _number = new(), _date = new(), _place = new();
    private readonly TextBox _camera = new(), _film = new(), _lab = new();

    private readonly List<Action> _refreshMenus = new();

    private Control History(TextBox input, string name, Func<IEnumerable<string>> options)
    {
        input.Name = name;
        // Keep native IME composition entirely inside the TextBox. Only a deliberate
        // click opens history, never focus, pre-edit changes or TextInput.
        var arrow = new Button { Content = "⌄", Padding = new Thickness(9, 4), Name = name + "Menu",
            VerticalAlignment = VerticalAlignment.Stretch };
        void Refresh() { arrow.ContextMenu = null; arrow.IsEnabled = options().Any(); }
        Refresh();
        _refreshMenus.Add(Refresh);
        arrow.Click += (_, _) =>
        {
            if (arrow.ContextMenu is { } existing)
            {
                existing.Open(arrow);
                return;
            }
            var menu = new ContextMenu { Placement = PlacementMode.Bottom,
                MinWidth = input.Bounds.Width, HorizontalOffset = -input.Bounds.Width, MaxHeight = 300 };
            foreach (string choice in options())
            {
                var item = new MenuItem { Header = new TextBlock { Text = choice } };
                item.Click += (_, _) =>
                {
                    input.Text = choice;
                    input.Focus();
                    input.CaretIndex = choice.Length;
                };
                menu.Items.Add(item);
            }
            arrow.ContextMenu = menu;
            menu.Open(arrow);
        };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(arrow, 1);
        row.Children.Add(input);
        row.Children.Add(arrow);
        return row;
    }
    private readonly TextBox _note = new() { AcceptsReturn = true, Height = 66, TextWrapping = TextWrapping.Wrap };
    private readonly TextBox _format = new();

    public RollInfoDialog(string rollTitle, RollNotes initial)
    {
        _initial = initial.Clone();
        Title = Loc.T("卷信息");
        Width = 420;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _format.Text = initial.Format;

        _camera.Text = initial.CameraBody; _film.Text = initial.FilmStock;
        _number.Text = initial.RollNumber;
        _lab.Text = initial.DevLab;
        _date.Text = initial.DevDate; _place.Text = initial.Location;
        _note.Text = initial.RollNote;

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            RowDefinitions = new RowDefinitions(string.Join(",", new string[7].Select(_ => "Auto"))),
        };
        string[] labels = { Loc.T("画幅"), Loc.T("相机"), Loc.T("胶卷"), Loc.T("卷号"), Loc.T("冲洗店"), Loc.T("日期"), Loc.T("地点") };
        Control[] boxes = {
            History(_format, "RollFormat", () => ImportDialog.FormatPresets),
            History(_camera, "RollCamera", () => RollHistory.Choices(RollField.Camera)),
            History(_film, "RollFilm", () => RollHistory.Choices(RollField.Film)),
            _number,
            History(_lab, "RollLab", () => RollHistory.Choices(RollField.Lab)),
            _date, _place
        };
        for (int i = 0; i < labels.Length; i++)
        {
            var t = new TextBlock
            {
                Text = labels[i],
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 3, 12, 3),
            };
            Grid.SetRow(t, i); Grid.SetColumn(t, 0);
            boxes[i].Margin = new Thickness(0, 3);
            Grid.SetRow(boxes[i], i); Grid.SetColumn(boxes[i], 1);
            grid.Children.Add(t);
            grid.Children.Add(boxes[i]);
        }

        var ok = new Button { Content = Loc.T("保存"), IsDefault = true, Classes = { "primary" } };
        var cancel = new Button { Content = Loc.T("取消"), IsCancel = true };
        ok.Click += (_, _) => Close(Collect());
        cancel.Click += (_, _) => Close(null);

        var panel = new StackPanel { Spacing = 4 };
        var manage = new Button { Name = "ManageRollHistory", Content = Loc.T("卷信息管理") };
        manage.Click += async (_, _) =>
        {
            var manager = new RollHistoryDialog();
            manager.Changed += (field, old, value) =>
            {
                var box = field switch { RollField.Camera => _camera, RollField.Film => _film, _ => _lab };
                if (old != null && value != null && StringComparer.OrdinalIgnoreCase.Equals(old, box.Text?.Trim()))
                    box.Text = value;
                foreach (var refresh in _refreshMenus) refresh();
            };
            await manager.ShowDialog(this);
        };
        Grid.SetColumn(manage, 1);
        panel.Children.Add(new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children =
        {
            new TextBlock { Text = rollTitle, Classes = { "dialogTitle" }, TextTrimming = TextTrimming.CharacterEllipsis },
            manage
        }});
        panel.Children.Add(grid);
        panel.Children.Add(new TextBlock { Text = Loc.T("备注"), Margin = new Thickness(0, 8, 0, 3) });
        panel.Children.Add(_note);
        Content = DialogLayout.Compose(panel, DialogLayout.Actions(cancel, ok));

        Opened += (_, _) => { _camera.Focus(); };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(null); };
    }

    private RollNotes Collect() => MergeVisibleFields(_initial, new()
    {
        CameraBody = _camera.Text?.Trim() ?? "", FilmStock = _film.Text?.Trim() ?? "",
        RollNumber = _number.Text ?? "",
        DevLab = _lab.Text?.Trim() ?? "",
        DevDate = _date.Text ?? "", Location = _place.Text ?? "",
        RollNote = _note.Text ?? "",
        Format = _format.Text ?? "",
    });

    // A partial editor must not blank metadata entered from the contact-sheet editor (D13).
    internal static RollNotes MergeVisibleFields(RollNotes initial, RollNotes edited)
    {
        var result = initial.Clone();
        result.CameraBody = edited.CameraBody; result.FilmStock = edited.FilmStock;
        result.RollNumber = edited.RollNumber; result.DevLab = edited.DevLab;
        result.DevDate = edited.DevDate; result.Location = edited.Location;
        result.RollNote = edited.RollNote; result.Format = edited.Format;
        return result;
    }
}
