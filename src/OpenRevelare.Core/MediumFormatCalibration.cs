namespace OpenRevelare.Core;

/// <summary>Scene-referred print calibration when a 120 strip has no exposed leader.</summary>
public static class MediumFormatCalibration
{
    public sealed record Frame(ImageBuffer Pixels, ExposureRegion? Picture, double[] BaseTransmission);
    private readonly record struct Sample(double Density, double LogRed, double LogBlue);
    private sealed record Vote(int Index, double LogRed, double LogBlue, double White);

    public enum SampleStatus { InvalidBase, NoDetail, NarrowRange, ColourConflict, Candidate, Outlier, Accepted }
    public sealed record Measurement(ExposureRegion? Area, SampleStatus Status);
    public static HighlightEndpointEstimate? Estimate(IReadOnlyList<Frame> frames, CancellationToken token = default,
        Measurement[]? measurements = null)
    {
        var votes = new List<Vote>();
        for (int i = 0; i < frames.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var vote = Measure(frames[i], i, out var info);
            if (measurements != null) measurements[i] = info;
            if (vote != null) votes.Add(vote);
        }
        if (votes.Count == 0) return null;
        double red = Quantile(votes.Select(v => v.LogRed), .5);
        double blue = Quantile(votes.Select(v => v.LogBlue), .5);
        double Distance(Vote v) => Math.Max(Math.Abs(v.LogRed - red), Math.Abs(v.LogBlue - blue));
        var agreed = votes.Where(v => Distance(v) <= .20).ToList();
        if (measurements != null)
            foreach (var v in votes) measurements[v.Index] = measurements[v.Index] with
                { Status = Distance(v) <= .20 ? SampleStatus.Accepted : SampleStatus.Outlier };
        if (agreed.Count < Math.Min(2, frames.Count) || agreed.Count * 2 < votes.Count) return null;

        // Each photographed frame gets one colour vote, irrespective of its size or exposure.
        // A lone frame supplies weaker evidence that the cast is in the scan rather than the light.
        double weight = agreed.Count == 1 ? .55 : .90;
        red = Math.Exp(Math.Clamp(Quantile(agreed.Select(v => v.LogRed), .5) * weight, -.34, .34));
        blue = Math.Exp(Math.Clamp(Quantile(agreed.Select(v => v.LogBlue), .5) * weight, -.34, .34));
        double white = Quantile(votes.Select(v => v.White), .70) / .90;
        double green = white * 3 / (red + 1 + blue);
        double[] span = [green * red, green, green * blue];
        double scatter = Quantile(agreed.Select(v => Math.Max(Math.Abs(v.LogRed - Math.Log(red)),
            Math.Abs(v.LogBlue - Math.Log(blue)))), .5);
        double confidence = Math.Min(.80, .35 + .45 * (1 - Math.Exp(-agreed.Count / 3.0)))
            * (1 - Math.Min(scatter, .5)) * Math.Sqrt(agreed.Count / (double)frames.Count);
        int representative = agreed.MinBy(v => Math.Abs(v.LogRed - Math.Log(red)) + Math.Abs(v.LogBlue - Math.Log(blue)))!.Index;
        return new(span, confidence, votes.Count, frames.Count, agreed.Count, representative, scatter, 70,
            votes.Any(v => v.White > white), frames.Any(f => f.Pixels.SourceQuantisationStep > 1d / 1024));
    }

    private static Vote? Measure(Frame frame, int index, out Measurement info)
    {
        info = new(null, SampleStatus.InvalidBase);
        var image = frame.Pixels;
        var filmBase = frame.BaseTransmission;
        if (filmBase.Length != 3 || filmBase.Any(v => !double.IsFinite(v) || v <= 0)) return null;
        // On a strip scan the centre belongs to this frame. Use the central connected image
        // area or a conservative centre if its boundaries cannot be recovered.
        ExposureRegion region;
        if (frame.Picture is { } selected) region = selected;
        else
        {
            var gate = NegativeSceneBalance.SuggestUnperforatedArea(image, filmBase) ?? (0d, 0d, 1d, 1d);
            // Use the interior of the central gate for metering only. A loose detector box
            // can otherwise include the two adjacent pictures on a strip or an opaque holder.
            region = ExposureRegion.Rectangle((gate.X + .24 * gate.W, gate.Y + .18 * gate.H,
                .52 * gate.W, .64 * gate.H));
        }
        var samples = new List<Sample>();
        int step = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(image.PixelCount / 30000.0)));
        for (int y = 0; y < image.Height; y += step)
        for (int x = 0; x < image.Width; x += step)
        {
            if (!region.Contains((x + .5) / image.Width, (y + .5) / image.Height)) continue;
            int at = (y * image.Width + x) * 3;
            double r = Math.Log10(filmBase[0] / image.Data[at]);
            double g = Math.Log10(filmBase[1] / image.Data[at+1]);
            double b = Math.Log10(filmBase[2] / image.Data[at+2]);
            if (!(Math.Min(r, Math.Min(g,b)) > .065 && Math.Max(r, Math.Max(g,b)) < 2.5)) continue;
            samples.Add(new((r + g + b) / 3, Math.Log(r/g), Math.Log(b/g)));
        }
        info = new(region, SampleStatus.NoDetail);
        if (samples.Count < 96) return null;
        samples.Sort((a,b) => a.Density.CompareTo(b.Density));
        double At(double fraction) => samples[(int)((samples.Count-1)*fraction)].Density;
        info = new(region, SampleStatus.NarrowRange);
        if (At(.90) - At(.15) < .12) return null;

        // Co-sited RGB ratios in two density bands. Highly coloured pixels and incompatible
        // bands cannot declare a roll neutral. The bright tail sets only the common exposure scale.
        (double R, double B)? Band(double lo, double hi)
        {
            var band = samples.GetRange((int)(lo*samples.Count), (int)((hi-lo)*samples.Count));
            var usable = band.Where(v => Math.Max(Math.Abs(v.LogRed), Math.Max(Math.Abs(v.LogBlue),
                Math.Abs(v.LogRed-v.LogBlue))) <= .62).ToList();
            if (usable.Count < Math.Max(16, band.Count / 4)) return null;
            return (Quantile(usable.Select(v => v.LogRed), .5), Quantile(usable.Select(v => v.LogBlue), .5));
        }
        info = new(region, SampleStatus.ColourConflict);
        if (Band(.25,.58) is not { } mid || Band(.67,.90) is not { } upper
            || Math.Max(Math.Abs(mid.R-upper.R), Math.Abs(mid.B-upper.B)) > .25) return null;
        info = new(region, SampleStatus.Candidate);
        return new(index, .45*mid.R + .55*upper.R, .45*mid.B + .55*upper.B, Math.Min(At(.99), At(.90) + 1.5 * (At(.90) - At(.60))));
    }

    private static double Quantile(IEnumerable<double> source, double fraction)
    {
        double[] sorted = source.Order().ToArray();
        double position = fraction * (sorted.Length - 1);
        int lower = (int)position;
        return sorted[lower] + (sorted[(int)Math.Ceiling(position)] - sorted[lower]) * (position-lower);
    }
}
