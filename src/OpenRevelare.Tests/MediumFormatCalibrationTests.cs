using System.Text.Json.Nodes;
using OpenRevelare.Core;
using Xunit;

namespace OpenRevelare.Tests;

public sealed class MediumFormatCalibrationTests
{
    private static MediumFormatCalibration.Frame Negative(double red = 1.10, double blue = .80,
        bool flat = false, float border = .98f, double baseScale = 1)
    {
        var image = new ImageBuffer(160, 120);
        var picture = new ExposureRegion(new(.5, .05), new(.8, .50), new(.5, .95), new(.2, .50));
        double[] filmBase = [.42 * baseScale, .33 * baseScale, .15 * baseScale];
        double[] response = [red, 1, blue];
        Array.Fill(image.Data, border);
        for (int y = 0; y < image.Height; y++)
        for (int x = 0; x < image.Width; x++)
        {
            if (!picture.Contains((x + .5) / image.Width, (y + .5) / image.Height)) continue;
            double density = flat ? .58 : .11 + 1.2 * y / image.Height;
            for (int c = 0; c < 3; c++)
                image.Data[(y * image.Width + x) * 3 + c] = (float)(filmBase[c] * Math.Pow(10, -density * response[c]));
        }
        return new(image, picture, filmBase);
    }

    [Fact]
    public void Film_base_exposure_and_adjacent_frames_do_not_leak_into_the_scene_white()
    {
        var reference = MediumFormatCalibration.Estimate([Negative(), Negative()]);
        var changed = MediumFormatCalibration.Estimate([Negative(border: .002f, baseScale: .5), Negative(border: .3f, baseScale: .25)]);
        Assert.NotNull(reference);
        Assert.NotNull(changed);
        for (int c = 0; c < 3; c++) Assert.Equal(reference.Density[c], changed.Density[c], 6);
        Assert.InRange(reference.Density[2] / reference.Density[1], .80, .84);
        Assert.InRange(reference.Density[0] / reference.Density[1], 1.07, 1.11);
    }

    [Fact]
    public void A_coloured_outlier_cannot_white_balance_the_roll()
    {
        MediumFormatCalibration.Frame[] frames = [Negative(), Negative(), Negative(), Negative(red: .66, blue: 1.05)];
        var result = MediumFormatCalibration.Estimate(frames);
        var reversed = MediumFormatCalibration.Estimate(frames.Reverse().ToList());
        Assert.NotNull(result);
        Assert.NotNull(reversed);
        Assert.Equal(result.Density, reversed.Density);
        Assert.Equal(3, result.EffectiveFrames);
        Assert.InRange(result.RepresentativeFrame, 0, 2);
        Assert.InRange(result.Density[2] / result.Density[1], .80, .84);
    }

    [Fact]
    public void Insufficient_scene_evidence_cannot_set_the_white_point()
    {
        Assert.Null(MediumFormatCalibration.Estimate([Negative(flat: true)]));
        Assert.Null(MediumFormatCalibration.Estimate([Negative(red: 1.9, blue: .45)]));
        Assert.Null(MediumFormatCalibration.Estimate([Negative(), Negative(flat: true)]));
    }

    [Fact]
    public void A_single_scene_has_less_colour_authority_than_a_roll()
    {
        var one = MediumFormatCalibration.Estimate([Negative()]);
        var roll = MediumFormatCalibration.Estimate([Negative(), Negative(), Negative()]);
        Assert.NotNull(one);
        Assert.NotNull(roll);
        Assert.True(one.Confidence < roll.Confidence);
        Assert.True(one.Density[2] / one.Density[1] > roll.Density[2] / roll.Density[1]);
    }

    [Fact]
    public void New_tone_curves_and_the_roll_workflow_roundtrip_independently_of_the_algorithm()
    {
        var historic = new ExposureRangeDevelopment(.12, .71, 1.3, 1, 1, 1, ExposureRangeTone.Soft, .75, false);
        var soft = historic with { ExpandedTone = true };
        var crisp = soft with { Tone = ExposureRangeTone.Crisp };
        Assert.True(soft.Curve().MiddleStart > historic.Curve().MiddleStart);
        Assert.True(crisp.Curve().MiddleStart < historic.Curve().MiddleStart);
        Assert.True(crisp.Curve().HighlightSlope > soft.Curve().HighlightSlope);
        var data = new Project.Data { Frames = [new() { SourcePath = "example.RW2", Params = new()
            { RangeMethod = ExposureRangeMethod.Classic, RangeDevelopment = soft } }] };
        data.Meta.MediumFormatCalibration = true;
        string path = Path.Combine(TestDataIsolation.Root, Guid.NewGuid() + ".ncproj");
        Project.Save(path, data);
        Assert.Equal(8, JsonNode.Parse(File.ReadAllText(path))!["version"]!.GetValue<int>());
        var loaded = Project.Load(path);
        Assert.True(loaded.Meta.MediumFormatCalibration);
        Assert.Equal(ExposureRangeMethod.Classic, loaded.Frames[0].Params.RangeMethod);
        Assert.Equal(soft, loaded.Frames[0].Params.RangeDevelopment);
    }
}
