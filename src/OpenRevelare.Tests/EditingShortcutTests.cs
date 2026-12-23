using Avalonia.Input;
using OpenRevelare.Gui.Services;
using Xunit;

namespace OpenRevelare.Tests;

public sealed class EditingShortcutTests
{
    [Fact]
    public void Defaults_are_unique_recordable_and_route_back_to_their_command()
    {
        var commands = EditingShortcuts.Commands;
        Assert.Equal(Enum.GetValues<EditCommand>().Length, commands.Select(c => c.Id).Distinct().Count());
        foreach (var item in commands.Where(c => c.Key != Key.None))
        {
            Assert.True(EditingShortcuts.CanRecord(item.Key, item.Mods), item.Label);
            Assert.Same(item, EditingShortcuts.Find(item.Key, item.Mods, null));
        }
    }

    [Fact]
    public void Saved_mirror_key_wins_over_new_fit_default_and_clearing_is_explicit()
    {
        var keys = new Dictionary<string, string> { ["FlipH"] = "F", ["RotateLeft"] = "" };
        Assert.Equal(EditCommand.FlipH, EditingShortcuts.Find(Key.F, KeyModifiers.None, keys)?.Id);
        Assert.Null(EditingShortcuts.Find(Key.H, KeyModifiers.None, keys));
        Assert.Null(EditingShortcuts.Find(Key.L, KeyModifiers.Shift, keys));
        Assert.Null(EditingShortcuts.Find(Key.None, KeyModifiers.None, keys));
        Assert.Equal("", EditingShortcuts.Binding(EditingShortcuts.Commands.Single(x => x.Id == EditCommand.Fit), keys));
        keys.Clear();
        Assert.Equal(EditCommand.Fit, EditingShortcuts.Find(Key.F, KeyModifiers.None, keys)?.Id);
        Assert.Equal(EditCommand.RotateLeft, EditingShortcuts.Find(Key.L, KeyModifiers.Shift, keys)?.Id);
    }

    [Fact]
    public void Reserved_accelerators_are_rejected_and_display_labels_leave_storage_intact()
    {
        Assert.False(EditingShortcuts.CanRecord(Key.OemComma, EditingShortcuts.Primary));
        Assert.False(EditingShortcuts.CanRecord(Key.K, KeyModifiers.None));
        Assert.False(EditingShortcuts.CanRecord(Key.Escape, KeyModifiers.None));
        Assert.True(EditingShortcuts.CanRecord(Key.NumPad1, KeyModifiers.Alt));
        Assert.Equal("Cmd+1", EditingShortcuts.Display(EditingShortcuts.Chord(Key.D1, KeyModifiers.Meta)));
        Assert.Equal("Shift+[", EditingShortcuts.Display(EditingShortcuts.Chord(Key.OemOpenBrackets, KeyModifiers.Shift)));
        Assert.Equal("", EditingShortcuts.Chord(Key.None, KeyModifiers.None));
    }
}
