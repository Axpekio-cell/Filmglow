using OpenRevelare.Core;
using OpenRevelare.ColorManagement;
using Xunit;
using OpenRevelare.Gui.Services;

namespace OpenRevelare.Tests;

public sealed class SlideWorkflowTests
{
    [Fact]
    public void Blank_light_brightness_does_not_change_white_balance_or_picture_exposure()
    {
        ImageBuffer Blank(float exposure) => new(90, 90,
            Enumerable.Range(0, 90 * 90).SelectMany(_ => new[] { .30f * exposure, .20f * exposure, .12f * exposure }).ToArray());
        var a = SlideLightReference.Measure(Blank(1), "copy stand", "Panasonic");
        var b = SlideLightReference.Measure(Blank(.4f), "copy stand", "Panasonic");
        for (int c = 0; c < 3; c++) Assert.Equal(a.Gains[c], b.Gains[c], 6);
        var p = new FrameParams
        {
            IsPositiveFilm = true, SlideLight = a, PositiveWhiteReferenceSet = true,
            DMinPerChannel = [2, 2, 2], PositiveCameraWhiteBalance = [4, 1, 3],
        };
        var pixels = new float[] { .3f, .2f, .12f, .03f, .02f, .012f };
        PositiveFilmCalibration.Apply(pixels, p);
        for (int c = 0; c < 3; c++)
        {
            Assert.Equal(.20f, pixels[c], 6);
            Assert.Equal(.02f, pixels[3 + c], 6);
        }
        var clone = p.Clone();
        clone.SlideLight!.Gains[0] = 1;
        Assert.NotEqual(clone.SlideLight.Gains[0], p.SlideLight.Gains[0]);
    }

    [Theory]
    [InlineData(.999f)]
    [InlineData(.0001f)]
    public void Rejects_unusable_light_references(float value)
    {
        var image = new ImageBuffer(80, 80);
        Array.Fill(image.Data, value);
        Assert.Throws<ArgumentException>(() => SlideLightReference.Measure(image, "test", "camera"));
    }

    [Fact]
    public void Viewing_modes_have_distinct_reversible_effects_and_preserve_channel_ratios()
    {
        float[] original = [.02f, .03f, .01f, .80f, 1.20f, .40f];
        float[] Render(PositiveViewingMode mode, double amount)
        {
            var pixels = (float[])original.Clone();
            PositiveFilmCalibration.ApplyViewingMap(pixels, new FrameParams
                { IsPositiveFilm = true, PositiveView = mode, PositiveViewStrength = amount }, 1);
            return pixels;
        }
        var baseline = Render(PositiveViewingMode.Original, 1);
        var shadows = Render(PositiveViewingMode.ShadowEnhancement, 1);
        var highlights = Render(PositiveViewingMode.HighlightProtection, 1);
        Assert.True(shadows[0] > baseline[0] * 1.8);
        Assert.True(highlights[4] < baseline[4] * .95);
        foreach (var mode in Enum.GetValues<PositiveViewingMode>())
        {
            Assert.Equal(baseline, Render(mode, 0));
            var p = Render(mode, 1);
            Assert.Equal(2d / 3, p[0] / p[1], 5);
            Assert.Equal(1d / 3, p[5] / p[4], 5);
        }
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    [InlineData(false, 3)]
    public void Mounted_and_unperforated_slides_are_detected_across_orientation(bool mounted, int turns)
    {
        var image = Slide(mounted);
        var rotated = Geometry.ApplyOrientation(image, turns, true, false);
        var area = PositivePictureArea.Find(rotated);
        Assert.NotNull(area);
        var expected = ExposureRegion.Rectangle((.26, .20, .52, .60)).Transform(p =>
        {
            for (int i = 0; i < turns; i++) p = new(1 - p.Y, p.X);
            return new(1 - p.X, p.Y);
        });
        var bounds = area.Value.Bounds();
        Assert.True(area.Value.Contains(expected.A.X + (expected.C.X - expected.A.X) / 2,
            expected.A.Y + (expected.C.Y - expected.A.Y) / 2));
        Assert.InRange(bounds.W * bounds.H, .15, .40);
    }

    [Fact]
    public void Flat_mount_and_two_equal_frames_require_manual_selection()
    {
        var blank = new ImageBuffer(300, 240);
        Array.Fill(blank.Data, .25f);
        Assert.Null(PositivePictureArea.Find(blank));
        var paired = new ImageBuffer(400, 260);
        for (int y = 25; y < 235; y++)
        for (int x = 10; x < 390; x++)
        {
            if (x is >= 190 and < 210) continue;
            float t = .12f + .08f * MathF.Sin(x * .11f) * MathF.Cos(y * .14f);
            for (int c = 0; c < 3; c++) paired.Data[(y * 400 + x) * 3 + c] = t;
        }
        Assert.Null(PositivePictureArea.Find(paired));
        Assert.NotNull(PositivePictureArea.Find(paired, (.02, .07, .46, .86)));
    }

    [Fact]
    public void Slide_parameters_survive_project_and_full_region_prepared_rendering()
    {
        var p = new FrameParams
        {
            IsPositiveFilm = true, SlideLight = new("lamp", "camera", [1.2, 1, 1.4]),
            PositiveView = PositiveViewingMode.ShadowEnhancement, PositiveViewStrength = .73,
            SlideNeutralAutomatic = true, SlideNeutralGains = [1.04, 1, .96], ExposureEv = .2,
        };
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ncproj");
        try
        {
            Project.Save(path, new Project.Data { Frames = [new() { SourcePath = "/slide.rw2", Params = p }] });
            var saved = Project.Load(path).Frames[0].Params;
            Assert.Equal(p.SlideLight!.Gains, saved.SlideLight!.Gains);
            Assert.Equal(p.PositiveView, saved.PositiveView);
            Assert.Equal(p.PositiveViewStrength, saved.PositiveViewStrength);
            Assert.Equal(p.SlideNeutralGains, saved.SlideNeutralGains);
            Assert.True(saved.SlideNeutralAutomatic);
            using var cmm = new LittleCmsEngine();
            var image = Slide(false);
            var encoding = new UncharacterizedPixelEncoding(CaptureKind.Synthetic, "slide",
                CompatibilityPolicy.LegacyTreatNumbersAsWorking, TransferState.Unknown, NumericRange.Extended);
            var source = new WorkingFrame(image, WorkingSpaceId.LinearAcesCgV1,
                WorkingAdmission.LegacyUncharacterizedPassthrough, new SourceDescriptor("slide", "slide", encoding, "test"));
            var full = Pipeline.Render(source, saved, ColorPipelineVersion.ManagedV2, cmm);
            var prepared = Pipeline.RenderPreparedFilm(Pipeline.PrepareFilm(source, saved), saved, ColorPipelineVersion.ManagedV2, cmm);
            var region = RegionRender.Render(source, saved, new RegionRender.Roi(0, 0, 1, 1), ColorPipelineVersion.ManagedV2, cmm).Frame;
            for (int i = 0; i < image.Data.Length; i++)
            {
                Assert.Equal(full.Pixels.Data[i], region.Pixels.Data[i], 5);
                Assert.Equal(full.Pixels.Data[i], prepared.Pixels.Data[i], 5);
            }
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Automatic_neutral_uses_linear_colour_ratios_and_requires_consistent_evidence()
    {
        var image = new ImageBuffer(120, 120);
        for (int y = 0; y < 120; y++)
        for (int x = 0; x < 120; x++)
        {
            float grey = .02f + .4f * y / 120;
            int i = (y * 120 + x) * 3;
            image.Data[i] = grey * 1.10f;
            image.Data[i + 1] = grey;
            image.Data[i + 2] = grey * .94f;
        }
        var gains = PositiveFilmCalibration.EstimateNeutral(image, null);
        Assert.NotNull(gains);
        Assert.InRange(1.10 * gains[0] / gains[1], 1.0, 1.04);
        Assert.InRange(.94 * gains[2] / gains[1], .97, 1);
        Assert.Equal(1, gains[0] * gains[1] * gains[2], 8);
        for (int i = 0; i < image.Data.Length; i += 3) image.Data[i] *= 2;
        Assert.Null(PositiveFilmCalibration.EstimateNeutral(image, null));
    }

    [Fact]
    public void Preview_cache_distinguishes_light_correction_and_reuses_preparation_for_viewing_edits()
    {
        var p = new FrameParams { IsPositiveFilm = true, SlideLight = new("light", "camera", [1.1, 1, 1.3]) };
        string physical = PreviewParametersKey.CreateFilm(p);
        string finished = PreviewParametersKey.Create(p);
        p.PositiveView = PositiveViewingMode.ShadowEnhancement;
        p.PositiveViewStrength = .4;
        p.SlideNeutralAutomatic = true;
        p.SlideNeutralGains = [1.1, 1, .9];
        Assert.Equal(physical, PreviewParametersKey.CreateFilm(p));
        Assert.NotEqual(finished, PreviewParametersKey.Create(p));
        p.SlideLight = p.SlideLight with { Gains = [1.4, 1, 1.6] };
        Assert.NotEqual(physical, PreviewParametersKey.CreateFilm(p));
    }

    private static ImageBuffer Slide(bool mounted)
    {
        var image = new ImageBuffer(340, 260);
        for (int y = 0; y < image.Height; y++)
        for (int x = 0; x < image.Width; x++)
        {
            float t = mounted ? .0003f : .0007f;
            if (x is > 85 and < 268 && y is > 45 and < 218)
                t = .15f + .12f * MathF.Cos(x * .13f) * MathF.Sin(y * .11f);
            if (mounted && (x < 12 || x > 325)) t = .8f;
            for (int c = 0; c < 3; c++) image.Data[(y * image.Width + x) * 3 + c] = t;
        }
        return image;
    }
}
