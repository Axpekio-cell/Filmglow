using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using OpenRevelare.Core;
using Avalonia.Interactivity;
using OpenRevelare.Gui.Services;

namespace OpenRevelare.Gui.Views;

public partial class MainWindow
{
    private void OnDrawAnalysisRegion(object? sender, RoutedEventArgs e) => ToggleSampling(sender,
        SampleMode.AnalysisRegion, Vm?.IsPositiveFilm == true
            ? Loc.T("拖框覆盖反转片成像区，避开片边与邻幅。松开后可检查 RAW 曝光。")
            : Loc.T("拖框覆盖要显影的画面，松开即更新。避开片边和相邻画格，Esc 取消。"), useNegative: Vm?.IsNegativeFilm == true);

    private void OnDrawNeutralNegative(object? sender, RoutedEventArgs e) => ToggleSampling(sender,
        SampleMode.NeutralNegative, Loc.T("拖框覆盖成像区，松开后计算中性参考。避开片边和邻幅，Esc 取消。"), useNegative: true);

    private void OnPickRangeNeutral(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { CanEditNegativeChannels: true, AutomaticRangeNeutral: false, HasAnalysisRegion: true }) return;
        if (ViewNegBtn.IsChecked == true) ToggleNegative();
        ToggleSampling(sender, SampleMode.RangeNeutral,
            Loc.T("在正片上拖框选取有细节的灰卡、灰墙或白纸，松开即使用这块中性色。Esc 取消。"), useNegative: false);
    }

    private void OnDetectAnalysisRegion(object? sender, RoutedEventArgs e)
    {
        if (_mode != SampleMode.None) ExitMode();
        Vm?.DetectAndDevelopAnalysisRegion();
    }

    private void OnAutoDevelopAnalysisRegion(object? sender, RoutedEventArgs e)
    {
        if (_mode != SampleMode.None) ExitMode();
        Vm?.AutoDevelopAnalysisRegion();
    }

    private void OnResetRangeDevelopment(object? sender, RoutedEventArgs e) => Vm?.ResetRangeDevelopment();

    private void OnClearAnalysisRegion(object? sender, RoutedEventArgs e)
    {
        if (_mode == SampleMode.AnalysisRegion) ExitMode();
        Vm?.ClearAnalysisRegion();
    }

    private void UpdateAnalysisRegionOverlay()
    {
        AnalysisRegionOverlay.Children.Clear();
        if (Vm is { ShowAnalysisRegion: true } vm &&
            vm.DisplayedAnalysisCorners is { } q && LetterboxRect() is { } box)
        {
            AddEdge(q.A, q.B, box);
            AddEdge(q.B, q.C, box);
            AddEdge(q.C, q.D, box);
            AddEdge(q.D, q.A, box);
        }
        QueueWindowsPresentation();
    }

    private void AddEdge(ExposurePoint start, ExposurePoint end, Rect image)
    {
        // Clip each original edge so a crop cannot create a spurious edge on the picture border.
        double first = 0, last = 1;
        double dx = end.X - start.X, dy = end.Y - start.Y;
        bool ClipAxis(double origin, double delta)
        {
            if (delta == 0) return origin >= 0 && origin <= 1;
            double a = -origin / delta, b = (1 - origin) / delta;
            first = Math.Max(first, Math.Min(a, b));
            last = Math.Min(last, Math.Max(a, b));
            return first < last;
        }
        if (!ClipAxis(start.X, dx) || !ClipAxis(start.Y, dy) || first >= last) return;
        Point At(double t) => new(image.X + (start.X + dx * t) * image.Width,
            image.Y + (start.Y + dy * t) * image.Height);
        AnalysisRegionOverlay.Children.Add(new Line
        {
            StartPoint = At(first), EndPoint = At(last),
            Stroke = PreviewOverlayStyle.AnalysisBrush, StrokeThickness = 2 / _zoom,
        });
    }
}
