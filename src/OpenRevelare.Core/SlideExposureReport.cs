namespace OpenRevelare.Core;

/// <summary>Sampled, pre-white-balance linear RAW readings. A near-white code is evidence of
/// limited capture headroom, not a claim that every underlying CFA sample was clipped.</summary>
public sealed record SlideExposureReport(long Samples, double[] NearWhiteFraction, double DarkFraction)
{
    public string Description => CoreText.F($"成像区 RAW 抽样 {Samples:N0} 点\n近饱和 R {NearWhiteFraction[0]:P2} / G {NearWhiteFraction[1]:P2} / B {NearWhiteFraction[2]:P2}\n低信号 {DarkFraction:P2} · 暗部请结合 100% 预览检查噪声");

    public static SlideExposureReport Read(string path, ExposureRegion region, CancellationToken cancellation)
    {
        using var reader = RawDecode.OpenWindowReader(path, RawDecode.RawBackend.LibRaw, RawDecode.FbddMode.Off);
        var bounds = region.Bounds();
        int left = Math.Clamp((int)(bounds.X * reader.Width), 0, reader.Width - 1);
        int right = Math.Clamp((int)Math.Ceiling((bounds.X + bounds.W) * reader.Width), left + 1, reader.Width);
        int top = Math.Clamp((int)(bounds.Y * reader.Height), 0, reader.Height - 1);
        int bottom = Math.Clamp((int)Math.Ceiling((bounds.Y + bounds.H) * reader.Height), top + 1, reader.Height);
        long count = 0, dark = 0;
        var bright = new long[3];
        for (int y = top; y < bottom; y += 192)
        {
            cancellation.ThrowIfCancellationRequested();
            var strip = reader.Read(left, y, right - left, Math.Min(192, bottom - y));
            for (int sy = 0; sy < strip.Height; sy += 4)
            for (int x = 0; x < strip.Width; x += 4)
            {
                if (!region.Contains((left + x + .5) / reader.Width, (y + sy + .5) / reader.Height)) continue;
                int i = (sy * strip.Width + x) * 3;
                if (!float.IsFinite(strip.Data[i] + strip.Data[i + 1] + strip.Data[i + 2])) continue;
                count++;
                for (int c = 0; c < 3; c++) if (strip.Data[i + c] >= .995) bright[c]++;
                if (Math.Max(strip.Data[i], Math.Max(strip.Data[i + 1], strip.Data[i + 2])) < .003) dark++;
            }
        }
        if (count == 0) throw new InvalidDataException(CoreText.T("成像区内没有可用 RAW 样本。"));
        return new(count, bright.Select(n => (double)n / count).ToArray(), (double)dark / count);
    }
}
