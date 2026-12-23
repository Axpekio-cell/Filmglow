using Avalonia;
using OpenRevelare.Gui.Services;
using Xunit;

namespace OpenRevelare.Tests;

public sealed class LumixFocusLayoutTests
{
    [Theory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void Original_pixels_map_one_to_one_to_physical_screen_pixels(double dpi)
    {
        PixelSize raw = new(6000, 4000);
        var (area, scale) = LumixFocusLayout.Calculate(new Size(920, 580), raw, dpi, 1, new Point(0.6, 0.4));
        Assert.Equal(raw.Width, area.Width * dpi, precision: 8);
        Assert.Equal(raw.Height, area.Height * dpi, precision: 8);
        Assert.Equal(1, scale * dpi, precision: 8);
        Assert.Equal(Math.Round(area.X * dpi), area.X * dpi, precision: 8);
    }

    [Fact]
    public void Fit_can_locate_a_source_point_and_zoom_keeps_the_image_in_view()
    {
        Size view = new(1000, 600);
        PixelSize raw = new(6000, 4000);
        var (fit, _) = LumixFocusLayout.Calculate(view, raw, 2, 0, new Point(0.5, 0.5));
        Assert.Equal(new Rect(50, 0, 900, 600), fit);
        var anchor = LumixFocusLayout.AnchorAt(new Point(770, 180), fit);
        Assert.Equal(new Point(0.8, 0.3), anchor);
        var (zoom, _) = LumixFocusLayout.Calculate(view, raw, 2, 1, anchor);
        var center = LumixFocusLayout.AnchorAt(new Point(500, 300), zoom);
        Assert.Equal(anchor, center);

        var (edge, _) = LumixFocusLayout.Calculate(view, raw, 2, 1, new Point(1, 0));
        Assert.Equal(view.Width, edge.Right);
        Assert.Equal(0, edge.Y);
    }
}
