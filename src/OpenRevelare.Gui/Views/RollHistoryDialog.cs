using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using OpenRevelare.Gui.Services;

namespace OpenRevelare.Gui.Views;

internal sealed class RollHistoryDialog : Window
{
    private readonly ComboBox _type = new() { Name = "HistoryType", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ListBox _values = new() { Name = "HistoryList", Height = 226 };
    private readonly TextBox _name = new() { Name = "HistoryValue" };
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _delete = new() { Name = "DeleteHistory", Content = Loc.T("删除") };
    private RollField Field => (RollField)_type.SelectedIndex;
    private string? Selected => _values.SelectedItem as string;
    internal event Action<RollField,string?,string?>? Changed;

    internal RollHistoryDialog()
    {
        Title = Loc.T("卷信息管理");
        Width = 620; Height = 452; MinWidth = 500; MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _type.ItemsSource = new[] { Loc.T("相机"), Loc.T("胶卷"), Loc.T("冲洗店") };
        _type.SelectedIndex = 0;
        var create = new Button { Name = "NewHistory", Content = Loc.T("新增") };
        var save = new Button { Name = "SaveHistory", Content = Loc.T("保存"), Classes = { "primary" } };
        var close = new Button { Content = Loc.T("关闭"), IsCancel = true };
        var left = new StackPanel { Spacing = 8, Children = { _type, _values } };
        var right = new StackPanel { Spacing = 10, Children =
        {
            new TextBlock { Text = Loc.T("名称") }, _name,
            new WrapPanel { Children = { create, _delete, save } }, _message
        }};
        create.Margin = _delete.Margin = new Thickness(0,0,8,0);
        Grid.SetColumn(right, 2);
        Content = DialogLayout.Compose(new StackPanel { Spacing = 12, Children =
        {
            new TextBlock { Text = Title, Classes = { "dialogTitle" } },
            new Grid { ColumnDefinitions = new ColumnDefinitions("*,20,*"), Children = { left, right } },
            new TextBlock { Text = Loc.T("修改立即更新下拉选项，不会批量改写已有胶卷。当前卷的修改需另行保存。"),
                TextWrapping = TextWrapping.Wrap }
        }}, DialogLayout.Actions(close));
        close.Click += (_, _) => Close();
        _type.SelectionChanged += (_, _) => Refresh();
        _values.SelectionChanged += (_, _) => Populate();
        create.Click += (_, _) => { _values.SelectedIndex = -1; Populate(); _name.Focus(); };
        save.Click += (_, _) =>
        {
            string value = _name.Text?.Trim() ?? "";
            if (value.Length == 0) { _message.Text = Loc.T("请输入名称"); return; }
            if (RollHistory.Choices(Field).Any(x => x != Selected && StringComparer.OrdinalIgnoreCase.Equals(x,value)))
            { _message.Text = Loc.T("此名称已存在"); return; }
            Commit(value);
        };
        _delete.Click += async (_, _) =>
        {
            if (Selected is not { } item) return;
            bool yes = false;
            await new InfoDialog(Loc.T("从下拉选项删除"), item)
                .WithAction(Loc.T("删除"), Loc.T("取消"), () => yes = true, isDefault: false).ShowDialog(this);
            if (yes && Selected == item) Commit(null);
        };
        Refresh();
    }

    private void Refresh(string? selected = null)
    {
        var choices = RollHistory.Choices(Field);
        _values.ItemsSource = choices;
        _values.SelectedIndex = selected != null ? choices.IndexOf(selected) : choices.Count > 0 ? 0 : -1;
        Populate();
    }

    private void Populate()
    {
        _delete.IsEnabled = Selected != null;
        _name.Text = Selected ?? "";
        _message.Text = "";
    }

    private void Commit(string? value)
    {
        var old = Selected;
        if (!RollHistory.SaveChange(Field, old, value)) { _message.Text = Loc.T("卷信息保存失败"); return; }
        Changed?.Invoke(Field,old,value);
        Refresh(value);
        _message.Text = value == null ? Loc.T("已删除") : Loc.T("已保存");
    }
}
