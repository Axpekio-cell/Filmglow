using Avalonia.Input;

namespace OpenRevelare.Gui.Services;

internal enum EditCommand
{
    DrawRange, FindRange, DevelopRange, ShowRange, Sprockets, Crop, AutoCrop,
    FlipH, FlipV, RotateLeft, RotateRight, SelectAll, Sync, FilmBase, Neutral,
    AutoFrame, BlackPoint, WhitePoint, StraightenH, StraightenV,
    Fit, ActualSize, ZoomIn, ZoomOut, Original, Clipping, Dust,
    AutoRoll, Highlight, GreyCard, ClearCrop, MaskPreview,
    CalibrationPanel, FinishingPanel, CompositionPanel, ResetLights, ResetTone,
}

internal sealed record EditingShortcut(EditCommand Id, string Label, Key Key = Key.None, KeyModifiers Mods = KeyModifiers.None);

internal static class EditingShortcuts
{
    internal static readonly KeyModifiers Primary = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
    internal static readonly EditingShortcut[] Commands =
    [
        new(EditCommand.DrawRange, "框选并显影", Key.R),
        new(EditCommand.FindRange, "自动选框显影", Key.R, KeyModifiers.Shift),
        new(EditCommand.DevelopRange, "重新显影", Key.B),
        new(EditCommand.ShowRange, "显示分析框", Key.B, KeyModifiers.Shift),
        new(EditCommand.Sprockets, "启用齿孔遮罩", Key.P),
        new(EditCommand.Crop, "拖框裁切", Key.C),
        new(EditCommand.AutoCrop, "自动裁切本帧", Key.C, KeyModifiers.Shift),
        new(EditCommand.FlipH, "水平翻转", Key.H),
        new(EditCommand.FlipV, "竖直翻转", Key.V),
        new(EditCommand.RotateLeft, "逆时针 90°", Key.L, KeyModifiers.Shift),
        new(EditCommand.RotateRight, "顺时针 90°", Key.L),
        new(EditCommand.SelectAll, "全选帧", Key.A, Primary),
        new(EditCommand.Sync, "同步本帧…", Key.B, Primary | KeyModifiers.Shift),
        new(EditCommand.FilmBase, "片基采样", Key.I),
        new(EditCommand.Neutral, "指定中性色", Key.I, KeyModifiers.Shift),
        new(EditCommand.AutoFrame, "自动（单张）", Key.A, KeyModifiers.Shift),
        new(EditCommand.BlackPoint, "采样黑场", Key.U),
        new(EditCommand.WhitePoint, "采样白场", Key.U, KeyModifiers.Shift),
        new(EditCommand.StraightenH, "水平拉直", Key.T),
        new(EditCommand.StraightenV, "垂直拉直", Key.T, KeyModifiers.Shift),
        new(EditCommand.Fit, "适合窗口", Key.F),
        new(EditCommand.ActualSize, "实际像素 100%", Key.D1, Primary),
        new(EditCommand.ZoomIn, "放大照片", Key.OemPlus),
        new(EditCommand.ZoomOut, "缩小照片", Key.OemMinus),
        new(EditCommand.Original, "查看原片", Key.N),
        new(EditCommand.Clipping, "过曝 / 欠曝指示", Key.J),
        new(EditCommand.Dust, "除尘"),
        new(EditCommand.AutoRoll, "自动（整卷）"),
        new(EditCommand.Highlight, "高光采样"),
        new(EditCommand.GreyCard, "灰卡采样"),
        new(EditCommand.ClearCrop, "清除裁切"),
        new(EditCommand.MaskPreview, "显示齿孔遮罩"),
        new(EditCommand.CalibrationPanel, "底片校准"),
        new(EditCommand.FinishingPanel, "成片调整"),
        new(EditCommand.CompositionPanel, "校正与构图"),
        new(EditCommand.ResetLights, "印片机光号归零"),
        new(EditCommand.ResetTone, "印片影调归零"),
    ];

    internal static string Group(EditCommand id) => id switch
    {
        EditCommand.FlipH or EditCommand.FlipV or EditCommand.RotateLeft or EditCommand.RotateRight => "旋转与镜像",
        EditCommand.Crop or EditCommand.AutoCrop or EditCommand.ClearCrop or EditCommand.StraightenH
            or EditCommand.StraightenV or EditCommand.Sprockets or EditCommand.MaskPreview => "裁切与齿孔",
        EditCommand.Fit or EditCommand.ActualSize or EditCommand.ZoomIn or EditCommand.ZoomOut
            or EditCommand.Original or EditCommand.Clipping or EditCommand.Dust => "预览与除尘",
        EditCommand.SelectAll or EditCommand.Sync or EditCommand.CalibrationPanel
            or EditCommand.FinishingPanel or EditCommand.CompositionPanel => "面板与批量操作",
        EditCommand.BlackPoint or EditCommand.WhitePoint or EditCommand.ResetLights or EditCommand.ResetTone => "成片调整",
        _ => "底片校准",
    };

    internal static string Display(string chord)
    {
        if (string.IsNullOrEmpty(chord)) return Loc.T("未分配");
        return string.Join("+", chord.Split('+').Select(token =>
        {
            if (token.Length == 2 && token[0] == 'D' && char.IsAsciiDigit(token[1])) return token[1].ToString();
            if (!Enum.TryParse<Key>(token, out var key)) return token;
            return key switch
            {
                Key.OemOpenBrackets => "[", Key.OemCloseBrackets => "]", Key.OemPlus => "=",
                Key.OemMinus => "-", Key.OemComma => ",", Key.OemPeriod => ".", Key.OemQuestion => "/",
                _ => token,
            };
        }));
    }

    internal static string Caption(EditCommand id, string label)
    {
        var binding = Binding(Commands.First(c => c.Id == id), Settings.Current.EditingKeys);
        return binding.Length == 0 ? label : $"{label}    {Display(binding)}";
    }

    internal static string Chord(Key key, KeyModifiers mods)
    {
        if (key == Key.None) return "";
        var parts = new List<string>(5);
        if (mods.HasFlag(KeyModifiers.Control)) parts.Add("Ctrl");
        if (mods.HasFlag(KeyModifiers.Meta)) parts.Add("Cmd");
        if (mods.HasFlag(KeyModifiers.Alt)) parts.Add("Alt");
        if (mods.HasFlag(KeyModifiers.Shift)) parts.Add("Shift");
        parts.Add(key.ToString());
        return string.Join("+", parts);
    }

    internal static string Binding(EditingShortcut command, IReadOnlyDictionary<string, string>? overrides)
    {
        if (overrides is not null && overrides.TryGetValue(command.Id.ToString(), out var value))
            return value;
        // A shortcut saved before this command existed owns its key on upgrade.
        var fallback = Chord(command.Key, command.Mods);
        if (fallback.Length > 0 && overrides is { Count: > 0 } && overrides.Values.Contains(fallback))
            return "";
        return fallback;
    }

    internal static EditingShortcut? Find(Key key, KeyModifiers modifiers, IReadOnlyDictionary<string,string>? overrides)
    {
        if (key == Key.None) return null;
        string chord = Chord(key, modifiers);
        return Commands.FirstOrDefault(c => Binding(c, overrides) == chord);
    }

    internal static bool CanRecord(Key key, KeyModifiers mods)
    {
        if (key is not (>= Key.A and <= Key.Z or >= Key.F1 and <= Key.F19 or >= Key.D0 and <= Key.D9
            or >= Key.NumPad0 and <= Key.NumPad9 or Key.Add or Key.Subtract
            or Key.OemOpenBrackets or Key.OemCloseBrackets or Key.OemPlus or Key.OemMinus
            or Key.OemComma or Key.OemPeriod or Key.OemQuestion))
            return false;
        if (mods == KeyModifiers.None && key is Key.G or Key.D or Key.K) return false;
        if (mods == Primary && key is Key.N or Key.O or Key.E or Key.Z or Key.Y or Key.C or Key.V or Key.OemComma
            or Key.Q or Key.W or Key.H or Key.M or Key.X or Key.S) return false;
        if (mods == (Primary | KeyModifiers.Shift) && key is Key.T or Key.Z) return false;
        return !(mods.HasFlag(KeyModifiers.Alt) && key == Key.F4);
    }
}
