using System.Text.Json.Nodes;
using OpenRevelare.Core;
using Xunit;

namespace OpenRevelare.Tests;

public sealed class RangeNeutralTests
{
    private static readonly ExposureRegion Picture = ExposureRegion.Rectangle((.25, 0, .75, 1));
    private static readonly ExposureRegion GreyCard = ExposureRegion.Rectangle((.05, .25, .15, .45));

    private static ImageBuffer Scene(double subjectRed, double subjectBlue)
    {
        var img = new ImageBuffer(180, 140);
        for (int y = 0; y < img.Height; y++)
        for (int x = 0; x < img.Width; x++)
        {
            double d = .36 + .43 * y / (img.Height - 1);
            bool card = x < img.Width / 4;
            int i = (y * img.Width + x) * 3;
            img.Data[i] = (float)Math.Pow(10, d * (card ? 1.21 : subjectRed) - FrameParams.OutputRange);
            img.Data[i+1] = (float)Math.Pow(10, d - FrameParams.OutputRange);
            img.Data[i+2] = (float)Math.Pow(10, d * (card ? .88 : subjectBlue) - FrameParams.OutputRange);
        }
        return img;
    }

    private static ExposureRangeDevelopment Fit(ImageBuffer img, bool manual, ExposureRegion? patch, double strength = 1)
        => ExposureRangeDevelopment.Fit(img, Picture, ExposureRangeTone.Natural, strength, false,
            ExposureRangeMethod.Protected, manual, patch)!;

    [Fact]
    public void Auto_can_use_near_greys_in_a_midtone_gradient_without_bright_whites()
    {
        var img = Scene(1.035, .98);
        var auto = Fit(img, false, GreyCard);
        Assert.True(auto.HasNeutralEvidence);
        Assert.True(auto.RedGain < auto.GreenGain && auto.GreenGain < auto.BlueGain);
        Assert.Equal(auto, Fit(img, false, null));
        Assert.False(Fit(Scene(.75, 1.55), false, GreyCard).HasNeutralEvidence);
    }

    [Fact]
    public void Manual_uses_only_the_chosen_patch_even_when_it_lies_outside_the_tone_selection()
    {
        var img = Scene(.75, 1.55);
        var manual = Fit(img, true, GreyCard);
        Assert.True(manual.HasNeutralEvidence);
        Assert.Equal(1 / 1.21, manual.RedGain / manual.GreenGain, 5);
        Assert.Equal(1 / .88, manual.BlueGain / manual.GreenGain, 5);
        var off = Fit(img, true, GreyCard, 0);
        Assert.Equal((1d, 1d, 1d), (off.RedGain, off.GreenGain, off.BlueGain));
        var partial = Fit(img, true, GreyCard, .5);
        Assert.InRange(partial.RedGain, manual.RedGain, 1);
        var coloured = Fit(Scene(1.2, .85), true, GreyCard);
        Assert.Equal(manual.BlueGain, coloured.BlueGain);
    }

    [Fact]
    public void Missing_or_unusable_manual_samples_never_fall_back_to_automatic()
    {
        var img = Scene(1.035, .98);
        Assert.True(Fit(img, false, null).HasNeutralEvidence);
        var empty = Fit(img, true, null);
        Assert.False(empty.HasNeutralEvidence);
        Assert.Equal((1d,1d,1d), (empty.RedGain, empty.GreenGain, empty.BlueGain));
        for (int y = 0; y < img.Height; y++)
            Array.Clear(img.Data, y * img.Width * 3, img.Width / 4 * 3);
        Assert.Equal(empty, Fit(img, true, GreyCard));
    }

    [Fact]
    public void Mode_and_last_patch_roundtrip_for_each_frame_even_when_development_is_inactive()
    {
        string path = Path.Combine(TestDataIsolation.Root, Guid.NewGuid() + ".ncproj");
        var a = new FrameParams { RangeNeutralManual = true, RangeNeutralPatch = GreyCard };
        var b = new FrameParams { RangeNeutralPatch = Picture };
        Project.Save(path, new Project.Data { Frames = [new() { SourcePath = "a.tif", Params = a.Clone() },
            new() { SourcePath = "b.tif", Params = b.Clone() }] });
        var loaded = Project.Load(path);
        Assert.True(loaded.Frames[0].Params.RangeNeutralManual);
        Assert.Equal(GreyCard, loaded.Frames[0].Params.RangeNeutralPatch);
        Assert.False(loaded.Frames[1].Params.RangeNeutralManual);
        Assert.Equal(Picture, loaded.Frames[1].Params.RangeNeutralPatch);
        var old = JsonNode.Parse(File.ReadAllText(path))!;
        old["version"] = 8;
        old["frames"]![0]!.AsObject().Remove("range_neutral_manual");
        old["frames"]![0]!.AsObject().Remove("range_neutral_patch");
        File.WriteAllText(path, old.ToJsonString());
        var previous = Project.Load(path).Frames[0].Params;
        Assert.False(previous.RangeNeutralManual);
        Assert.Null(previous.RangeNeutralPatch);
    }
}
