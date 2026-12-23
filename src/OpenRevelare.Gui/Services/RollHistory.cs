using OpenRevelare.Gui.Models;

namespace OpenRevelare.Gui.Services;

internal enum RollField { Camera, Film, Lab }

internal static class RollHistory
{
    internal static List<string> Values(IEnumerable<string>? recent, IEnumerable<string> existing) =>
        (recent ?? []).Concat(existing).Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static List<string> Recent(Settings.Model s, RollField field) => field switch
    {
        RollField.Camera => s.RollCameras,
        RollField.Film => s.RollFilms,
        _ => s.RollLabs,
    };

    private static void SetRecent(Settings.Model s, RollField field, List<string> values)
    {
        switch (field)
        {
            case RollField.Camera: s.RollCameras = values; break;
            case RollField.Film: s.RollFilms = values; break;
            default: s.RollLabs = values; break;
        }
    }

    private static List<string> Visible(Settings.Model s, RollField field, IEnumerable<string> all)
    {
        var hidden = new HashSet<string>(s.HiddenRollValues.GetValueOrDefault(field.ToString()) ?? [],
            StringComparer.OrdinalIgnoreCase);
        return all.Where(v => !hidden.Contains(v)).ToList();
    }

    internal static List<string> Choices(RollField field, Settings.Model? settings = null,
        IEnumerable<Catalog.Roll>? catalog = null)
    {
        var s = settings ?? Settings.Current;
        var old = (catalog ?? Catalog.Rolls).OrderByDescending(r => r.LastOpenedAt)
            .Select(r => field switch { RollField.Camera => r.CameraBody, RollField.Film => r.FilmStock, _ => r.DevLab });
        return Visible(s, field, Values(Recent(s, field), old));
    }

    // Old rolls keep their own metadata. Suppress the removed spelling even if the
    // user later edits another field on a roll that still contains it.
    internal static void Change(Settings.Model s, RollField field, string? previous, string? replacement)
    {
        var hidden = Values(s.HiddenRollValues.GetValueOrDefault(field.ToString()), []);
        if (previous != null) hidden = Values([previous], hidden);
        if (replacement != null) hidden.RemoveAll(v => string.Equals(v, replacement.Trim(), StringComparison.OrdinalIgnoreCase));
        s.HiddenRollValues[field.ToString()] = hidden;
        SetRecent(s, field, Visible(s, field, Values([replacement ?? ""], Recent(s, field) ?? [])));
    }

    internal static bool SaveChange(RollField field, string? previous, string? replacement)
    {
        var s = Settings.Current;
        var saved = Recent(s, field);
        var old = s.HiddenRollValues;
        s.HiddenRollValues = new(old);
        Change(s, field, previous, replacement);
        if (Settings.TrySave()) return true;
        SetRecent(s, field, saved);
        s.HiddenRollValues = old;
        return false;
    }

    internal static void Remember(RollNotes notes)
    {
        var s = Settings.Current;
        void Add(RollField f, string value) =>
            SetRecent(s, f, Visible(s, f, Values([value], Recent(s, f) ?? [])));
        Add(RollField.Camera, notes.CameraBody);
        Add(RollField.Film, notes.FilmStock);
        Add(RollField.Lab, notes.DevLab);
        Settings.Save();
    }
}
