using System.Globalization;
using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace OpenRevelare.Gui.Controls;

/// <summary>Responsive roll view. Borrows the existing proof bitmap from LibraryView.</summary>
public sealed class ContactGrid : TemplatedControl
{
    public static readonly StyledProperty<double> TileSizeProperty =
        AvaloniaProperty.Register<ContactGrid, double>(nameof(TileSize), 310);
    public double TileSize { get => GetValue(TileSizeProperty); set => SetValue(TileSizeProperty, value); }
    static ContactGrid()
    {
        AffectsMeasure<ContactGrid>(TileSizeProperty);
        AffectsRender<ContactGrid>(TileSizeProperty, ForegroundProperty);
    }

    private Bitmap? _source;
    private Rect[] _frames = [];
    private string[] _names = [];
    private double _aspect;
    private int _hover = -1;
    private const int Gap = 14, Labels = 28;
    private static readonly Pen Highlight = new(new SolidColorBrush(Color.Parse("#EA8549")), 1.5);
    public bool HasFrames => _frames.Length > 0;

    internal void Update(Bitmap? source, Rect[] frames, string[] names)
    {
        _source = source;
        _frames = frames;
        _names = names;
        _hover = -1;
        _aspect = frames.Length == 0 ? 1.5 : Math.Clamp(frames.Select(r => r.Width / r.Height)
            .Order().ElementAt(frames.Length / 2), 1, 1.85);
        InvalidateMeasure();
        InvalidateVisual();
    }

    private (int Cols, double Dx, double Dy) Geometry(double width)
    {
        int cols = Math.Clamp((int)Math.Round(width / Math.Max(130, TileSize)), 1, 8);
        double dx = (width + Gap) / cols;
        return (cols, dx, Math.Max(1, (dx - Gap) / Math.Max(1, _aspect)) + Labels);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double w = double.IsFinite(availableSize.Width) ? availableSize.Width : TileSize * 3;
        var (cols, _, dy) = Geometry(w);
        return new Size(w, Math.Ceiling((double)_frames.Length / cols) * dy);
    }

    internal int FrameAt(Point p)
    {
        var (cols, dx, dy) = Geometry(Bounds.Width);
        int i = (int)(p.Y / dy) * cols + (int)(p.X / dx);
        return p.X < 0 || p.Y < 0 || p.X % dx > dx - Gap || i >= _frames.Length ? -1 : i;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        int i = FrameAt(e.GetPosition(this));
        if (_hover == i) return;
        _hover = i;
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hover = -1;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (_source == null || Bounds.Width < Gap) return;
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var (cols, dx, dy) = Geometry(Bounds.Width);
        var type = new Typeface(FontFamily);
        for (int i = 0; i < _frames.Length; i++)
        {
            var src = _frames[i];
            var cell = new Rect(i % cols * dx, i / cols * dy, dx - Gap, dy - Labels);
            var scale = Math.Min(cell.Width / src.Width, cell.Height / src.Height);
            var dest = cell.CenterRect(new Rect(src.Size * scale));
            context.DrawImage(_source, src, dest);
            if (_hover == i) context.DrawRectangle(null, Highlight, cell.Deflate(1));
            var ink = _hover == i ? Highlight.Brush : Foreground;
            var number = new FormattedText((i+1).ToString("00"), CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, type, 12, ink);
            context.DrawText(number, new Point(cell.X, cell.Bottom + 4));
            if (_names.Length != _frames.Length || cell.Width < 68) continue;
            var label = new FormattedText(_names[i], CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                type, 11, ink) { MaxTextWidth = cell.Width - 32, MaxLineCount = 1,
                Trimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Right };
            context.DrawText(label, new Point(cell.X + 32, cell.Bottom + 4));
        }
    }
}
