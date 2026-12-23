using Avalonia.Controls;
using OpenRevelare.Gui.Models;
using OpenRevelare.Gui.ViewModels;

namespace OpenRevelare.Gui.Views;

internal sealed record FrameSyncChoice(FrameEditGroups Groups, bool SelectedOnly);

internal sealed class FrameSyncDialog : Window
{
    public FrameSyncDialog(MainViewModel vm)
    {
        Title = Loc.T("同步本帧…");
        Width = 445;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var body = new StackPanel { Spacing = 5 };
        body.Children.Add(new TextBlock { Text = vm.BroadcastSourceText });
        int count = vm.Frames.Count(f => f != vm.CurrentFrame && f.IsSelected);
        var selected = new Button { Content = Loc.F($"同步到勾选的 {count} 帧") };
        var roll = new Button { Content = Loc.F($"同步到其余 {vm.Frames.Count - 1} 帧") };
        var cancel = new Button { Content = Loc.T("取消"), IsCancel = true };
        var groups = FrameEditGroups.None;
        void Add(string label, FrameEditGroups group, bool initial = false, bool enabled = true)
        {
            var check = new CheckBox { Content = label, IsChecked = initial, IsEnabled = enabled };
            if (initial) groups |= group;
            check.IsCheckedChanged += (_, _) =>
            {
                groups = check.IsChecked == true ? groups | group : groups & ~group;
                selected.IsEnabled = count > 0 && groups != FrameEditGroups.None;
                roll.IsEnabled = groups != FrameEditGroups.None;
            };
            body.Children.Add(check);
        }
        Add(Loc.T("水平翻转"), FrameEditGroups.Horizontal, true);
        Add(Loc.T("竖直翻转"), FrameEditGroups.Vertical, true);
        Add(Loc.T("旋转与拉直"), FrameEditGroups.Rotation);
        Add(Loc.T("裁切"), FrameEditGroups.Crop, enabled: vm.CurrentCrop is not null);
        Add(Loc.T("底片校准（按色彩同步项）"), FrameEditGroups.Calibration);
        Add(Loc.T("成片调整（按色彩同步项）"), FrameEditGroups.Scene, enabled: vm.CanApplySceneToRoll);
        var range = new ComboBox
        {
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            ItemsSource = new[] { Loc.T("不同步区域显影"), Loc.T("只同步方法与影调（保留各帧测量值）"),
                Loc.T("按每帧画面重新显影"), Loc.T("复制显影结果、分析框和中性色位置") },
            SelectedIndex = 0, IsEnabled = vm.HasRangeDevelopment && !vm.UseNeutralNegative
        };
        range.SelectionChanged += (_, _) =>
        {
            groups &= ~(FrameEditGroups.RangeStyle | FrameEditGroups.RangeRefit | FrameEditGroups.Range);
            groups |= range.SelectedIndex switch
            {
                1 => FrameEditGroups.RangeStyle, 2 => FrameEditGroups.RangeRefit,
                3 => FrameEditGroups.Range, _ => FrameEditGroups.None
            };
            selected.IsEnabled = count > 0 && groups != FrameEditGroups.None;
            roll.IsEnabled = groups != FrameEditGroups.None;
        };
        body.Children.Add(range);
        selected.IsEnabled = count > 0;
        selected.Click += (_, _) => Close(new FrameSyncChoice(groups, true));
        roll.Click += (_, _) => Close(new FrameSyncChoice(groups, false));
        cancel.Click += (_, _) => Close(null);
        Content = DialogLayout.Compose(body, DialogLayout.Actions(cancel, selected, roll));
    }
}
