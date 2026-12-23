namespace OpenRevelare.Core;

/// <summary>Finds rows of 135 perforations in the negative and builds a local adjustment mask.</summary>
public static class Sprocket35mm
{
    internal readonly record struct Hole(int Left, int Top, int Right, int Bottom, float Peak)
    {
        public double X => (Left + Right) * .5;
        public double Y => (Top + Bottom) * .5;
        public int Width => Right - Left + 1;
        public int Height => Bottom - Top + 1;
    }

    public static byte[]? Detect(ImageBuffer image, out int holeCount, bool makeMask = true)
    {
        holeCount = 0;
        if (Math.Min(image.Width, image.Height) < 48) return null;
        var pattern = Analyse(Resample.Box(image, 960), Resample.BoxFactor(image.Width, image.Height, 960),
            image.Width, image.Height);
        holeCount = pattern.Holes.Count;
        return makeMask ? pattern.Mask(image, 0, 0, image.Width, image.Height) : null;
    }

    internal sealed record Pattern(List<Hole> Holes, float Threshold, int Factor, int Width, int Height)
    {
        public byte[]? Mask(ImageBuffer image, int x, int y, int frameW, int frameH) => Holes.Count == 0
            ? null : Rasterize(image, Holes, Threshold, Factor * ((double)frameW / Width),
                Factor * ((double)frameH / Height), x, y);
    }

    internal static Pattern Analyse(ImageBuffer sample, int factor, int width, int height)
    {
        var empty = new Pattern([], 0, factor, width, height);
        if (Math.Min(width, height) < 48) return empty;
        int w = sample.Width, h = sample.Height;
        var luma = new float[sample.PixelCount];
        for (int p = 0; p < luma.Length; p++) luma[p] = Mean(sample.Data, p);

        double suggested = Sprocket.EstimateSprocketThreshold(sample);
        // Compare to the bright tail as well when a cropped row is too small to form
        // the upstream histogram peak. A repeated row and local contrast are still required.
        var ordered = (float[])luma.Clone();
        Array.Sort(ordered);
        float q = ordered[(int)((ordered.Length - 1) * .996)];
        if (!float.IsFinite(q) || q < .04f) return empty;
        var thresholds = new List<float>();
        if (suggested < Sprocket.NoBoard) thresholds.Add((float)suggested);
        foreach (float relative in new[] { .88f, .72f, .56f })
        {
            float cut = relative * q;
            if (thresholds.All(t => Math.Abs(t - cut) > .025f * q)) thresholds.Add(cut);
        }

        List<Hole> selected = [];
        float selectedThreshold = 0;
        foreach (float cut in thresholds)
        {
            var candidates = Components(luma, w, h, cut);
            var horizontal = FindRows(candidates, w, h, horizontal: true);
            var vertical = FindRows(candidates, h, w, horizontal: false);
            var rows = horizontal.Count >= vertical.Count ? horizontal : vertical;
            if (rows.Count <= selected.Count) continue;
            selected = rows;
            selectedThreshold = cut;
        }

        return new Pattern(selected, selectedThreshold, factor, width, height);
    }

    private static List<Hole> Components(float[] luma, int w, int h, float cut)
    {
        var visited = new bool[luma.Length];
        var pending = new int[luma.Length];
        var holes = new List<Hole>();
        int shortSide = Math.Min(w, h);
        for (int p = 0; p < luma.Length; p++)
        {
            if (visited[p] || !(luma[p] >= cut)) continue;
            int left = p % w, top = p / w, right = left, bottom = top;
            int count = 0, end = 1;
            float peak = luma[p];
            pending[0] = p;
            visited[p] = true;
            while (count < end)
            {
                int index = pending[count++];
                int x = index % w, y = index / w;
                left = Math.Min(left, x); right = Math.Max(right, x);
                top = Math.Min(top, y); bottom = Math.Max(bottom, y);
                peak = Math.Max(peak, luma[index]);
                if (x > 0) Visit(index - 1);
                if (x < w - 1) Visit(index + 1);
                if (y > 0) Visit(index - w);
                if (y < h - 1) Visit(index + w);
            }

            var hole = new Hole(left, top, right, bottom, peak);
            if (left == 0 || right == w - 1 || top == 0 || bottom == h - 1) continue;
            if (Math.Min(hole.Width, hole.Height) < Math.Max(3, shortSide * .014)
                || Math.Max(hole.Width, hole.Height) > shortSide * .18
                || count < .68 * hole.Width * hole.Height) continue;
            if (!HasDarkSurround(hole, luma, w, h, cut)) continue;
            holes.Add(hole);

            void Visit(int index)
            {
                if (visited[index] || !(luma[index] >= cut)) return;
                visited[index] = true;
                pending[end++] = index;
            }
        }
        return holes;
    }

    private static bool HasDarkSurround(Hole hole, float[] luma, int w, int h, float cut)
    {
        int pad = Math.Max(2, Math.Min(hole.Width, hole.Height) / 5);
        int x = (int)hole.X, y = (int)hole.Y;
        float side = (luma[y * w + Math.Max(0, hole.Left - pad)]
            + luma[y * w + Math.Min(w - 1, hole.Right + pad)]
            + luma[Math.Max(0, hole.Top - pad) * w + x]
            + luma[Math.Min(h - 1, hole.Bottom + pad) * w + x]) * .25f;
        return side < Math.Min(cut, hole.Peak * .82f);
    }

    private static List<Hole> FindRows(List<Hole> candidates, int along, int across, bool horizontal)
    {
        var result = new List<Hole>();
        foreach (bool upper in new[] { true, false })
        {
            var edge = candidates.Where(h =>
            {
                double v = V(h);
                double ratio = (double)Length(h) / Thickness(h);
                return (upper ? v : across - v) < across * .25 && ratio is >= 0.55 and <= 2.2;
            }).OrderBy(U).ToArray();
            if (edge.Length is < 3 or > 160) continue;

            List<Hole> best = [];
            double bestError = double.MaxValue;
            for (int i = 0; i < edge.Length; i++)
            for (int j = i + 1; j < edge.Length; j++)
            {
                Hole a = edge[i], b = edge[j];
                double step = U(b) - U(a);
                // A 135 still-film perforation is generally shorter along transport than across it.
                // Keep the wider apparent shape for scans with non-square sampling.
                bool shortAlong = Length(a) < Thickness(a);
                double minPitch = Length(a) * (shortAlong ? 1.85 : 1.27);
                double maxPitch = Length(a) * (shortAlong ? 3.05 : 2.45);
                if (step < minPitch || step > Math.Min(maxPitch, along * .26)
                    || !Similar(a, b)) continue;
                double slope = (V(b) - V(a)) / step;
                if (Math.Abs(slope) > .23) continue;
                var slots = new Dictionary<int, (Hole Hole, double Error)>();
                foreach (Hole other in edge)
                {
                    if (!Similar(a, other)) continue;
                    double delta = U(other) - U(a);
                    int slot = (int)Math.Round(delta / step);
                    double pitchError = Math.Abs(delta - slot * step);
                    double rowError = Math.Abs(V(other) - V(a) - delta * slope);
                    if (pitchError > step * .16 || rowError > Math.Max(2, Thickness(a) * .30)) continue;
                    double error = pitchError / step + rowError / Thickness(a);
                    if (!slots.TryGetValue(slot, out var existing) || error < existing.Error)
                        slots[slot] = (other, error);
                }
                if (slots.Count < 3 || slots.Keys.Max() - slots.Keys.Min() > slots.Count * 2) continue;
                double totalError = slots.Values.Sum(s => s.Error);
                if (slots.Count < best.Count || (slots.Count == best.Count && totalError >= bestError)) continue;
                best = slots.Values.Select(s => s.Hole).ToList();
                bestError = totalError;
            }
            result.AddRange(best);
        }
        return result;

        double U(Hole h) => horizontal ? h.X : h.Y;
        double V(Hole h) => horizontal ? h.Y : h.X;
        int Length(Hole h) => horizontal ? h.Width : h.Height;
        int Thickness(Hole h) => horizontal ? h.Height : h.Width;
        bool Similar(Hole a, Hole b) =>
            (double)b.Width / a.Width is > .72 and < 1.38 &&
            (double)b.Height / a.Height is > .72 and < 1.38;
    }

    private static byte[] Rasterize(ImageBuffer image, List<Hole> holes, float cut, double scaleX, double scaleY, int offsetX, int offsetY)
    {
        var mask = new byte[image.PixelCount];
        foreach (Hole hole in holes)
        {
            int x0 = Math.Max(1, (int)Math.Floor((hole.Left - 1) * scaleX) - offsetX);
            int y0 = Math.Max(1, (int)Math.Floor((hole.Top - 1) * scaleY) - offsetY);
            int x1 = Math.Min(image.Width - 1, (int)Math.Ceiling((hole.Right + 2) * scaleX) - offsetX);
            int y1 = Math.Min(image.Height - 1, (int)Math.Ceiling((hole.Bottom + 2) * scaleY) - offsetY);
            float rolloff = Math.Max(.004f, Math.Min(hole.Peak * .12f, (hole.Peak - cut) * .45f));
            for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                int p = y * image.Width + x;
                // A subpixel falloff from the source luma and a one-pixel spatial feather
                // also soften hard-clipped edges on high-contrast copies.
                float center = Coverage(image.Data, p, cut, rolloff);
                float neighbors = Coverage(image.Data, p - 1, cut, rolloff)
                    + Coverage(image.Data, p + 1, cut, rolloff)
                    + Coverage(image.Data, p - image.Width, cut, rolloff)
                    + Coverage(image.Data, p + image.Width, cut, rolloff);
                byte alpha = (byte)Math.Round(255 * (center * .5f + neighbors * .125f));
                mask[p] = Math.Max(mask[p], alpha);
            }
        }
        return mask;
    }

    private static float Coverage(float[] data, int p, float cut, float rolloff)
    {
        float t = Math.Clamp((Mean(data, p) - (cut - rolloff)) / (2 * rolloff), 0, 1);
        return float.IsFinite(t) ? t * t * (3 - 2 * t) : 0;
    }

    private static float Mean(float[] data, int p) => (data[p * 3] + data[p * 3 + 1] + data[p * 3 + 2]) / 3;
}
