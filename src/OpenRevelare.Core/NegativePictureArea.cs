namespace OpenRevelare.Core;

/// <summary>Find the exposed picture within the negative the user can currently see.
/// Input is oriented and straightened transmission. Output corners are relative to the visible crop.</summary>
public static class NegativePictureArea
{
    private readonly record struct Span(int Start, int End)
    {
        public int Length => End - Start;
    }

    public static ExposureRegion? Find(ImageBuffer oriented, double[] filmBase, out bool likelySlide,
        (double X, double Y, double W, double H)? crop = null)
    {
        likelySlide = false;
        var visible = crop is { } c ? Geometry.ApplyCrop(oriented, c) : oriented;
        if (Math.Min(visible.Width, visible.Height) < 40 || filmBase.Length != 3
            || filmBase.Any(v => !double.IsFinite(v) || v <= 0)) return null;
        var gate = FilmAutoCrop.Detect(oriented);
        // With no perforation ruler, a bright building or sky against dark film can
        // resemble a transparency. A measured orange base is stronger evidence here.
        if (gate is { Polarity: FilmPolarity.Positive, Confidence: >= 1 }
            && (gate.HasPerforationRuler || filmBase[0] < 1.15 * filmBase[2]))
        {
            likelySlide = true;
            return null;
        }
        var sample = Resample.Box(visible, 260);
        int w = sample.Width, h = sample.Height;
        var density = new float[w * h];
        for (int i = 0; i < density.Length; i++)
        {
            int p = i * 3;
            double transmission = (sample.Data[p] / filmBase[0] + sample.Data[p + 1] / filmBase[1]
                + sample.Data[p + 2] / filmBase[2]) / 3;
            density[i] = transmission > 0 ? (float)-Math.Log10(transmission) : float.NaN;
        }

        if (gate is { Polarity: FilmPolarity.Negative, HasPerforationRuler: true })
        {
            var box = gate.Image;
            var measured = Inset(box.X, box.Y, box.W, box.H);
            if (gate.RotationCorrection != 0)
            {
                // FilmAutoCrop reports a rectangle in the additionally levelled image.
                // Geometry.ApplyRotation maps that rectangle back to these input pixels.
                double radians = gate.RotationCorrection * Math.PI / 180;
                double cos = Math.Cos(radians), sin = Math.Sin(radians);
                measured = measured.Transform(v =>
                {
                    double x = (v.X - .5) * gate.Width, y = (v.Y - .5) * gate.Height;
                    return new(.5 + (x * cos + y * sin) / gate.Width, .5 + (y * cos - x * sin) / gate.Height);
                });
            }
            if (crop is { } frame)
                measured = measured.Transform(v => new((v.X - frame.X) / frame.W, (v.Y - frame.Y) / frame.H));
            if (Evidence(measured) > 0) return measured;
        }

        // Project relative transmission onto both axes. Make the second projection
        // inside each candidate span so adjacent pictures cannot bridge a rebate.
        // Trying both axes also covers portrait strips and asymmetric copy-stand framing.
        var candidates = new List<(ExposureRegion Region, double Score)>();
        Search(true);
        Search(false);
        var ranked = candidates.OrderByDescending(v => v.Score).ToArray();
        if (ranked.Length == 0) return null;
        var best = ranked[0];
        var b = best.Region.Bounds();
        if (ranked.Skip(1).Any(other => other.Score > .85 * best.Score
            && !other.Region.Contains(b.X + b.W / 2, b.Y + b.H / 2))) return null;
        return best.Region;

        void Search(bool alongX)
        {
            foreach (var first in Runs(alongX, new(0, alongX ? h : w)))
            foreach (var across in Runs(!alongX, first))
            foreach (var along in Runs(alongX, across))
            {
                if (along.End <= first.Start || along.Start >= first.End) continue;
                Span x = alongX ? along : across, y = alongX ? across : along;
                double width = (double)x.Length / w, height = (double)y.Length / h;
                if (width * height < .12) continue;
                var area = Inset((double)x.Start / w, (double)y.Start / h, width, height);
                double evidence = Evidence(area);
                if (evidence == 0) continue;
                double cx = (x.Start + x.End) / (2.0 * w) - .5, cy = (y.Start + y.End) / (2.0 * h) - .5;
                double score = width * height * evidence / (1 + 4 * (cx * cx + cy * cy));
                candidates.Add((area, score));
            }
        }

        List<Span> Runs(bool horizontal, Span cross)
        {
            int n = horizontal ? w : h;
            var spans = new List<Span>();
            int start = -1;
            for (int k = 0; k <= n; k++)
            {
                int count = 0;
                if (k < n)
                    for (int j = cross.Start; j < cross.End; j++)
                        if (IsPictureDensity(density[horizontal ? j * w + k : k * w + j])) count++;
                if (count >= .25 * cross.Length)
                {
                    if (start < 0) start = k;
                }
                else if (start >= 0)
                {
                    if (k - start >= .18 * n) spans.Add(new(start, k));
                    start = -1;
                }
            }
            return spans;
        }

        double Evidence(ExposureRegion region)
        {
            var box = region.Bounds();
            if (box.X < 0 || box.Y < 0 || box.X + box.W > 1 || box.Y + box.H > 1) return 0;
            Span x = new((int)(box.X * w), (int)Math.Ceiling((box.X + box.W) * w));
            Span y = new((int)(box.Y * h), (int)Math.Ceiling((box.Y + box.H) * h));
            var values = new List<float>();
            int pixels = 0, flatDense = 0;
            var structure = new int[16];
            for (int row = y.Start; row < y.End; row++)
            for (int col = x.Start; col < x.End; col++)
            {
                if (!region.Contains((col + .5) / w, (row + .5) / h)) continue;
                pixels++;
                int at = row * w + col;
                float d = density[at];
                if (!IsPictureDensity(d)) continue;
                values.Add(d);
                if (col + 2 >= x.End || row + 2 >= y.End) continue;
                float right = density[at + 2], below = density[at + 2 * w];
                // An exposed leader can have plausible density over most of the box,
                // with texture only on a neighbouring half-frame or the perforations.
                if (d > 1.1 && Math.Abs(right - d) < .018 && Math.Abs(below - d) < .018) flatDense++;
                if ((IsPictureDensity(right) && Math.Abs(right - d) > .025)
                    || (IsPictureDensity(below) && Math.Abs(below - d) > .025))
                    structure[4 * ((row - y.Start) * 4 / y.Length) + (col - x.Start) * 4 / x.Length]++;
            }
            if (values.Count < 64 || values.Count < .46 * pixels || flatDense > .45 * pixels
                || structure.Count(count => count >= Math.Max(3, pixels / 1600)) < 4) return 0;
            values.Sort();
            if (values[values.Count * 9 / 10] - values[values.Count / 10] < .095) return 0;
            return .7 + .3 * values.Count / pixels;
        }
    }

    private static bool IsPictureDensity(float density) => density is > .055f and < 2.25f;

    private static ExposureRegion Inset(double x, double y, double width, double height) =>
        ExposureRegion.Rectangle((x + .035 * width, y + .035 * height, .93 * width, .93 * height));
}
