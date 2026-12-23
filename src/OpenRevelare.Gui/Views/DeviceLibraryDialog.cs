using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using OpenRevelare.Core;
using OpenRevelare.Gui.Models;
using OpenRevelare.Gui.Services;

namespace OpenRevelare.Gui.Views;

internal sealed class DeviceLibraryDialog : Window
{
    private readonly ComboBox _type = new() { Name = "DeviceType", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ListBox _list = new() { Name = "DeviceList", MinHeight = 170 };
    private readonly TextBox _make = new() { Name = "DeviceMake" };
    private readonly TextBox _model = new() { Name = "DeviceModel" };
    private readonly TextBox _serial = new() { Name = "DeviceSerial" };
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _delete = new() { Name = "DeleteDevice", Content = Loc.T("删除") };
    private readonly Button _save = new() { Name = "SaveDevice", Content = Loc.T("保存"), Classes = { "primary" } };
    private bool Lens => _type.SelectedIndex == 1;
    private List<CaptureDevice> Devices => Lens ? Settings.Current.FilmLenses : Settings.Current.FilmCameras;
    private CaptureDevice? Current
    {
        get
        {
            int index = _list.SelectedIndex;
            return index >= 0 && index < Devices.Count ? Devices[index] : null;
        }
    }
    internal event Action<bool, CaptureDevice?, CaptureDevice>? Changed;

    public DeviceLibraryDialog()
    {
        Title = Loc.T("器材管理");
        Width = 650;
        MinWidth = 500;
        Height = 448;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _type.ItemsSource = new[] { Loc.T("胶片机身"), Loc.T("胶片镜头") };
        _type.SelectedIndex = 0;
        var create = new Button { Name = "NewDevice", Content = Loc.T("新增") };
        var done = new Button { Content = Loc.T("关闭"), IsCancel = true };
        var left = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        left.Children.Add(_type);
        _list.Margin = new Thickness(0,8,0,0);
        _list.MaxHeight = 238;
        Grid.SetRow(_list,1);
        left.Children.Add(_list);
        var right = new StackPanel { Spacing = 6, Children =
        {
            new TextBlock { Text = Loc.T("品牌") }, _make,
            new TextBlock { Text = Loc.T("型号") }, _model,
            new TextBlock { Text = Loc.T("序列号（可选）") }, _serial,
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0,8,0,0),
                Children = { create, _delete, _save } }, _message
        }};
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,20,*") };
        grid.Children.Add(left);
        Grid.SetColumn(right,2);
        grid.Children.Add(right);
        Content = DialogLayout.Compose(new StackPanel { Spacing = 14, Children =
        {
            new TextBlock { Text = Title, Classes = { "dialogTitle" } }, grid,
            new TextBlock { Text = Loc.T("保存或删除立即生效，同时更新本次导出中匹配的器材。已导出的文件不变。"), TextWrapping = TextWrapping.Wrap }
        }}, DialogLayout.Actions(done));
        done.Click += (_,_) => Close();
        _type.SelectionChanged += (_,_) => Refresh();
        _list.SelectionChanged += (_,_) => Populate();
        create.Click += (_,_) => { _list.SelectedIndex = -1; Populate(); _make.Focus(); };
        _save.Click += (_,_) => Commit(new CaptureDevice { Make = _make.Text?.Trim() ?? "",
            Model = _model.Text?.Trim() ?? "", SerialNumber = _serial.Text?.Trim() ?? "" });
        _delete.Click += ConfirmDelete;
        Refresh();
    }

    private void Refresh(CaptureDevice? selected = null)
    {
        _list.ItemsSource = Devices.Select(d => d.Label).ToArray();
        _list.SelectedIndex = selected is null ? (Devices.Count > 0 ? 0 : -1) : Devices.IndexOf(selected);
        Populate();
    }

    private void Populate()
    {
        var value = Current;
        _make.Text = value?.Make ?? "";
        _model.Text = value?.Model ?? "";
        _serial.Text = value?.SerialNumber ?? "";
        _message.Text = value is null ? Loc.T("填写新器材后点保存") : "";
        _delete.IsEnabled = value != null;
    }

    private async void ConfirmDelete(object? sender, RoutedEventArgs e)
    {
        if (Current is not { } selected) return;
        bool confirmed = false;
        await new InfoDialog(Loc.T("删除器材"), selected.Label + "\n" + Loc.T("同时清除本次导出中引用该器材的字段。"))
            .WithAction(Loc.T("删除"), Loc.T("取消"), () => confirmed = true, isDefault: false).ShowDialog(this);
        if (confirmed && selected == Current) Commit(null);
    }

    private void Commit(CaptureDevice? device)
    {
        var previous = Current;
        if (device is { IsEmpty: true }) { _message.Text = Loc.T("请填写品牌或型号。"); return; }
        var updated = Devices.ToList();
        if (previous != null) updated.RemoveAt(_list.SelectedIndex);
        if (device != null)
        {
            int count = updated.Count;
            CaptureDeviceLibrary.Remember(updated, device);
            if (updated.Count == count) { _message.Text = Loc.T("已有相同器材，请检查名称和序列号。"); return; }
        }
        var old = Devices;
        void Replace(List<CaptureDevice> list)
        {
            if (Lens) Settings.Current.FilmLenses = list;
            else Settings.Current.FilmCameras = list;
        }
        Replace(updated);
        if (!Settings.TrySave()) { Replace(old); _message.Text = Loc.T("器材库保存失败"); return; }
        Changed?.Invoke(Lens, previous, device ?? new());
        Refresh(device);
        _message.Text = device == null ? Loc.T("已删除") : Loc.T("已保存");
    }
}
