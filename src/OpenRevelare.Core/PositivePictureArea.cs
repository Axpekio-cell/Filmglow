namespace OpenRevelare.Core;

/// <summary>Picture metering area for slides, including mounts and unperforated strips.</summary>
public static class PositivePictureArea
{
    public static ExposureRegion? Find(ImageBuffer oriented, (double X, double Y, double W, double H)? crop = null)
    {
        var visible = crop is { } cut ? Geometry.ApplyCrop(oriented, cut) : oriented;
        if (Math.Min(visible.Width, visible.Height) < 40) return null;
        var small = Resample.Box(visible, 300);
        int w = small.Width, h = small.Height;
        var light = new float[w * h];
        for (int i = 0; i < light.Length; i++)
        {
            light[i] = (small.Data[3 * i] + small.Data[3 * i + 1] + small.Data[3 * i + 2]) / 3;
            if (!float.IsFinite(light[i])) return null;
        }
        var sorted = light.Order().ToArray();
        float upper = sorted[sorted.Length * 99 / 100];
        float floor = Math.Max(.0004f, upper * .008f);
        if (upper <= floor * 2) return null;
        // An exposed light board can be smooth but still contain sensor texture.
        // A separate, bright population must not bridge the dark rebate into the picture.
        bool brightSurround = upper > 4 * sorted[sorted.Length / 2];
        float ceiling = upper * (brightSurround ? .80f : .985f);

        if (FilmAutoCrop.Detect(oriented) is { Polarity: FilmPolarity.Positive, HasPerforationRuler: true } gate)
        {
            var b = gate.Image;
            var area = Inset(b.X, b.Y, b.W, b.H);
            double angle = gate.RotationCorrection * Math.PI / 180;
            area = area.Transform(p =>
            {
                double x = (p.X - .5) * gate.Width, y = (p.Y - .5) * gate.Height;
                return new(.5 + (x * Math.Cos(angle) + y * Math.Sin(angle)) / gate.Width,
                    .5 + (y * Math.Cos(angle) - x * Math.Sin(angle)) / gate.Height);
            });
            if (crop is { } c) area = area.Transform(p => new((p.X - c.X) / c.W, (p.Y - c.Y) / c.H));
            if (HasImage(area)) return area;
        }

        var candidates = new List<(ExposureRegion Area, double Score)>();
        Search(true);
        Search(false);
        var ranked = candidates.OrderByDescending(c => c.Score).ToArray();
        if (ranked.Length == 0) return null;
        var best = ranked[0];
        var bounds = best.Area.Bounds();
        if (ranked.Skip(1).Any(c => c.Score > .85 * best.Score
            && !c.Area.Contains(bounds.X + bounds.W / 2, bounds.Y + bounds.H / 2))) return null;
        return best.Area;

        void Search(bool horizontal)
        {
            foreach (var first in Runs(horizontal, 0, horizontal ? h : w))
            foreach (var second in Runs(!horizontal, first.Start, first.End))
            {
                var x = horizontal ? first : second;
                var y = horizontal ? second : first;
                double width = (double)(x.End - x.Start) / w, height = (double)(y.End - y.Start) / h;
                if (width * height < .12) continue;
                var area = Inset((double)x.Start / w, (double)y.Start / h, width, height);
                if (!HasImage(area)) continue;
                double cx = (x.Start + x.End) / (2d * w) - .5, cy = (y.Start + y.End) / (2d * h) - .5;
                candidates.Add((area, width * height / (1 + 3 * (cx * cx + cy * cy))));
            }
        }

        List<(int Start, int End)> Runs(bool horizontal, int crossStart, int crossEnd)
        {
            int length = horizontal ? w : h;
            var active = new bool[length];
            for (int i = 0; i < length; i++)
            {
                int count = 0;
                for (int j = crossStart; j < crossEnd; j++)
                {
                    float v = light[horizontal ? j * w + i : i * w + j];
                    int x = horizontal ? i : j, y = horizontal ? j : i;
                    if (v > floor && v < ceiling && x + 2 < w && y + 2 < h)
                    {
                        float change = Math.Max(Math.Abs(v - light[y * w + x + 2]),
                            Math.Abs(v - light[(y + 2) * w + x]));
                        if (change > Math.Max(.00025f, .04f * v)) count++;
                    }
                }
                active[i] = count > .055 * (crossEnd - crossStart);
            }
            // Close small gaps caused by a dark silhouette inside an otherwise continuous picture.
            int last = -length;
            for (int i = 0; i < length; i++)
                if (active[i])
                {
                    if (i - last <= Math.Max(2, length / 60))
                        for (int k = last + 1; k < i; k++) active[k] = true;
                    last = i;
                }
            var runs = new List<(int, int)>();
            int start = -1;
            for (int i = 0; i <= length; i++)
                if (i < length && active[i]) { if (start < 0) start = i; }
                else if (start >= 0)
                {
                    if (i - start > .20 * length) runs.Add((start, i));
                    start = -1;
                }
            return runs;
        }

        bool HasImage(ExposureRegion area)
        {
            var b = area.Bounds();
            if (b.X < 0 || b.Y < 0 || b.X + b.W > 1 || b.Y + b.H > 1) return false;
            int x0 = (int)(b.X * w), y0 = (int)(b.Y * h);
            int x1 = Math.Min(w - 2, (int)((b.X + b.W) * w));
            int y1 = Math.Min(h - 2, (int)((b.Y + b.H) * h));
            var blocks = new int[16];
            int pixels = 0, lit = 0;
            for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                if (!area.Contains((x + .5) / w, (y + .5) / h)) continue;
                pixels++;
                float v = light[y * w + x];
                if (v <= floor || v >= ceiling) continue;
                lit++;
                float contrast = Math.Max(Math.Abs(v - light[y * w + x + 2]), Math.Abs(v - light[(y + 2) * w + x]));
                if (contrast > Math.Max(.001, .035 * v))
                    blocks[4 * Math.Min(3, (y - y0) * 4 / Math.Max(1, y1 - y0))
                        + Math.Min(3, (x - x0) * 4 / Math.Max(1, x1 - x0))]++;
            }
            return pixels > 100 && lit > .35 * pixels && blocks.Count(n => n >= Math.Max(3, pixels / 2000)) >= 4;
        }
    }

    private static ExposureRegion Inset(double x, double y, double w, double h) =>
        ExposureRegion.Rectangle((x + .035 * w, y + .035 * h, w * .93, h * .93));
}
