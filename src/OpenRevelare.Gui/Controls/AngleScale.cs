using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace OpenRevelare.Gui.Controls;

public sealed class AngleScale : Control
{
    public static readonly StyledProperty<double> AngleProperty =
        AvaloniaProperty.Register<AngleScale, double>(nameof(Angle));
    public double Angle { get => GetValue(AngleProperty); set => SetValue(AngleProperty, value); }
    static AngleScale() => AffectsRender<AngleScale>(AngleProperty);

    public override void Render(DrawingContext context)
    {
        var ticks = new Pen(Brushes.Gray, 1);
        var cursor = new Pen(new SolidColorBrush(Color.Parse("#EF833F")), 2);
        var mid = Bounds.Width / 2;
        int center = (int)Math.Floor(Angle * 10);
        for (int i = center - 20; i <= center + 21; i++)
        {
            var x = mid + (i - Angle * 10) * mid / 21;
            if (x < 0 || x > Bounds.Width || Math.Abs(i) > 150) continue;
            var len = i % 10 == 0 ? 18 : i % 5 == 0 ? 12 : 6;
            context.DrawLine(ticks, new Point(x, 22 - len), new Point(x, 22));
        }
        context.DrawLine(cursor, new Point(mid, 1), new Point(mid, 26));
    }
}
