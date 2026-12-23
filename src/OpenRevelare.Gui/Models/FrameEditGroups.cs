namespace OpenRevelare.Gui.Models;

[Flags]
public enum FrameEditGroups
{
    None = 0,
    Horizontal = 1,
    Vertical = 2,
    Rotation = 4,
    Crop = 8,
    Calibration = 16,
    Scene = 32,
    Range = 64,
    RangeStyle = 128,
    RangeRefit = 256,
}
