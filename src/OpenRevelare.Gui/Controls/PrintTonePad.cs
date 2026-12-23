using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;

namespace OpenRevelare.Gui.Controls;

/// <summary>Two-axis finishing control: right increases contrast; up increases exposure.
/// SetCurrentValue preserves the two-way bindings to the same controls used by the sliders.</summary>
public sealed class PrintTonePad : Control
{
    public static readonly StyledProperty<double> ExposureValueProperty = AvaloniaProperty.Register<PrintTonePad, double>(
        nameof(ExposureValue), defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<double> ContrastValueProperty = AvaloniaProperty.Register<PrintTonePad, double>(
        nameof(ContrastValue), defaultBindingMode: BindingMode.TwoWay);
    public double ExposureValue { get => GetValue(ExposureValueProperty); set => SetValue(ExposureValueProperty, value); }
    public double ContrastValue { get => GetValue(ContrastValueProperty); set => SetValue(ContrastValueProperty, value); }
    public event EventHandler? InteractionStarted;
    public event EventHandler? InteractionEnded;
    private bool _dragging;
    private static readonly IPen ThumbPen = new Pen(Brushes.White, 2.5);
    private static readonly IPen GridPen = new Pen(new SolidColorBrush(Color.FromArgb(45, 255, 255, 255)), 1);
    private static readonly IPen FocusPen = new Pen(new SolidColorBrush(Color.FromRgb(114, 180, 211)), 1.5);
    private static readonly IBrush Backdrop = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = [new GradientStop(Color.FromRgb(158, 158, 158), 0),
            new GradientStop(Color.FromRgb(8, 8, 8), 1)],
    };
    private static readonly IBrush ThumbFill = new SolidColorBrush(Color.FromArgb(90, 0, 0, 0));

    static PrintTonePad() => AffectsRender<PrintTonePad>(ExposureValueProperty, ContrastValueProperty, IsFocusedProperty);
    public PrintTonePad() { Focusable = true; MinHeight = 150; Cursor = new Cursor(StandardCursorType.SizeAll); }
    private Rect Plot => new(10, 10, Math.Max(1, Bounds.Width - 20), Math.Max(1, Bounds.Height - 20));

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        Rect plot = Plot;
        using (context.PushClip(new RoundedRect(plot, 8)))
        {
            context.DrawRectangle(Backdrop, null, plot);
            context.DrawLine(GridPen, new Point(plot.Center.X, plot.Y), new Point(plot.Center.X, plot.Bottom));
            context.DrawLine(GridPen, new Point(plot.X, plot.Center.Y), new Point(plot.Right, plot.Center.Y));
        }
        double contrast = double.IsFinite(ContrastValue) ? Math.Clamp(ContrastValue, -1, 1) : 0;
        double exposure = double.IsFinite(ExposureValue) ? Math.Clamp(ExposureValue, -3, 3) : 0;
        Point thumb = new(plot.X + (contrast + 1) * plot.Width / 2,
            plot.Y + (3 - exposure) * plot.Height / 6);
        context.DrawEllipse(ThumbFill, null, thumb, 9, 9);
        context.DrawEllipse(null, ThumbPen, thumb, 7, 7);
        if (IsFocused) context.DrawRectangle(null, FocusPen, plot, 8, 8);
    }

    private void Update(Point pointer)
    {
        Rect plot = Plot;
        SetCurrentValue(ContrastValueProperty, Math.Round(Math.Clamp((pointer.X - plot.X) / plot.Width * 2 - 1, -1, 1), 3));
        SetCurrentValue(ExposureValueProperty, Math.Round(Math.Clamp(3 - (pointer.Y - plot.Y) / plot.Height * 6, -3, 3), 3));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Focus();
        InteractionStarted?.Invoke(this, EventArgs.Empty);
        if (e.ClickCount == 2)
        {
            SetCurrentValue(ExposureValueProperty, 0d);
            SetCurrentValue(ContrastValueProperty, 0d);
            InteractionEnded?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            _dragging = true;
            e.Pointer.Capture(this);
            Update(e.GetPosition(this));
        }
        e.Handled = true;
    }
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_dragging) return;
        Update(e.GetPosition(this));
        e.Handled = true;
    }
    private void Finish()
    {
        if (!_dragging) return;
        _dragging = false;
        InteractionEnded?.Invoke(this, EventArgs.Empty);
    }
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_dragging) return;
        Update(e.GetPosition(this));
        Finish();
        e.Pointer.Capture(null);
        e.Handled = true;
    }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        Finish();
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if ((e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta | KeyModifiers.Alt)) != 0)
        { base.OnKeyDown(e); return; }
        if (e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down or Key.Home))
        { base.OnKeyDown(e); return; }
        double step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 5 : 1;
        InteractionStarted?.Invoke(this, EventArgs.Empty);
        if (e.Key == Key.Home) { SetCurrentValue(ExposureValueProperty, 0d); SetCurrentValue(ContrastValueProperty, 0d); }
        else if (e.Key is Key.Up or Key.Down)
            SetCurrentValue(ExposureValueProperty, Math.Clamp(ExposureValue + (e.Key == Key.Up ? .1 : -.1) * step, -3, 3));
        else SetCurrentValue(ContrastValueProperty, Math.Clamp(ContrastValue + (e.Key == Key.Right ? .02 : -.02) * step, -1, 1));
        InteractionEnded?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }
}
