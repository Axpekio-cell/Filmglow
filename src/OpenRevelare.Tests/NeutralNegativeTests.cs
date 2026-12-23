using OpenRevelare.Core;
using OpenRevelare.ColorManagement;
using Xunit;

namespace OpenRevelare.Tests;

public sealed class NeutralNegativeTests
{
    private static readonly ExposureRegion Picture = ExposureRegion.Rectangle((.1, .1, .8, .8));
    private static readonly double[,] Identity = { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };

    [Fact]
    public void Balanced_reserves_headroom_and_survives_a_project_roundtrip()
    {
        var image = Scan();
        var scene = NeutralNegativeDevelopment.Fit(image, Picture, Identity)!;
        var fit = NeutralNegativeDevelopment.FitBalanced(image, Picture, Identity)!;
        Assert.True(fit.IsValid);
        for (int c = 0; c < 3; c++)
        {
            double span = scene.WhiteDensity[c] - scene.BlackDensity[c];
            Assert.InRange((fit.WhiteDensity[c] - scene.WhiteDensity[c]) / span, .014, .101);
            Assert.InRange((scene.BlackDensity[c] - fit.BlackDensity[c]) / span, .011, .056);
        }
        var p = new FrameParams();
        NegativeGradeState.SelectMode(p, true);
        p.NeutralNegative = fit;
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ncproj");
        try
        {
            Project.Save(path, new Project.Data { Frames = [new() { SourcePath = "/dummy.rw2", Params = p }] });
            var restored = Project.Load(path).Frames[0].Params;
            Assert.True(restored.UseNeutralNegative);
            Assert.Equal(NeutralNegativeMethod.Balanced, restored.NeutralNegative!.Method);
            Assert.Equal(fit.WhiteDensity, restored.NeutralNegative.WhiteDensity);
            Assert.Equal(fit.BlackDensity, restored.NeutralNegative.BlackDensity);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Balanced_preserves_a_neutral_ramp_even_with_coloured_borders()
    {
        var image = Scan();
        var fit = NeutralNegativeDevelopment.FitBalanced(image, Picture, Identity)!;
        var developed = fit.Invert(image);
        OutputRender.Convert(developed.Data, ColorPipeline.Working, ColorSpaces.Srgb, GamutMapping.PreserveExtended);
        for (int y = 30; y < 210; y += 17)
        for (int x = 40; x < 320; x += 19)
        {
            int i = (y * image.Width + x) * 3;
            Assert.Equal(developed.Data[i], developed.Data[i + 1], .00001f);
            Assert.Equal(developed.Data[i + 1], developed.Data[i + 2], .00001f);
        }
    }

    [Fact]
    public void Neutral_ramp_aligns_channels_and_ignores_film_borders()
    {
        var image = Scan();
        var fit = NeutralNegativeDevelopment.Fit(image, Picture, Identity);
        Assert.NotNull(fit);
        var developed = fit.Invert(image);
        OutputRender.Convert(developed.Data, ColorPipeline.Working, ColorSpaces.Srgb, GamutMapping.PreserveExtended);
        for (int y = 30; y < 210; y += 17)
        for (int x = 40; x < 320; x += 19)
        {
            int i = (y * image.Width + x) * 3;
            Assert.Equal(developed.Data[i], developed.Data[i + 1], 4);
            Assert.Equal(developed.Data[i + 1], developed.Data[i + 2], 4);
        }
        for (int y = 0; y < image.Height; y++)
        for (int x = 0; x < image.Width; x++)
            if (!Picture.Contains((x + .5) / image.Width, (y + .5) / image.Height))
                for (int c = 0; c < 3; c++) image.Data[(y * image.Width + x) * 3 + c] = .002f;
        var again = NeutralNegativeDevelopment.Fit(image, Picture, Identity)!;
        Assert.Equal(fit.BlackDensity, again.BlackDensity);
        Assert.Equal(fit.WhiteDensity, again.WhiteDensity);
    }

    [Fact]
    public void Capture_brightness_does_not_change_the_automatic_result()
    {
        var a = Scan();
        var b = new ImageBuffer(a.Width, a.Height, a.Data.Select(v => v * .4f).ToArray());
        var original = NeutralNegativeDevelopment.Fit(a, Picture, Identity)!;
        var darker = NeutralNegativeDevelopment.Fit(b, Picture, Identity)!;
        var first = original.Invert(a).Data;
        var second = darker.Invert(b).Data;
        for (int y = 30; y < 210; y += 17)
        for (int x = 40; x < 320; x += 19)
            for (int c = 0; c < 3; c++) Assert.Equal(first[(y * a.Width + x) * 3 + c], second[(y * a.Width + x) * 3 + c], 4);
    }

    [Fact]
    public void Camera_colour_matrix_characterizes_the_positive_after_native_density_inversion()
    {
        var image = Scan();
        var camera = new RawColorMetadata("Test", "Camera", [2, 1, 1.5],
            [[1.4, -.1, -.3], [-.2, 1.5, -.3], [0, -.4, 1.4]], "test", null, "test");
        var input = NeutralNegativeDevelopment.InputTransformFor(camera);
        Assert.Equal(0, input[0, 1]);
        Assert.Equal(2, input[0, 0]);
        var output = NeutralNegativeDevelopment.OutputTransformFor(camera);
        var fit = NeutralNegativeDevelopment.Fit(image, Picture, input, output)!;
        var actual = fit.Invert(image);
        var expected = NeutralNegativeDevelopment.Fit(image, Picture, Identity)!.Invert(image);
        OutputRender.Convert(expected.Data, ColorPipeline.Working, ColorSpaces.Srgb, GamutMapping.PreserveExtended);
        OutputRender.ApplyMatrix(expected.Data, output, ColorPipeline.Working, GamutMapping.PreserveExtended);
        for (int i = 0; i < actual.Data.Length; i++)
            Assert.InRange(Math.Abs(expected.Data[i] - actual.Data[i]), 0, 2e-6);
        var copied = fit.Copy();
        copied.OutputMatrix![0] += 1;
        Assert.NotEqual(copied.OutputMatrix[0], fit.OutputMatrix![0]);
    }

    [Fact]
    public void Blank_or_nonfinite_picture_cannot_replace_a_calibration()
    {
        var image = new ImageBuffer(100, 100);
        Array.Fill(image.Data, .2f);
        Assert.Null(NeutralNegativeDevelopment.Fit(image, Picture, Identity));
        Array.Fill(image.Data, float.NaN);
        Assert.Null(NeutralNegativeDevelopment.Fit(image, Picture, Identity));
    }

    [Fact]
    public void Mode_changes_keep_independent_grades_and_original_calibration()
    {
        var p = new FrameParams
        {
            ExposureEv = .7, WbGains = [1.1, 1, .8], Saturation = .25, Contrast = .1,
            CurvePointsM = [(.2, .15), (.7, .8)],
            DMinPerChannel = [.3, .5, .8], DMaxPerChannel = [1.4, 1.7, 2],
            RangeDevelopment = new(.1, .8, 1.3, 1, 1, 1, ExposureRangeTone.Crisp, .75, true),
        };
        var style = p.Clone();
        NegativeGradeState.SelectMode(p, true);
        Assert.Equal(0, p.ExposureEv);
        Assert.Empty(p.CurvePointsM);
        p.ExposureEv = -.4;
        p.Shadows = .2;
        NegativeGradeState.SelectMode(p, false);
        Assert.Equal(style.ExposureEv, p.ExposureEv);
        Assert.Equal(style.WbGains, p.WbGains);
        Assert.Equal(style.CurvePointsM, p.CurvePointsM);
        Assert.Equal(style.RangeDevelopment, p.RangeDevelopment);
        Assert.Equal(style.DMinPerChannel, p.DMinPerChannel);
        NegativeGradeState.SelectMode(p, true);
        Assert.Equal(-.4, p.ExposureEv);
        Assert.Equal(.2, p.Shadows);
    }

    [Theory]
    [InlineData(ColorPipelineVersion.LegacyV1)]
    [InlineData(ColorPipelineVersion.ManagedV2)]
    public void Full_region_and_cached_render_agree_and_style_fit_stays_stored(ColorPipelineVersion version)
    {
        var image = Scan();
        var fit = NeutralNegativeDevelopment.Fit(image, Picture, Identity)!;
        var p = new FrameParams
        {
            NeutralNegativeEnabled = true, NeutralNegative = fit,
            RangeDevelopment = new(.1, .8, 1.3, 1.2, .9, 1, ExposureRangeTone.Crisp, .75, true),
            QuarterTurns = 1, FlipH = true,
        };
        var encoding = new UncharacterizedPixelEncoding(CaptureKind.Synthetic, "neutral",
            CompatibilityPolicy.LegacyTreatNumbersAsWorking, TransferState.Unknown, NumericRange.Extended);
        var source = new WorkingFrame(image, WorkingSpaceId.LinearAcesCgV1, WorkingAdmission.LegacyUncharacterizedPassthrough,
            new SourceDescriptor("neutral", "neutral", encoding, "test"));
        using var cmm = new LittleCmsEngine();
        var full = Pipeline.Render(source, p, version, cmm);
        var region = RegionRender.Render(source, p, new RegionRender.Roi(0, 0, 1, 1), version, cmm).Frame;
        var prepared = Pipeline.RenderPreparedFilm(Pipeline.PrepareFilm(source, p), p, version, cmm);
        for (int i = 0; i < full.Pixels.Data.Length; i++)
        {
            Assert.Equal(full.Pixels.Data[i], region.Pixels.Data[i], 5);
            Assert.Equal(full.Pixels.Data[i], prepared.Pixels.Data[i], 5);
        }
        Assert.False(full.Recipe.PixelProfileMismatch);
        Assert.NotNull(p.RangeDevelopment);
        var other = p.Clone(); other.RangeDevelopment = null;
        Assert.Equal(full.Pixels.Data, Pipeline.Render(source, other, version, cmm).Pixels.Data);
    }

    [Fact]
    public void Project_preserves_both_modes_and_the_detached_transform()
    {
        var p = new FrameParams { ExposureEv = .8 };
        NegativeGradeState.SelectMode(p, true);
        p.ExposureEv = -.2;
        p.NeutralNegative = NeutralNegativeDevelopment.FitJointEndpoints(Scan(), Picture, Identity,
            NeutralNegativeDevelopment.OutputTransformFor(null))! with { Picture = Picture };
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ncproj");
        try
        {
            Project.Save(path, new Project.Data { Frames = [new() { SourcePath = "/dummy.rw2", Params = p }] });
            var restored = Project.Load(path).Frames[0].Params;
            Assert.True(restored.UseNeutralNegative);
            Assert.Equal(NeutralNegativeMethod.JointEndpoints, restored.NeutralNegative!.Method);
            Assert.Equal(p.NeutralNegative.InputMatrix, restored.NeutralNegative!.InputMatrix);
            Assert.Equal(p.NeutralNegative.OutputMatrix, restored.NeutralNegative.OutputMatrix);
            Assert.Equal(Picture, restored.NeutralNegative.Picture);
            Assert.Equal(-.2, restored.ExposureEv);
            NegativeGradeState.SelectMode(restored, false);
            Assert.Equal(.8, restored.ExposureEv);
            var clone = p.Clone();
            clone.NeutralNegative!.InputMatrix[0] = 2;
            Assert.Equal(1, p.NeutralNegative.InputMatrix[0]);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Joint_endpoints_reject_a_false_RGB_range_from_different_coloured_objects()
    {
        var image = new ImageBuffer(200, 200);
        for (int i = 0; i < image.Data.Length; i += 3)
        {
            image.Data[i] = i % 2 == 0 ? .6f : .2f;
            image.Data[i + 1] = i % 2 == 0 ? .2f : .6f;
            image.Data[i + 2] = .1f;
        }
        Assert.Null(NeutralNegativeDevelopment.FitJointEndpoints(image,
            ExposureRegion.Rectangle((0, 0, 1, 1)), Identity));
    }

    [Fact]
    public void Joint_anchor_sampling_separates_the_light_board_from_the_film()
    {
        var image = Scan();
        var fit = NeutralNegativeDevelopment.FitJointEndpoints(image, Picture, Identity);
        Assert.NotNull(fit);
        Assert.Equal(NeutralNegativeMethod.JointEndpoints, fit.Method);
        Assert.True(Math.Pow(10, -fit.BlackDensity[0]) < .6);
        Assert.True(Math.Pow(10, -fit.BlackDensity[2]) < .2);
        Assert.All(fit.WhiteDensity.Zip(fit.BlackDensity), pair => Assert.InRange(pair.First - pair.Second, .1, 2));
        var copy = fit.Copy();
        Assert.Equal(fit.Method, copy.Method);
    }

    private static ImageBuffer Scan()
    {
        var image = new ImageBuffer(360, 240);
        double[] filmBase = [.55, .32, .16], span = [.8, 1, 1.2];
        for (int y = 0; y < image.Height; y++)
        for (int x = 0; x < image.Width; x++)
        {
            double density = .05 + .9 * ((x + y * .37) % 170) / 170;
            for (int c = 0; c < 3; c++)
                image.Data[(y * image.Width + x) * 3 + c] = Picture.Contains((x + .5) / image.Width, (y + .5) / image.Height)
                    ? (float)(filmBase[c] * Math.Pow(10, -density * span[c])) : .95f;
        }
        return image;
    }
}
