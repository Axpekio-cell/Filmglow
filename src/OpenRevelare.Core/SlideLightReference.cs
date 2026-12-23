namespace OpenRevelare.Core;

/// <summary>Camera-native white-balance ratios measured from a blank transmission light.</summary>
public sealed record SlideLightReference(string Name, string Camera, double[] Gains)
{
    public bool IsValid => !string.IsNullOrWhiteSpace(Name) && Gains is { Length: 3 }
        && Gains.All(g => double.IsFinite(g) && g is >= .05 and <= 20);

    public SlideLightReference Copy() => this with { Gains = (double[])Gains.Clone() };

    public static SlideLightReference Measure(ImageBuffer image, string name, string camera)
    {
        var centre = Geometry.ApplyCrop(Resample.Box(image, 700), (.15, .15, .7, .7));
        var channels = new[] { new List<float>(), new List<float>(), new List<float>() };
        int clipped = 0;
        for (int i = 0; i < centre.Data.Length; i += 3)
        {
            if (!float.IsFinite(centre.Data[i] + centre.Data[i + 1] + centre.Data[i + 2]))
                throw new ArgumentException(CoreText.T("光源参考包含无效像素。"));
            if (centre.Data[i] >= .98 || centre.Data[i + 1] >= .98 || centre.Data[i + 2] >= .98) clipped++;
            for (int c = 0; c < 3; c++) channels[c].Add(centre.Data[i + c]);
        }
        if (clipped > centre.PixelCount * .001)
            throw new ArgumentException(CoreText.T("光源参考接近过曝，请降低翻拍曝光后重新拍摄空灯板。"));
        var middle = new double[3];
        for (int c = 0; c < 3; c++)
        {
            channels[c].Sort();
            middle[c] = channels[c][channels[c].Count / 2];
            if (middle[c] < .005 || channels[c][channels[c].Count * 9 / 10] >
                Math.Max(.01, channels[c][channels[c].Count / 10]) * 1.8)
                throw new ArgumentException(CoreText.T("光源参考偏暗或不均匀，请使用曝光适中、无遮挡的空灯板 RAW。"));
        }
        var result = new SlideLightReference(name.Trim(), camera, [middle[1] / middle[0], 1, middle[1] / middle[2]]);
        if (!result.IsValid) throw new ArgumentException(CoreText.T("光源参考的通道比例超出可用范围。"));
        return result;
    }
}

public enum PositiveViewingMode { Original, HighlightProtection, ShadowEnhancement }
