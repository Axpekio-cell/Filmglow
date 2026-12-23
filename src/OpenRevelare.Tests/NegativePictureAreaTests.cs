using OpenRevelare.Core;
using Xunit;

namespace OpenRevelare.Tests;

public sealed class NegativePictureAreaTests
{
    private static readonly double[] FilmBase = [.48, .29, .14];

    // Synthetic transmission with a measured orange base and known exposed edges.
    private static ImageBuffer Negative(Func<int, int, double> density)
    {
        var image = new ImageBuffer(320, 220);
        for (int y = 0; y < image.Height; y++)
        for (int x = 0; x < image.Width; x++)
        {
            double transmission = Math.Pow(10, -density(x, y));
            for (int c = 0; c < 3; c++)
                image.Data[(y * image.Width + x) * 3 + c] = (float)(FilmBase[c] * transmission);
        }
        return image;
    }

    private static double Picture(int x, int y) =>
        .55 + .19 * Math.Cos(x * .11) + .18 * Math.Sin(y * .08);

    [Fact]
    public void Finds_off_centre_picture_among_bare_base_and_partial_adjacent_exposure()
    {
        var scan = Negative((x, y) => (x < 33 || x is >= 172 and < 302) && y is >= 18 and < 200
            ? Picture(x, y) : .012);
        var area = NegativePictureArea.Find(scan, FilmBase, out bool slide);
        Assert.False(slide);
        Assert.NotNull(area);
        var b = area.Value.Bounds();
        Assert.InRange(b.X, 172d / 320, .58);
        Assert.InRange(b.X + b.W, .90, 302d / 320);
        Assert.InRange(b.Y, 18d / 220, .15);
        Assert.InRange(b.Y + b.H, .85, 200d / 220);
    }

    [Theory]
    [InlineData(1, true, false)]
    [InlineData(2, false, true)]
    [InlineData(3, true, true)]
    public void Rotated_and_cropped_scan_returns_corners_in_visible_coordinates(int turns, bool flipH, bool flipV)
    {
        var scan = Negative((x, y) => x is >= 170 and < 296 && y is >= 18 and < 190 ? Picture(x, y) : .012);
        var oriented = Geometry.ApplyOrientation(scan, turns, flipH, flipV);
        var rawCentre = new ExposurePoint(.72, .47);
        for (int i = 0; i < turns; i++) rawCentre = new(1 - rawCentre.Y, rawCentre.X);
        if (flipH) rawCentre = new(1 - rawCentre.X, rawCentre.Y);
        if (flipV) rawCentre = new(rawCentre.X, 1 - rawCentre.Y);
        var crop = (X: .04, Y: .13, W: .90, H: .80);
        var selected = NegativePictureArea.Find(oriented, FilmBase, out _, crop);
        Assert.NotNull(selected);
        Assert.True(selected.Value.Contains((rawCentre.X - crop.X) / crop.W, (rawCentre.Y - crop.Y) / crop.H));
        Assert.False(selected.Value.Contains((1 - rawCentre.X - crop.X) / crop.W, (1 - rawCentre.Y - crop.Y) / crop.H));
        Assert.Null(NegativePictureArea.Find(scan, FilmBase, out _, (.05, .2, .35, .65)));
    }

    [Fact]
    public void Rejects_rebate_with_edge_markings_lamp_and_holder()
    {
        var scan = Negative((x, y) => x < 12 ? -1 : x > 300 ? 3 :
            y is > 35 and < 40 && x % 25 < 8 ? .75 : .018 * Math.Sin(x));
        Assert.Null(NegativePictureArea.Find(scan, FilmBase, out _));
    }

    [Fact]
    public void Rejects_an_exposed_leader_with_a_partial_image_at_its_end()
    {
        var scan = Negative((x, y) => x < 220 ? 1.42 + .002 * Math.Sin(x / 12d) : Picture(x, y));
        Assert.Null(NegativePictureArea.Find(scan, FilmBase, out _));
    }

    [Fact]
    public void Two_equal_frames_require_selection_but_an_existing_crop_can_disambiguate()
    {
        var scan = Negative((x, y) => x is >= 12 and < 152 or >= 168 and < 308
            && y is >= 24 and < 190 ? Picture(x, y) : .01);
        Assert.Null(NegativePictureArea.Find(scan, FilmBase, out _));
        Assert.NotNull(NegativePictureArea.Find(scan, FilmBase, out _, (.52, .1, .46, .80)));
    }

    [Fact]
    public void Recognises_a_tight_crop_with_no_visible_base()
    {
        var scan = Negative(Picture);
        var area = NegativePictureArea.Find(scan, FilmBase, out _);
        Assert.NotNull(area);
        var b = area.Value.Bounds();
        Assert.True(b.W > .85 && b.H > .85);
    }
}
