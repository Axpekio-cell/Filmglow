using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia.Platform;
using OpenRevelare.Core;
using OpenRevelare.Gui.Services;
using Xunit;

namespace OpenRevelare.Tests;

public class PianguangIndexTests
{
    [Fact]
    public void History_hides_old_catalog_spellings_across_restarts_without_changing_rolls()
    {
        var settings = new Settings.Model { RollCameras = [" camera "], RollLabs = ["camera"] };
        var catalog = new[] { new Catalog.Roll { CameraBody = "Camera", FilmStock = "color", DevLab = "camera" } };
        RollHistory.Change(settings, RollField.Camera, "Camera", "Correct");
        RollHistory.Change(settings, RollField.Film, "color", null);
        settings = JsonSerializer.Deserialize<Settings.Model>(JsonSerializer.Serialize(settings))!;
        Assert.Equal("Correct", Assert.Single(RollHistory.Choices(RollField.Camera, settings, catalog)));
        Assert.Equal("camera", Assert.Single(RollHistory.Choices(RollField.Lab, settings, catalog)));
        Assert.Empty(RollHistory.Choices(RollField.Film, settings, catalog));
        Assert.Equal("Camera", catalog[0].CameraBody);
        Assert.Equal("color", catalog[0].FilmStock);
        RollHistory.Change(settings, RollField.Film, null, "Color");
        Assert.Equal("Color", Assert.Single(RollHistory.Choices(RollField.Film, settings, catalog)));
    }

    [Fact]
    public void Index_rotates_only_the_portrait_copy_without_cutting_pixels()
    {
        var original = new ImageBuffer(2, 3, Enumerable.Range(0, 18).Select(i => (float)i).ToArray());
        var cell = SheetComposer.IndexCell(original);
        Assert.Equal((3, 2), (cell.Width, cell.Height));
        Assert.Equal(12f, cell.Data[0]);
        Assert.Equal(0f, cell.Data[6]);
        Assert.Equal(0f, original.Data[0]);
        Assert.Equal(original.Data.Order(), cell.Data.Order());
        Assert.Same(cell, SheetComposer.IndexCell(cell));
        var square = new ImageBuffer(3, 3);
        Assert.Same(square, SheetComposer.IndexCell(square));
        var options = SheetComposer.GalleryIndex(SheetStyle.Light);
        Assert.Equal(SheetOrientation.Landscape, options.Orientation);
        Assert.Equal(SheetAspect.ThreeTwo, options.Aspect);
    }

    [Fact]
    public void Index_preserves_square_frames_despite_crop_rounding_or_format_variants()
    {
        var crop = new ImageBuffer(831, 832);
        Assert.Same(crop, SheetComposer.IndexCell(crop));
        var portrait = new ImageBuffer(80, 100);
        foreach (string format in new[] { "120 (6x6)", "６ × ６", "66", "6X6" })
            Assert.Same(portrait, SheetComposer.IndexCell(portrait, SheetComposer.IsSquareFormat(format)));
        foreach (string? format in new[] { "120 (6x7)", "135", null })
            Assert.Equal(100, SheetComposer.IndexCell(portrait, SheetComposer.IsSquareFormat(format)).Width);
    }

    [Fact]
    public void Japanese_resources_cover_all_keys_and_preserve_format_arguments()
    {
        var loader = new StandardAssetLoader(typeof(OpenRevelare.Gui.Views.ImportDialog).Assembly);
        Dictionary<string,string> Read(string lang)
        {
            using var stream = loader.Open(new Uri($"avares://OpenRevelare/Assets/i18n/{lang}.json"));
            return JsonSerializer.Deserialize<Dictionary<string,string>>(stream)!;
        }
        var japanese = Read("ja");
        var english = Read("en");
        Assert.Equal(english.Keys.Order(), japanese.Keys.Order());
        static string[] Arguments(string text) => Regex.Matches(text, @"\{\d+[^{}]*\}")
            .Select(m => m.Value).Order().ToArray();
        foreach (var (key, text) in japanese)
        {
            Assert.False(string.IsNullOrWhiteSpace(text));
            Assert.Equal(Arguments(english[key]), Arguments(text));
        }
        Assert.Equal("現像所", japanese["冲洗店"]);
        Assert.Equal("ロール情報の管理", japanese["卷信息管理"]);
        Assert.Equal("テザー撮影", japanese["联机翻拍"]);
        Assert.Equal("このロールに追加", japanese["加入当前卷"]);
        Assert.Equal("見本", japanese["样片"]);
    }
}
