namespace OpenRevelare.Core;

/// <summary>Conservative exposure and neutral-colour estimates from a linear sRGB analysis area.</summary>
public static class NegativeSceneBalance
{
    public sealed record Result(double ExposureEv, double[]? WhiteBalance);

    /// <summary>Suggest a central exposure area without assuming a 3:2 gate or perforations.</summary>
    public static (double X, double Y, double W, double H)? SuggestUnperforatedArea(
        ImageBuffer source, double[] filmBase)
    {
        double baseLuma = filmBase.Average();
        if (!(baseLuma > 0 && baseLuma < 0.98) || Math.Min(source.Width, source.Height) < 48) return null;

        var columns = new int[source.Width];
        var rows = new int[source.Height];
        for (int y = 0; y < source.Height; y++)
            for (int x = 0; x < source.Width; x++)
            {
                int i = (y * source.Width + x) * 3;
                double light = (source.Data[i] + source.Data[i + 1] + source.Data[i + 2]) / 3.0;
                // Empty rebate and bare lamp transmit too much; an opaque holder transmits too little.
                if (light < 0.02 * baseLuma || light > 0.90 * baseLuma) continue;
                if (y >= source.Height / 4 && y < source.Height * 3 / 4) columns[x]++;
                if (x >= source.Width / 4 && x < source.Width * 3 / 4) rows[y]++;
            }

        if (ActiveRun(columns, source.Height / 2) is not { } horizontal
            || ActiveRun(rows, source.Width / 2) is not { } vertical) return null;
        if (horizontal.Start == 0 && horizontal.End == source.Width
            && vertical.Start == 0 && vertical.End == source.Height) return null;
        return ((double)horizontal.Start / source.Width, (double)vertical.Start / source.Height,
            (double)(horizontal.End - horizontal.Start) / source.Width,
            (double)(vertical.End - vertical.Start) / source.Height);
    }

    private static (int Start, int End)? ActiveRun(int[] counts, int sampledLength)
    {
        int capacity = counts.Length;
        int threshold = (int)Math.Max(sampledLength * 0.19, counts.Max() * 0.35);
        // A short dark or bright stripe inside the photograph must not become an outer boundary.
        int radius = Math.Max(2, capacity / 70);
        var prefix = new int[capacity + 1];
        for (int i = 0; i < capacity; i++) prefix[i + 1] = prefix[i] + counts[i];
        bool Active(int p)
        {
            int start = Math.Max(0, p - radius), end = Math.Min(capacity, p + radius + 1);
            return prefix[end] - prefix[start] >= threshold * (end - start);
        }
        int middle = capacity / 2;
        if (!Active(middle)) return null;
        int lo = middle, hi = middle + 1;
        while (lo > 0 && Active(lo - 1)) lo--;
        while (hi < capacity && Active(hi)) hi++;
        return hi - lo >= capacity * 0.38 ? (lo, hi) : null;
    }

    public static Result Estimate(ImageBuffer image)
    {
        var luminance = new List<double>();
        var lower = new List<(double R, double B)>();
        var upper = new List<(double R, double B)>();
        int step = Math.Max(1, image.PixelCount / 24_000);
        for (int pixel = 0; pixel < image.PixelCount; pixel += step)
        {
            int i = pixel * 3;
            double r = image.Data[i], g = image.Data[i + 1], b = image.Data[i + 2];
            double y = 0.2126 * r + 0.7152 * g + 0.0722 * b;
            if (!double.IsFinite(y)) continue;
            luminance.Add(y);
            if (y < 0.08 || y > 0.79 || Math.Min(r, Math.Min(g, b)) <= 0.035
                || Math.Max(r, Math.Max(g, b)) > 0.94) continue;

            double red = Math.Log(r / g), blue = Math.Log(b / g);
            // A solid blue sky, a red sign or a clipped window is not a neutral reference.
            if (Math.Max(Math.Abs(red), Math.Max(Math.Abs(blue), Math.Abs(red - blue))) > 0.38) continue;
            (y < 0.27 ? lower : upper).Add((red, blue));
        }

        if (luminance.Count < 64) return new(0, null);
        luminance.Sort();
        double median = At(luminance, 0.50), bright = At(luminance, 0.98);
        double ev = 0;
        if (median > 0.012 && bright > median * 1.18)
        {
            ev = Math.Clamp(0.72 * Math.Log2(0.18 / median), -0.85, 1.25);
            if (ev > 0) ev = Math.Min(ev, Math.Max(0, Math.Log2(0.90 / bright)));
            if (Math.Abs(ev) < 0.12) ev = 0;
        }

        // Look for agreement at two tone levels. With only one group, there is too little
        // evidence to tell a neutral object from the dominant colour of the scene.
        int minimum = Math.Max(12, luminance.Count / 35);
        if (lower.Count < minimum || upper.Count < minimum) return new(ev, null);
        var lo = MedianRatios(lower);
        var hi = MedianRatios(upper);
        if (Math.Abs(lo.R - hi.R) > 0.12 || Math.Abs(lo.B - hi.B) > 0.12)
            return new(ev, null);

        double logR = Math.Clamp(-0.34 * (lo.R + hi.R), -0.18, 0.18);
        double logB = Math.Clamp(-0.34 * (lo.B + hi.B), -0.18, 0.18);
        double center = (logR + logB) / 3;
        return new(ev, [Math.Exp(logR - center), Math.Exp(-center), Math.Exp(logB - center)]);
    }

    private static (double R, double B) MedianRatios(List<(double R, double B)> values)
    {
        var red = values.Select(p => p.R).Order().ToArray();
        var blue = values.Select(p => p.B).Order().ToArray();
        return (At(red, 0.50), At(blue, 0.50));
    }

    private static double At(IReadOnlyList<double> sorted, double percentile)
        => sorted[(int)Math.Round((sorted.Count - 1) * percentile)];
}
