using System.Text.Json.Nodes;
using OpenRevelare.Core;
using Xunit;

namespace OpenRevelare.Tests;

public sealed class ExposureRangeDevelopmentTests
{
    [Fact]
    public void Bright_blue_selection_cannot_white_balance_itself_or_crush_the_shadows()
    {
        var sky = DensityImage(100, 100, (x,y) => 1.02 + y * 0.19);
        for (int i = 0; i < sky.Data.Length; i += 3)
        {
            sky.Data[i] *= 0.77f;
            sky.Data[i + 2] *= 1.29f;
        }
        var fit = ExposureRangeDevelopment.Fit(sky, null, ExposureRangeTone.Natural, 1, false);
        Assert.NotNull(fit);
        Assert.False(fit.HasNeutralEvidence);
        Assert.Equal((1d,1d,1d), (fit.RedGain, fit.GreenGain, fit.BlueGain));
        Assert.InRange(fit.Midtone, 0.758, 0.91);
        Assert.True(fit.Shadow < 0.23);
    }

    [Fact]
    public void Exposure_uses_the_drawn_quadrilateral_without_its_bounding_box_corners()
    {
        var area = new ExposureRegion(new(0.5, 0.10), new(0.90, 0.5), new(0.5, 0.90), new(0.10, 0.5));
        var first = DensityImage(96, 96, (x, y) => area.Contains(x, y) ? 0.25 + 0.55 * x : 0.15);
        var changedOutside = DensityImage(96, 96, (x, y) => area.Contains(x, y) ? 0.25 + 0.55 * x : 1.95);
        var fit = ExposureRangeDevelopment.Fit(first, area, ExposureRangeTone.Natural, 0.75, false);
        Assert.NotNull(fit);
        Assert.Equal(fit, ExposureRangeDevelopment.Fit(changedOutside, area, ExposureRangeTone.Natural, 0.75, false));
        Assert.NotEqual(fit, ExposureRangeDevelopment.Fit(changedOutside, ExposureRegion.Rectangle(area.Bounds()), ExposureRangeTone.Natural, 0.75, false));
    }

    [Fact]
    public void Different_boxes_on_one_frame_produce_different_tones_with_the_same_base_and_crop()
    {
        var source = DensityImage(100, 60, (x, y) => (x < 0.5 ? 0.22 : 0.85) + 0.4 * y);
        var dark = ExposureRegion.Rectangle((0.05, 0.05, 0.4, 0.90));
        var light = ExposureRegion.Rectangle((0.55, 0.05, 0.4, 0.90));
        var cal = new FrameParams { CropRect = (0.03, 0.08, 0.9, 0.88), DMinPerChannel = [0.3, 0.4, 0.6], OutputIntent = OutputIntent.None };
        var negative = new ImageBuffer(80, 60);
        for (int i = 0; i < negative.Data.Length; i++)
            negative.Data[i] = (float)Math.Pow(10, -cal.DMinPerChannel[i % 3] - (i % 9) * 0.065);
        cal.RangeDevelopment = ExposureRangeDevelopment.Fit(source, dark, ExposureRangeTone.Natural, 0.75, false);
        var darkFit = cal.RangeDevelopment;
        Assert.NotNull(darkFit);
        var darkRender = Pipeline.ProcessFrame(negative, cal);
        cal.RangeDevelopment = ExposureRangeDevelopment.Fit(source, light, ExposureRangeTone.Natural, 0.75, false);
        var lightFit = cal.RangeDevelopment;
        Assert.NotNull(lightFit);
        var lightRender = Pipeline.ProcessFrame(negative, cal);
        Assert.True(lightFit.Midtone > darkFit.Midtone + 0.10);
        Assert.Equal((darkRender.Width, darkRender.Height), (lightRender.Width, lightRender.Height));
        Assert.True(darkRender.Data.Average() > lightRender.Data.Average());
        Assert.Equal(new[] { 0.3, 0.4, 0.6 }, cal.DMinPerChannel);
    }

    [Fact]
    public void Tone_profile_and_corners_survive_project_roundtrip()
    {
        string path = Path.Combine(TestDataIsolation.Root, "range-development-" + Guid.NewGuid().ToString("N") + ".ncproj");
        var corners = ExposureRegion.Rectangle((0.2, 0.1, 0.6, 0.7));
        var developed = new ExposureRangeDevelopment(0.2, 0.5, 0.95, 1.07, 1.0, 0.94, ExposureRangeTone.Soft, 0.8, true);
        var cal = new FrameParams
        {
            AnalysisRect = corners.Bounds(),
            AnalysisCorners = corners,
            RangeDevelopment = developed,
            LockRangeFilmBase = true,
        };
        Project.Save(path, new Project.Data { Frames = [new() { SourcePath = "synthetic.RW2", Params = cal }] });
        Assert.Equal(6, JsonNode.Parse(File.ReadAllText(path))!["version"]!.GetValue<int>());
        var saved = Project.Load(path).Frames.Single().Params;
        Assert.Equal(developed, saved.RangeDevelopment);
        Assert.Equal(corners, saved.AnalysisCorners);
        Assert.True(saved.LockRangeFilmBase);
        Assert.Equal(developed, saved.Clone().RangeDevelopment);
        cal.RangeDevelopment = developed with { CompressChroma = true };
        var project = new Project.Data { Frames = [new() { SourcePath = "synthetic.RW2", Params = cal }] };
        project.Meta.CropPresetIndex = 8;
        Project.Save(path, project);
        Assert.Equal(7, JsonNode.Parse(File.ReadAllText(path))!["version"]!.GetValue<int>());
        var reopened = Project.Load(path);
        Assert.Equal(8, reopened.Meta.CropPresetIndex);
        Assert.Equal(cal.RangeDevelopment, reopened.Frames.Single().Params.RangeDevelopment);
    }

    [Fact]
    public void Classic_and_hybrid_preserve_classic_exposure_rules_for_a_neutral_gradient()
    {
        var image = DensityImage(100, 100, (x, y) => 1 + y * .2);
        ExposureRangeDevelopment Fit(ExposureRangeMethod method) =>
            ExposureRangeDevelopment.Fit(image, null, ExposureRangeTone.Natural, .75, false, method)!;
        var classic = Fit(ExposureRangeMethod.Classic);
        var hybrid = Fit(ExposureRangeMethod.ClassicToneProtectedColor);
        Assert.Equal(1.101, classic.Midtone, 3);
        Assert.InRange(classic.Shadow, .834149, .834151);
        Assert.True(classic.HasNeutralEvidence);
        Assert.False(classic.CompressChroma);
        Assert.Equal(classic.Midtone, hybrid.Midtone);
        Assert.False(hybrid.HasNeutralEvidence);
        Assert.True(hybrid.CompressChroma);
        Assert.True(Fit(ExposureRangeMethod.Protected).Midtone < .92);
    }

    [Theory]
    [InlineData(false, ExposureRangeMethod.Classic)]
    [InlineData(true, ExposureRangeMethod.Protected)]
    public void Old_projects_recover_the_method_from_the_saved_fit(bool compress, ExposureRangeMethod historical)
    {
        string path = Path.Combine(TestDataIsolation.Root, Guid.NewGuid().ToString("N") + ".ncproj");
        var fit = new ExposureRangeDevelopment(.1, .7, 1.3, 1, 1, 1, ExposureRangeTone.Soft, .5, false)
            { CompressChroma = compress };
        var p = new FrameParams { RangeMethod = ExposureRangeMethod.ClassicToneProtectedColor, RangeDevelopment = fit };
        Project.Save(path, new Project.Data { Frames = [new() { SourcePath = "example.tif", Params = p }] });
        Assert.Equal(p.RangeMethod, Project.Load(path).Frames[0].Params.Clone().RangeMethod);
        var data = JsonNode.Parse(File.ReadAllText(path))!;
        data["frames"]![0]!.AsObject().Remove("range_method");
        File.WriteAllText(path, data.ToJsonString());
        var loaded = Project.Load(path).Frames[0].Params;
        Assert.Equal(historical, loaded.RangeMethod);
        Assert.Equal(fit, loaded.RangeDevelopment);
    }

    private static ImageBuffer DensityImage(int width, int height, Func<double, double, double> density)
    {
        var image = new ImageBuffer(width, height);
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            float value = (float)Math.Pow(10, density((x + 0.5) / width, (y + 0.5) / height) - FrameParams.OutputRange);
            int i = (y * width + x) * 3;
            image.Data[i] = image.Data[i + 1] = image.Data[i + 2] = value;
        }
        return image;
    }
}
