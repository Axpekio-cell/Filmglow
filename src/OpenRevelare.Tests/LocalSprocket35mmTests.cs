using OpenRevelare.Core;
using OpenRevelare.Gui.Services;
using Xunit;

namespace OpenRevelare.Tests;

public sealed class LocalSprocket35mmTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Recognizes_both_rows_and_ignores_off_strip_light_and_picture(bool vertical)
    {
        var input = Negative();
        if (vertical) input = Geometry.ApplyOrientation(input, 1, false, false);

        byte[] mask = Assert.IsType<byte[]>(Sprocket35mm.Detect(input, out int count));
        Assert.Equal(16, count);
        Assert.Equal(0, mask[5 * input.Width + 5]);
        Assert.Equal(0, mask[input.Width / 2 + input.Height / 2 * input.Width]);
        Assert.Contains(mask, alpha => alpha == 255);
        Assert.Contains(mask, alpha => alpha is > 0 and < 255);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Recognizes_short_along_transport_perforations_at_still_film_pitch(bool vertical)
    {
        var image = new ImageBuffer(750, 500);
        Array.Fill(image.Data, .10f);
        void Light(int left, int top, int width, int height)
        {
            for (int y = top; y < top + height; y++)
                Array.Fill(image.Data, .49f, (y * image.Width + left) * 3, width * 3);
        }
        for (int slot = 0; slot < 10; slot++)
        {
            Light(122 + 60 * slot, 70 - slot / 2, 25, 35);
            Light(124 + 60 * slot, 428 - slot / 2, 25, 35);
        }
        Light(300, 215, 30, 36); // Similar shape within the image, outside the rails.
        Light(120, 12, 90, 5);  // Film-edge lettering.
        byte[] horizontal = Assert.IsType<byte[]>(Sprocket35mm.Detect(image, out int count));
        Assert.Equal(20, count);
        Assert.Equal(255, horizontal[85 * image.Width + 134]);
        Assert.Equal(0, horizontal[225 * image.Width + 310]);
        Assert.Equal(0, horizontal[14 * image.Width + 145]);
        if (vertical)
        {
            var rotated = Geometry.ApplyOrientation(image, 1, false, false);
            byte[] rotatedMask = Assert.IsType<byte[]>(Sprocket35mm.Detect(rotated, out int rotatedCount));
            Assert.Equal(count, rotatedCount);
            Assert.Equal(horizontal.Count(v => v == 255), rotatedMask.Count(v => v == 255));
        }
    }

    [Fact]
    public void Non_periodic_objects_and_light_panel_do_not_make_a_mask()
    {
        ImageBuffer input = Negative(includeHoles: false);
        Assert.Null(Sprocket35mm.Detect(input, out int count));
        Assert.Equal(0, count);
    }

    [Fact]
    public void Regional_mask_reuses_the_full_frame_pattern_at_strip_boundaries()
    {
        ImageBuffer image = Negative();
        var p = new FrameParams { SprocketEnabled = true, SprocketAutomatic35mm = true };
        ImageBuffer Read(int x, int y, int w, int h)
        {
            var part = new ImageBuffer(w, h);
            for (int row = 0; row < h; row++)
                Array.Copy(image.Data, ((y + row) * image.Width + x) * 3, part.Data, row * w * 3, w * 3);
            return part;
        }
        var measured = RegionRender.PreparePerforations(image.Width, image.Height, p, Read, default);
        byte[] whole = Sprocket35mm.Detect(image, out int count)!;
        Assert.Equal(16, count);
        Assert.Null(p.PerforationLayout);
        Assert.NotNull(measured.PerforationLayout);
        Assert.Equal(count, measured.PerforationLayout!.Holes.Count);
        int x = 60, y = 28, w = 107, h = 34;
        var patch = measured.PerforationLayout.Mask(Read(x, y, w, h), x, y, image.Width, image.Height)!;
        for (int row = 1; row < h - 1; row++)
            Assert.True(patch.AsSpan(row * w + 1, w - 2)
                .SequenceEqual(whole.AsSpan((y + row) * image.Width + x + 1, w - 2)));
        Assert.True(RegionRender.SourcePixelsFor(image.Width, image.Height, measured, new(.1, .1, .1, .1))
            < image.PixelCount / 10);
    }

    [Fact]
    public void Local_white_survives_finishing_without_altering_unmasked_pixels()
    {
        var image = Negative();
        var settings = new FrameParams { SprocketEnabled = true, SprocketAutomatic35mm = true,
            OutputIntent = OutputIntent.Basic, ExposureEv = -1.5 };
        var bypass = settings.Clone();
        bypass.SprocketEnabled = false;

        var masked = Pipeline.ProcessFrame(image, settings);
        var unmasked = Pipeline.ProcessFrame(image, bypass);
        int hole = (46 * image.Width + 91) * 3;
        int picture = (205 * image.Width + 325) * 3;

        for (int channel = 0; channel < 3; channel++)
        {
            Assert.Equal(1f, masked.Data[hole + channel]);
            Assert.Equal(unmasked.Data[picture + channel], masked.Data[picture + channel]);
        }
    }

    [Fact]
    public void Capture_folder_waits_for_a_stable_RW2_and_does_not_reimport()
    {
        string directory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string old = Path.Combine(directory, "old.RW2");
            string ready = Path.Combine(directory, "new.RW2");
            File.WriteAllText(old, "existing");
            var watcher = new LumixCaptureFolder(directory);
            DateTime start = DateTime.UtcNow;
            File.WriteAllText(Path.Combine(directory, "new.JPG"), "JPEG companion");
            File.WriteAllText(ready, "part one");
            Assert.Empty(watcher.Poll(start));
            File.AppendAllText(ready, "part two");
            Assert.Empty(watcher.Poll(start.AddSeconds(3)));
            Assert.Equal(new[] { ready }, watcher.Poll(start.AddSeconds(5)));
            watcher.MarkImported(ready);
            Assert.Empty(watcher.Poll(start.AddSeconds(8)));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static ImageBuffer Negative(bool includeHoles = true)
    {
        var picture = new ImageBuffer(640, 410);
        for (int y = 0; y < picture.Height; y++)
        for (int x = 0; x < picture.Width; x++)
        {
            float value = x < 17 || x > 623 || y < 15 || y > 394 ? .96f : .24f;
            if (x is >= 300 and <= 350 && y is >= 180 and <= 230) value = .93f;
            if (includeHoles)
            {
                foreach (int row in new[] { 45, 364 })
                {
                    int dx = (x - 74) >= 0 ? (x - 74) % 63 : 99;
                    int slot = (x - 74) / 63;
                    int dy = Math.Abs(y - row);
                    if (slot is < 0 or >= 8 || dx > 36 || dy > 13) continue;
                    if ((dx is < 3 or > 33) && dy > 10) continue;
                    value = dx is 0 or 36 || dy == 13 ? .62f : .93f;
                }
            }
            int offset = (y * picture.Width + x) * 3;
            picture.Data[offset] = picture.Data[offset + 1] = picture.Data[offset + 2] = value;
        }
        return picture;
    }
}
