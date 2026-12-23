namespace OpenRevelare.Core;

public enum ExposureRangeMethod { Protected, Classic, ClassicToneProtectedColor }

public enum ExposureRangeTone { Natural, Soft, Crisp }

/// <summary>Four tone anchors, including the measured film base at zero density.</summary>
public sealed record ExposureRangeDevelopment(double Shadow, double Midtone, double Highlight,
    double RedGain, double GreenGain, double BlueGain, ExposureRangeTone Tone, double ColorStrength,
    bool HasNeutralEvidence)
{
    public bool ExpandedTone { get; init; }
    public bool CompressChroma { get; init; }

    public bool IsValid => double.IsFinite(Shadow) && double.IsFinite(Midtone) && double.IsFinite(Highlight)
        && Shadow >= 0.025 && Midtone - Shadow >= 0.044 && Highlight - Midtone >= 0.044 && Highlight <= 4
        && GainIsValid(RedGain) && GainIsValid(GreenGain) && GainIsValid(BlueGain) && Enum.IsDefined(Tone)
        && ColorStrength >= 0 && ColorStrength <= 1;

    private static bool GainIsValid(double gain) => gain >= 0.70 && gain <= 1.40;

    /// <summary>Prepare the three tone segments and the reserved slope above diffuse highlights.</summary>
    internal (double ShadowSlope, double MiddleSlope, double HighlightSlope, double MiddleStart, double HighlightStart) Curve()
    {
        (double low, double mid, double high) = Tone switch
        {
            ExposureRangeTone.Soft when ExpandedTone => (0.215, 0.78, 1.055),
            ExposureRangeTone.Crisp when ExpandedTone => (0.045, 0.80, 1.355),
            ExposureRangeTone.Soft => (0.145, 0.740, 1.135),
            ExposureRangeTone.Crisp => (0.064, 0.805, 1.272),
            _ => (0.100, 0.758, 1.195),
        };
        return (low / Shadow, (mid - low) / (Midtone - Shadow),
            (high - mid) / (Highlight - Midtone), low, mid);
    }

    /// <summary>Fit to ungraded positive pixels in the selected rectangle or quadrilateral.</summary>
    public static ExposureRangeDevelopment? Fit(ImageBuffer positive, ExposureRegion? region,
        ExposureRangeTone tone, double strength, bool monochrome, ExposureRangeMethod method = ExposureRangeMethod.Protected,
        bool manualNeutral = false, ExposureRegion? manualPatch = null)
    {
        var samples = new List<(double R, double G, double B, double L)>();
        int step = Math.Max(1, (int)Math.Sqrt(positive.PixelCount / 45_000.0));
        for (int y = 0; y < positive.Height; y += step)
        for (int x = 0; x < positive.Width; x += step)
        {
            if (region is { } quad && !quad.Contains((x + 0.5) / positive.Width, (y + 0.5) / positive.Height)) continue;
            int offset = (y * positive.Width + x) * 3;
            double r = RelativeDensity(positive.Data[offset]);
            double g = RelativeDensity(positive.Data[offset + 1]);
            double b = RelativeDensity(positive.Data[offset + 2]);
            double l = (r + g + b) / 3;
            // Exclude transmitted lamp and opaque holder values. Leave the clean, zero-density
            // film base and valid low shadows in the distribution if deliberately selected.
            if (!double.IsFinite(l) || l < -0.045 || l > 3.3) continue;
            samples.Add((r, g, b, l));
        }
        if (samples.Count < 48) return null;
        samples.Sort((a, b) => a.L.CompareTo(b.L));

        strength = Math.Clamp(strength, 0, 1);
        (double Red, double Blue)? neutralRatios = null;
        double limit = method == ExposureRangeMethod.Classic ? .22 : .035;
        if (!monochrome)
        {
            if (manualNeutral)
            {
                if (manualPatch is { } patch) neutralRatios = MeasureManualPatch(positive, patch);
            }
            else if (strength > 0)
                neutralRatios = AutomaticNeutral(samples, method);
        }

        bool neutral = neutralRatios.HasValue;
        double redGain = 1, greenGain = 1, blueGain = 1;
        if (neutralRatios is { } ratios)
        {
            double red = -strength * ratios.Red, blue = -strength * ratios.Blue;
            if (!manualNeutral)
            {
                red = Math.Clamp(red, -limit, limit);
                blue = Math.Clamp(blue, -limit, limit);
            }
            double center = (red + blue) / 3;
            // Preserve the geometric mean and scale the correction as a unit to stay
            // within the render's gain limits even when a hand-picked patch is far off neutral.
            double peak = Math.Max(Math.Abs(red - center), Math.Max(Math.Abs(center), Math.Abs(blue - center)));
            double scale = peak > Math.Log(1.4) ? Math.Log(1.4) / peak : 1;
            redGain = Math.Exp((red - center) * scale);
            greenGain = Math.Exp(-center * scale);
            blueGain = Math.Exp((blue - center) * scale);
        }

        double[] luminance = samples.Select(s => (s.R * redGain + s.G * greenGain + s.B * blueGain) / 3).Order().ToArray();
        double lower = luminance[Quantile(luminance.Length, 0.025)];
        double upper = luminance[Quantile(luminance.Length, 0.98)];
        double median = luminance[Quantile(luminance.Length, 0.50)];
        if (upper - lower < 0.025 || upper < 0.10) return null;

        if (method is ExposureRangeMethod.Classic or ExposureRangeMethod.ClassicToneProtectedColor)
        {
            double shadow = Math.Clamp(lower * 0.83, 0.025, Math.Max(0.025, median - 0.10));
            double middle = Math.Max(median, shadow + 0.10);
            double highlight = Math.Max(upper, middle + 0.12);
            var classic = new ExposureRangeDevelopment(shadow, middle, highlight, redGain, greenGain, blueGain,
                tone, strength, neutral) { CompressChroma = method != ExposureRangeMethod.Classic };
            return classic.IsValid ? classic : null;
        }

        // Blend the median with the centre of the measured tonal range. In a backlit
        // scene one large sky or shadow must not determine the whole print's exposure.
        double key = median * 0.50 + (lower + upper) * 0.25;
        // Stay near the calibrated print when the selection covers only a narrow
        // density range. Limits are in log10 units (0.15 is about half a stop).
        double coverage = Math.Clamp((upper - lower) / 0.9, 0.20, 1);
        double mid = 0.758 + Math.Clamp((key - 0.758) * coverage, -0.15, 0.12);
        double toe = 0.10 + Math.Clamp((lower - 0.10) * coverage, -0.045, 0.065);
        // Reserve space for the brightest channel as well as the neutral highlights.
        // A luminance-only white point can wash out pale sky after display conversion.
        double[] peaks = samples.Select(s => Math.Max(s.R * redGain,
            Math.Max(s.G * greenGain, s.B * blueGain))).Order().ToArray();
        double bright = (upper + peaks[Quantile(peaks.Length, 0.99)]) / 2;
        double shoulder = Math.Max(mid + 0.30, 1.25 + Math.Clamp((bright - 1.25) * coverage, -0.10, 0.40));
        var result = new ExposureRangeDevelopment(toe, mid, shoulder, redGain, greenGain, blueGain, tone, strength, neutral)
        { CompressChroma = true };
        return result.IsValid ? result : null;
    }

    private static (double Red, double Blue)? AutomaticNeutral(
        List<(double R, double G, double B, double L)> samples, ExposureRangeMethod method)
    {
        bool classicColor = method == ExposureRangeMethod.Classic;
        double split = samples[Quantile(samples.Count, 0.50)].L;
        var lows = new List<(double Red, double Blue)>();
        var highs = new List<(double Red, double Blue)>();
        var midtones = new List<(double L, double Red, double Blue)>();
        foreach (var s in samples)
        {
            if (classicColor)
            {
                if (Math.Min(s.R, Math.Min(s.G, s.B)) <= 0.07 || s.L > 2.0) continue;
                double r = Math.Log(s.R / s.G), b = Math.Log(s.B / s.G);
                if (Math.Max(Math.Abs(r), Math.Max(Math.Abs(b), Math.Abs(r - b))) <= 0.40)
                    (s.L < split ? lows : highs).Add((r, b));
                continue;
            }
            if (s.L < 0.25 || s.L > 1.35 || Math.Min(s.R, Math.Min(s.G, s.B)) <= 0) continue;
            // A log-density difference is a log ratio of the underlying linear RGB.
            // A ratio of densities by itself makes saturated highlights look neutral.
            double chroma = Math.Max(s.R, Math.Max(s.G, s.B)) - Math.Min(s.R, Math.Min(s.G, s.B));
            if (chroma > 0.065) continue;
            double red = Math.Log(s.R / s.G), blue = Math.Log(s.B / s.G);
            midtones.Add((s.L, red, blue));
            if (s.L <= 0.65) lows.Add((red, blue));
            if (s.L >= 0.85) highs.Add((red, blue));
        }

        int required = Math.Max(12, samples.Count / 35);
        if (lows.Count >= required && highs.Count >= required)
            return AgreeingRatios(lows, highs, classicColor ? .13 : .055);

        // Some pictures put all the grey surfaces in the midtones. Compare the
        // lower and upper thirds of the near-neutral samples in their actual range.
        // Never override conflicting bright and dark evidence or relax the chroma cutoff.
        int third = midtones.Count / 3;
        if (classicColor || third < required || midtones.Count < samples.Count / 15
            || midtones[2 * third].L - midtones[third - 1].L < .08) return null;
        return AgreeingRatios(midtones.Take(third).Select(s => (s.Red, s.Blue)).ToList(),
            midtones.TakeLast(third).Select(s => (s.Red, s.Blue)).ToList(), .045);
    }

    private static (double Red, double Blue)? AgreeingRatios(
        List<(double Red, double Blue)> lows, List<(double Red, double Blue)> highs, double tolerance)
    {
        var low = Medians(lows);
        var high = Medians(highs);
        if (Math.Abs(low.Red - high.Red) > tolerance || Math.Abs(low.Blue - high.Blue) > tolerance) return null;
        return ((low.Red + high.Red) / 2, (low.Blue + high.Blue) / 2);
    }

    private static (double Red, double Blue)? MeasureManualPatch(ImageBuffer image, ExposureRegion patch)
    {
        var (x, y, width, height) = patch.Bounds();
        if (!double.IsFinite(x + y + width + height) || width <= 0 || height <= 0) return null;
        int left = (int)(Math.Clamp(x, 0, 1) * image.Width);
        int top = (int)(Math.Clamp(y, 0, 1) * image.Height);
        int right = (int)Math.Ceiling(Math.Clamp(x + width, 0, 1) * image.Width);
        int bottom = (int)Math.Ceiling(Math.Clamp(y + height, 0, 1) * image.Height);
        int step = Math.Max(1, (int)Math.Sqrt((right - left) * (double)(bottom - top) / 4096));
        var ratios = new List<(double Red, double Blue)>();
        int covered = 0;
        for (int row = top; row < bottom; row += step)
        for (int col = left; col < right; col += step)
        {
            if (!patch.Contains((col + .5) / image.Width, (row + .5) / image.Height)) continue;
            covered++;
            int offset = (row * image.Width + col) * 3;
            double r = RelativeDensity(image.Data[offset]);
            double g = RelativeDensity(image.Data[offset + 1]);
            double b = RelativeDensity(image.Data[offset + 2]);
            // Near the film base a ratio of densities is ill-conditioned. Clipped
            // highlights likewise carry little information about channel balance.
            if (!(Math.Min(r, Math.Min(g, b)) > .10 && Math.Max(r, Math.Max(g, b)) < 1.95)) continue;
            ratios.Add((Math.Log(r / g), Math.Log(b / g)));
        }
        return ratios.Count >= Math.Max(9, covered / 2) ? Medians(ratios) : null;
    }

    private static double RelativeDensity(float linear) => linear > 0
        ? Math.Log10(linear) + FrameParams.OutputRange : double.NaN;

    private static int Quantile(int length, double fraction) => (int)Math.Round((length - 1) * fraction);

    private static (double Red, double Blue) Medians(List<(double Red, double Blue)> values)
    {
        int index = Quantile(values.Count, 0.50);
        return (values.Select(v => v.Red).Order().ElementAt(index), values.Select(v => v.Blue).Order().ElementAt(index));
    }
}
