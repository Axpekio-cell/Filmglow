using System.Text.Json;
using OpenRevelare.Core;
using OpenRevelare.Gui.Models;
using OpenRevelare.Gui.Services;
using Xunit;

namespace OpenRevelare.Tests;

public sealed class CaptureDeviceLibraryTests
{
    [Fact]
    public void Device_corrections_follow_matching_frames_and_sync_without_rewriting_exposures()
    {
        var camera = new CaptureDevice { Make = "Nikon", Model = "FM2" };
        var lens = new CaptureDevice { Make = "Nikon", Model = "50", SerialNumber = "1" };
        var other = lens with { SerialNumber = "2" };
        var next = lens with { Model = "50mm f/1.8" };
        var editor = new RollFilmCaptureEditor(3);
        editor.Update(0, new() { Camera = camera, Lens = lens, Iso = "400" });
        editor.SetSync(1, true, false);
        editor.Update(1, new() { Camera = camera, Lens = other, Iso = "200" });
        editor.ReplaceDevice(true, lens, next);
        Assert.Equal(next, editor.Get(2).Lens);
        Assert.Equal(other, editor.Get(1).Lens);
        Assert.Equal("400", editor.Get(0).Iso);
        editor.ReplaceDevice(true, next, new());
        editor.SetSync(1, true, true);
        Assert.All(editor.Snapshot(), f => { Assert.True(f.Lens.IsEmpty); Assert.Equal(camera, f.Camera); });
        Assert.Equal("200", editor.Get(1).Iso);
    }

    [Fact]
    public void Roll_suggestions_preserve_recent_values_and_deduplicate_the_catalog()
    {
        Assert.Equal(new[] { "Pentacon 6", "FM2", "F3" }, RollHistory.Values(
            [" Pentacon 6 ", "", "FM2"], ["fm2", "F3", "  "]));
        var model = new Settings.Model { RollFilms = ["Lucky C200"], BottomFilmRail = true };
        var loaded = JsonSerializer.Deserialize<Settings.Model>(JsonSerializer.Serialize(model))!;
        Assert.True(loaded.BottomFilmRail);
        Assert.Equal("Lucky C200", Assert.Single(loaded.RollFilms));
        Assert.Empty(loaded.RollCameras);
        Assert.False(JsonSerializer.Deserialize<Settings.Model>("{}")!.BottomFilmRail);
    }

    [Fact]
    public void Bodies_and_lenses_are_independent_and_duplicates_are_normalized()
    {
        var cameras = new List<CaptureDevice>();
        var lenses = new List<CaptureDevice>();
        CaptureDeviceLibrary.Remember(cameras, new() { Make = " Nikon ", Model = " FM2 " });
        CaptureDeviceLibrary.Remember(cameras, new() { Make = "Nikon", Model = "FM2" });
        CaptureDeviceLibrary.Remember(cameras, new() { Make = "Nikon", Model = "FM2", SerialNumber = "Second body" });
        CaptureDeviceLibrary.Remember(lenses, new() { Make = "Nikkor", Model = "50mm f/1.8" });
        CaptureDeviceLibrary.Remember(lenses, new());
        Assert.Equal(2, cameras.Count);
        Assert.Single(lenses);
        Assert.All(cameras, d => Assert.Equal(d.Model.Trim(), d.Model));
    }

    [Fact]
    public void Device_history_persists_but_film_exposure_and_date_do_not_become_next_export_defaults()
    {
        var model = new Settings.Model
        {
            FilmCameras = [new CaptureDevice { Make = "Nikon", Model = "FM2" }],
            FilmLenses = [new CaptureDevice { Make = "Nikkor", Model = "50mm f/1.8" }],
            Export = new ExportOptions { FilmCapture = new FilmCaptureMetadata
            {
                Iso = "400", DateTimeOriginal = "2026-10-16 12:34:56", ExposureTime = "1/125",
            } },
        };
        string json = JsonSerializer.Serialize(model);
        var restored = JsonSerializer.Deserialize<Settings.Model>(json)!;
        Assert.Equal("FM2", Assert.Single(restored.FilmCameras).Model);
        Assert.Equal("50mm f/1.8", Assert.Single(restored.FilmLenses).Model);
        Assert.Null(restored.Export.FilmCapture);
        Assert.True(restored.Export.KeepSourceExif);
        Assert.DoesNotContain("2026-10-16 12:34:56", json);
    }

    [Theory]
    [InlineData("-1", "", "")]
    [InlineData("400", "1/0", "")]
    [InlineData("400", "1/125", "2026-99-99")]
    public void Invalid_capture_values_are_rejected_before_export(string iso, string shutter, string date)
        => Assert.Throws<FormatException>(() => new FilmCaptureMetadata
        { Iso = iso, ExposureTime = shutter, DateTimeOriginal = date }.Validate());
}
