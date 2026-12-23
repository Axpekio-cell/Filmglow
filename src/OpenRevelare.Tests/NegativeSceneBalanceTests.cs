using OpenRevelare.Core;
using Xunit;

namespace OpenRevelare.Tests;

public sealed class NegativeSceneBalanceTests
{
    [Fact]
    public void Dark_scene_is_lifted_within_highlight_headroom()
    {
        var dim = Frame((0.07f, 0.07f, 0.07f), (0.44f, 0.44f, 0.44f));
        var protectedHighlights = Frame((0.07f, 0.07f, 0.07f), (0.88f, 0.88f, 0.88f));
        Assert.InRange(NegativeSceneBalance.Estimate(dim).ExposureEv, 0.5, 1.1);
        Assert.Equal(0, NegativeSceneBalance.Estimate(protectedHighlights).ExposureEv);
    }

    [Fact]
    public void Neutral_evidence_corrects_consistent_cast_without_neutralising_a_blue_scene()
    {
        var mildCast = Frame((0.15f, 0.16f, 0.18f), (0.43f, 0.46f, 0.51f));
        var blue = Frame((0.06f, 0.17f, 0.31f), (0.13f, 0.40f, 0.80f));
        var whiteBalance = NegativeSceneBalance.Estimate(mildCast).WhiteBalance;
        Assert.NotNull(whiteBalance);
        Assert.True(whiteBalance[0] > whiteBalance[2]);
        Assert.Null(NegativeSceneBalance.Estimate(blue).WhiteBalance);
    }

    [Fact]
    public void Analysis_region_round_trips_without_replacing_crop()
    {
        string path = Path.Combine(TestDataIsolation.Root, "analysis-region-" + Guid.NewGuid().ToString("N") + ".ncproj");
        var frame = new FrameParams { CropRect = (0.04, 0.03, 0.91, 0.87), AnalysisRect = (0.22, 0.16, 0.63, 0.58) };
        Project.Save(path, new Project.Data { Frames = [new() { SourcePath = "source.RW2", Params = frame }] });
        FrameParams reloaded = Project.Load(path).Frames[0].Params;
        Assert.Equal(frame.CropRect, reloaded.CropRect);
        Assert.Equal(frame.AnalysisRect, reloaded.AnalysisRect);
        Assert.Equal(frame.AnalysisRect, reloaded.Clone().AnalysisRect);
    }

    [Fact]
    public void Unperforated_area_excludes_the_lamp_and_the_opaque_holder()
    {
        var frame = new ImageBuffer(150, 120);
        for (int y = 0; y < frame.Height; y++)
        for (int x = 0; x < frame.Width; x++)
        {
            float exposure = x < 15 ? 0.7f : x > 130 ? 0.001f
                : x < 27 || y < 15 || y >= 105 ? 0.24f : 0.10f;
            int i = (y * frame.Width + x) * 3;
            frame.Data[i] = frame.Data[i + 1] = frame.Data[i + 2] = exposure;
        }

        var area = NegativeSceneBalance.SuggestUnperforatedArea(frame, [0.27, 0.25, 0.20]);
        Assert.NotNull(area);
        Assert.InRange(area.Value.X, 0.15, 0.20);
        Assert.InRange(area.Value.Y, 0.09, 0.15);
        Assert.InRange(area.Value.X + area.Value.W, 0.85, 0.90);
        Assert.InRange(area.Value.Y + area.Value.H, 0.85, 0.91);
    }

    private static ImageBuffer Frame((float R, float G, float B) dark, (float R, float G, float B) light)
    {
        var frame = new ImageBuffer(80, 50);
        for (int p = 0; p < frame.PixelCount; p++)
        {
            var color = p % 5 == 0 ? light : dark;
            frame.Data[3 * p] = color.R;
            frame.Data[3 * p + 1] = color.G;
            frame.Data[3 * p + 2] = color.B;
        }
        return frame;
    }
}
