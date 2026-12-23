using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using OpenRevelare.Gui.Services;

namespace OpenRevelare.Gui.Views;

public partial class MainWindow
{
    private (int Mode, bool Rail, bool Bottom)? _workspaceLayout;
    private bool _bottomRail = Settings.Current.BottomFilmRail;

    private void OnRailPositionClick(object? sender, RoutedEventArgs e)
    {
        EndFrameDrag(commit: false);
        _bottomRail = !_bottomRail;
        if (!_bottomRail) _compactFilmRail = true;
        Settings.Current.BottomFilmRail = _bottomRail;
        Settings.Save();
        UpdateWorkspaceLayout();
    }

    private void RefreshRailLabel()
    {
        RailSideGlyph.IsVisible = _bottomRail;
        RailBottomGlyph.IsVisible = !_bottomRail;
        RailPositionMenu.Header = _bottomRail ? Loc.T("胶片栏移至左侧") : Loc.T("胶片栏移至底部");
        ToolTip.SetTip(RailPosition, RailPositionMenu.Header);
    }

    private void SetStripOrientation()
    {
        // The template may instantiate its panel only after the first roll opens.
        // Keep orientation on the owner so late and replacement panels inherit it.
        FilmStrip.Resources["FilmStripOrientation"] = _bottomRail ? Orientation.Horizontal : Orientation.Vertical;
        if (FilmStrip.Scroll is { } scroll) scroll.Offset = default;
        Dispatcher.UIThread.Post(() =>
        {
            if (FilmStrip.SelectedIndex >= 0) FilmStrip.ScrollIntoView(FilmStrip.SelectedIndex);
        }, DispatcherPriority.Loaded);
    }

    private void ScrollBottomStrip(object? sender, Avalonia.Input.PointerWheelEventArgs e)
    {
        if (!_bottomRail || FilmStrip.Scroll is not { } scroll || Math.Abs(e.Delta.X) >= Math.Abs(e.Delta.Y)) return;
        scroll.Offset = scroll.Offset.WithX(Math.Clamp(scroll.Offset.X - e.Delta.Y * 80,
            0, Math.Max(0, scroll.Extent.Width - scroll.Viewport.Width)));
        e.Handled = true;
    }
    private const double MinRailHeight = 98;

    private void FitRailHeight()
    {
        if (!_bottomRail || !FilmRail.IsVisible) return;
        double available = WorkspaceGrid.Bounds.Height;
        var row = WorkspaceGrid.RowDefinitions[2];
        double limit = available > 0 ? Math.Min(available * .48, available - 312) : 400;
        row.MaxHeight = Math.Max(MinRailHeight, limit);
        row.MinHeight = MinRailHeight;
        row.Height = new GridLength(Math.Clamp(Settings.Current.BottomRailHeight, MinRailHeight, row.MaxHeight));
    }

    private void SaveRailHeight()
    {
        if (!_bottomRail || !FilmRail.IsVisible) return;
        var row = WorkspaceGrid.RowDefinitions[2];
        Settings.Current.BottomRailHeight = Math.Clamp(row.Height.Value, MinRailHeight, row.MaxHeight);
        Settings.Save();
        if (FilmStrip.SelectedIndex >= 0) FilmStrip.ScrollIntoView(FilmStrip.SelectedIndex);
    }

    private void SizeRailContents()
    {
        bool compact = _bottomRail && FilmRail.Bounds.Height < 150;
        HeaderCommands.Columns = 2;
        BatchCommands.Columns = compact ? 2 : 1;
        RailHeader.Width = !_bottomRail ? double.NaN : 78;
        RailActions.Width = !_bottomRail ? double.NaN : compact ? 274 : 148;
        if (_bottomRail)
        {
            // Leave space for label, focus border and scrollbar below the 104:70 image.
            double width = Math.Max(80, Math.Floor((FilmRail.Bounds.Height - 45) * 104 / 70) + 8);
            FilmStrip.Resources["BottomCellWidth"] = width;
        }
    }

    private bool _compactFilmRail;
    private bool? _shortWorkspace;
    private bool _analysisBeforeShort = true;

    private void OnCompactFilmRailClick(object? sender, RoutedEventArgs e)
    {
        _compactFilmRail = CompactFilmRailButton.IsChecked == true;
        UpdateWorkspaceLayout();
    }

    // The bottom strip can leave a short inspector even in a tall window.
    private void FitInspector()
    {
        if (InspectorWorkspace.Bounds.Height <= 0) return;
        bool shortWindow = InspectorWorkspace.Bounds.Height < 440
            || (Bounds.Height > 0 ? Bounds.Height : Height) < 650;
        if (_shortWorkspace != shortWindow)
        {
            if (shortWindow) { _analysisBeforeShort = AnalysisExpander.IsExpanded; AnalysisExpander.IsExpanded = false; }
            else if (_shortWorkspace == true) AnalysisExpander.IsExpanded = _analysisBeforeShort;
            _shortWorkspace = shortWindow;
        }
    }

    private void UpdateWorkspaceLayout()
    {
        double width = Bounds.Width > 0 ? Bounds.Width : Width;
        int mode = width < 1000 ? 0 : width < 1240 ? 1 : 2;
        bool rail = !_bottomRail && (mode != 0 || _compactFilmRail);
        CompactFilmRailButton.IsVisible = !_bottomRail && mode == 0;
        CompactFilmRailButton.IsChecked = _compactFilmRail;
        FilmRail.IsVisible = (_bottomRail || rail) && Vm?.HasImage == true;
        FilmRailSplitter.IsVisible = rail;
        bool bottomVisible = _bottomRail && FilmRail.IsVisible;
        RailHeightSplitter.IsVisible = bottomVisible;
        if (_workspaceLayout == (mode, rail, _bottomRail))
        {
            if (bottomVisible) FitRailHeight();
            else if (WorkspaceGrid.RowDefinitions[2].MinHeight > 0)
                WorkspaceGrid.RowDefinitions[2] = new RowDefinition(0, GridUnitType.Pixel);
            return;
        }
        _workspaceLayout = (mode, rail, _bottomRail);
        NavigationBar.ColumnDefinitions = new ColumnDefinitions(mode == 0 ? "*,Auto" : mode == 1 && OperatingSystem.IsMacOS() ? "*,Auto,Auto" : "*,Auto,*");
        NavigationBar.RowDefinitions = new RowDefinitions(mode == 0 ? "Auto,Auto" : "Auto");
        Grid.SetRow(NavigationActions, mode == 0 ? 1 : 0);
        Grid.SetColumn(NavigationActions, mode == 0 ? 0 : 2);
        Grid.SetColumnSpan(NavigationActions, mode == 0 ? 2 : 1);
        WorkspaceGrid.ColumnDefinitions = new ColumnDefinitions(mode switch
        {
            2 when _bottomRail => "0,0,*,Auto,378",
            1 when _bottomRail => "0,0,*,Auto,340",
            2 => "140,Auto,*,Auto,378",
            1 => "120,Auto,*,Auto,340",
            _ when rail => "120,Auto,*,Auto,320",
            _ => "0,0,*,Auto,320",
        });
        WorkspaceGrid.RowDefinitions = new RowDefinitions("*,Auto,0");
        FitRailHeight();
        WorkspaceGrid.ColumnDefinitions[0].MinWidth = rail ? 120 : 0;
        WorkspaceGrid.ColumnDefinitions[0].MaxWidth = rail ? 220 : 0;
        WorkspaceGrid.ColumnDefinitions[2].MinWidth = mode == 0 ? 260 : 400;
        WorkspaceGrid.ColumnDefinitions[4].MinWidth = mode == 2 ? 360 : 320;
        WorkspaceGrid.ColumnDefinitions[4].MaxWidth = mode == 2 ? 520 : 400;
        Grid.SetRow(InspectorWorkspace, 0);
        Grid.SetColumn(InspectorWorkspace, 4);
        Grid.SetRowSpan(FilmRail, 1);
        Grid.SetRowSpan(FilmRailSplitter, 1);
        InspectorWorkspace.Margin = default;
        InspectorWorkspace.Height = double.NaN;
        PreviewWorkspace.Height = double.NaN;
        FilmRail.Margin = _bottomRail ? default : new Thickness(0,0,8,0);
        Grid.SetRow(FilmRail, _bottomRail ? 2 : 0);
        Grid.SetColumnSpan(FilmRail, _bottomRail ? 5 : 1);
        DockPanel.SetDock(RailHeader, _bottomRail ? Dock.Left : Dock.Top);
        DockPanel.SetDock(RailActions, _bottomRail ? Dock.Left : Dock.Top);
        SizeRailContents();
        RailActions.Classes.Set("bottomRail", _bottomRail);
        RailActions.Padding = new Thickness(7,4);
        RailActions.Margin = new Thickness(4);
        RefreshRailLabel();
        FilmStrip.Classes.Set("bottomRail", _bottomRail);
        ScrollViewer.SetHorizontalScrollBarVisibility(FilmStrip, _bottomRail ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(FilmStrip, _bottomRail ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto);
        DropLine.Width = _bottomRail ? 2 : double.NaN;
        DropLine.Height = _bottomRail ? double.NaN : 2;
        DropLine.HorizontalAlignment = _bottomRail ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        DropLine.VerticalAlignment = _bottomRail ? VerticalAlignment.Stretch : VerticalAlignment.Top;
        SetStripOrientation();
        PreviewWorkspace.VerticalAlignment = VerticalAlignment.Stretch;
        InspectorWorkspace.VerticalAlignment = VerticalAlignment.Stretch;
        FilmRail.VerticalAlignment = VerticalAlignment.Stretch;
        InspectorSplitter.IsVisible = mode != 0;
        WorkspaceScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        WorkspaceScroll.Offset = default;
    }
}
