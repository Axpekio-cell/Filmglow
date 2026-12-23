using System.Reflection;
using System.Text.Json.Nodes;
using OpenRevelare.ColorManagement;
using OpenRevelare.Core;
using OpenRevelare.Gui.Models;
using OpenRevelare.Gui.Services;
using OpenRevelare.Gui.ViewModels;
using Xunit;

namespace OpenRevelare.Tests;

public sealed class PrinterLightsTests
{
    [Theory]
    [InlineData(8, 0, 0, 0, 0)]
    [InlineData(0, 8, 0, 0, 1)]
    [InlineData(0, 0, 8, 0, 2)]
    [InlineData(0, 0, 0, 8, -1)]
    public void CMY_reduce_the_complementary_channel_and_D_reduces_all(int c, int m, int y, int d, int channel)
    {
        float[] pixels = [.2f, .2f, .2f];
        OutputRender.Convert(pixels, ColorSpaces.Srgb, ColorPipeline.Working, GamutMapping.PreserveExtended);
        new PrinterLights(c, m, y, d).Apply(pixels, false);
        OutputRender.Convert(pixels, ColorPipeline.Working, ColorSpaces.Srgb, GamutMapping.PreserveExtended);
        for (int i = 0; i < 3; i++)
            Assert.InRange(Math.Abs(pixels[i] - .2 * Math.Pow(10, i == channel || channel == -1 ? -.2 : 0)), 0, 1e-6);
    }

    [Fact]
    public void Zero_is_bit_exact_and_opposite_lights_cancel_without_clipping_extended_values()
    {
        float[] pixels = [-.04f, .6f, 2.4f];
        float[] original = (float[])pixels.Clone();
        default(PrinterLights).Apply(pixels, false);
        Assert.Equal(original, pixels);
        new PrinterLights(5, -8, 3, 4).Apply(pixels, false);
        new PrinterLights(-5, 8, -3, -4).Apply(pixels, false);
        for (int i = 0; i < 3; i++) Assert.InRange(Math.Abs(pixels[i] - original[i]), 0, 1e-5);
        float[] mono = [.2f, .2f, .2f];
        var expected = (float[])mono.Clone();
        new PrinterLights(20, -20, 10, 0).Apply(mono, true);
        Assert.Equal(expected, mono);
    }

    [Theory]
    [InlineData(ColorPipelineVersion.LegacyV1, false, 0)]
    [InlineData(ColorPipelineVersion.LegacyV1, true, 0)]
    [InlineData(ColorPipelineVersion.LegacyV1, true, 1)]
    [InlineData(ColorPipelineVersion.LegacyV1, true, 2)]
    [InlineData(ColorPipelineVersion.ManagedV2, true, 0)]
    [InlineData(ColorPipelineVersion.ManagedV2, true, 1)]
    [InlineData(ColorPipelineVersion.ManagedV2, true, 2)]
    [InlineData(ColorPipelineVersion.ManagedV2, true, 3)]
    public void Preview_region_and_prepared_delivery_apply_the_same_lights_once(ColorPipelineVersion version, bool display, int film)
    {
        var source = Source();
        var p = new FrameParams
        {
            PrinterLights = new(4, -2, 3, 2), DisplayReferredStage2 = display,
            IsPositiveFilm = film == 1, QuarterTurns = 1, FlipH = true,
        };
        if (film == 3) p.HdrPeakNits = 1000;
        if (film == 2)
        {
            p.NeutralNegativeEnabled = true;
            p.NeutralNegative = NeutralNegativeDevelopment.Fit(source.Pixels,
                ExposureRegion.Rectangle((0, 0, 1, 1)), new double[,] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } });
            Assert.NotNull(p.NeutralNegative);
        }
        using var cmm = new LittleCmsEngine();
        var full = Pipeline.Render(source, p, version, cmm);
        var region = RegionRender.Render(source, p, new RegionRender.Roi(0, 0, 1, 1), version, cmm).Frame;
        var prepared = Pipeline.RenderPreparedFilm(Pipeline.PrepareFilm(source, p), p, version, cmm);
        for (int i = 0; i < full.Pixels.Data.Length; i++)
        {
            Assert.InRange(Math.Abs(full.Pixels.Data[i] - region.Pixels.Data[i]), 0, 1e-5);
            Assert.InRange(Math.Abs(full.Pixels.Data[i] - prepared.Pixels.Data[i]), 0, 1e-5);
        }
        var noLights = p.Clone(); noLights.PrinterLights = default;
        Assert.False(full.Pixels.Data.AsSpan().SequenceEqual(Pipeline.Render(source, noLights, version, cmm).Pixels.Data));
        p.OutputIntent = noLights.OutputIntent = OutputIntent.None;
        Assert.Equal(Pipeline.Render(source, p, version, cmm).Pixels.Data,
            Pipeline.Render(source, noLights, version, cmm).Pixels.Data);
    }

    [Fact]
    public void A_saved_inactive_grade_retains_its_lights_and_requires_the_new_schema()
    {
        string file = Path.Combine(TestDataIsolation.Root, Guid.NewGuid() + ".ncproj");
        try
        {
            var p = new FrameParams { PrinterLights = new(4, -3, 2, 1) };
            NegativeGradeState.SelectMode(p, true);
            p.NeutralNegative = NeutralNegativeDevelopment.Fit(Source().Pixels,
                ExposureRegion.Rectangle((0, 0, 1, 1)), new double[,] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } });
            Assert.True(p.PrinterLights.IsIdentity);
            Project.Save(file, new Project.Data { Frames = [new() { SourcePath = "/test.tif", Params = p }] });
            Assert.Equal(11, JsonNode.Parse(File.ReadAllText(file))!["version"]!.GetValue<int>());
            var restored = Project.Load(file).Frames[0].Params;
            NegativeGradeState.SelectMode(restored, false);
            Assert.Equal(new(4, -3, 2, 1), restored.PrinterLights);
            NegativeGradeState.SelectMode(restored, true);
            Assert.True(restored.PrinterLights.IsIdentity);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void Colour_and_density_follow_the_corresponding_scene_sync_groups_and_reset()
    {
        using var vm = new MainViewModel();
        vm.Sync.SceneWb = true; vm.Sync.SceneExposure = false; vm.Sync.SceneTone = false; vm.Sync.SceneCurves = false;
        var source = new FrameParams { PrinterLights = new(4, -2, 3, 8) };
        var target = new FrameParams { PrinterLights = new(1, 1, 1, -5) };
        var method = typeof(MainViewModel).GetMethod("CopyGroups", BindingFlags.NonPublic | BindingFlags.Instance)!;
        method.Invoke(vm, [source, target, false, true]);
        Assert.Equal(new(4, -2, 3, -5), target.PrinterLights);
        vm.Sync.SceneWb = false; vm.Sync.SceneExposure = true;
        target.PrinterLights = new(1, 2, 3, -5);
        method.Invoke(vm, [source, target, false, true]);
        Assert.Equal(new(1, 2, 3, 8), target.PrinterLights);
        var frame = new RollFrame("missing.tif") { Params = target };
        Assert.True(frame.HasSceneEdits);
        RollFrame.ResetScene(target);
        Assert.False(frame.HasSceneEdits);
    }

    [Fact]
    public void Printer_edits_reuse_physical_preparation_but_change_the_finished_pixels()
    {
        using var cmm = new LittleCmsEngine();
        var cache = new FilmPreviewCache(() => 4L << 30);
        var source = Source(); var p = new FrameParams { PrinterLights = new(1, 0, 0, 0) };
        var a = cache.Render(source, p, ColorPipelineVersion.ManagedV2, cmm, default);
        p.PrinterLights = new(5, 0, 0, 0);
        var b = cache.Render(source, p, ColorPipelineVersion.ManagedV2, cmm, default);
        Assert.Equal(1, cache.Preparations);
        Assert.Equal(1, cache.Hits);
        Assert.False(a.Pixels.Data.AsSpan().SequenceEqual(b.Pixels.Data));
    }

    private static WorkingFrame Source()
    {
        var image = new ImageBuffer(180, 120);
        for (int i = 0; i < image.Data.Length; i += 3)
        {
            float value = .015f + .65f * ((i / 3) % 180) / 180;
            image.Data[i] = value; image.Data[i + 1] = value * .7f; image.Data[i + 2] = value * .45f;
        }
        var encoding = new UncharacterizedPixelEncoding(CaptureKind.Synthetic, "printer-test",
            CompatibilityPolicy.LegacyTreatNumbersAsWorking, TransferState.Unknown, NumericRange.Extended);
        return new WorkingFrame(image, WorkingSpaceId.LinearAcesCgV1, WorkingAdmission.LegacyUncharacterizedPassthrough,
            new SourceDescriptor("printer-test", "printer-test", encoding, "test"));
    }
}
