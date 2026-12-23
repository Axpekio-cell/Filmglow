namespace OpenRevelare.Core;

public enum NeutralNegativeMethod { IndependentChannels, JointEndpoints, Balanced }

/// <summary>A detached, scene-metered negative conversion. RAW density is fitted in the
/// camera channels; its colour matrix characterizes the inverted image. The stored transforms
/// and endpoints make full, tiled and preview renders identical.</summary>
public sealed record NeutralNegativeDevelopment(double[] InputMatrix, double[] BlackDensity,
    double[] WhiteDensity, bool HasNeutralEvidence)
{
    public NeutralNegativeMethod Method { get; init; }
    public ExposureRegion? Picture { get; init; }
    /// <summary>Inverted, balanced channels to working ACEScg. Null means linear sRGB input.</summary>
    public double[]? OutputMatrix { get; init; }
    private const double DensityRange = 1.25;
    public bool IsValid => Enum.IsDefined(Method) && InputMatrix is { Length: 9 } && InputMatrix.All(double.IsFinite)
        && (OutputMatrix is null || OutputMatrix is { Length: 9 } && OutputMatrix.All(double.IsFinite))
        && BlackDensity is { Length: 3 } && WhiteDensity is { Length: 3 }
        && Enumerable.Range(0, 3).All(c => double.IsFinite(BlackDensity[c] + WhiteDensity[c])
            && WhiteDensity[c] - BlackDensity[c] is >= .10 and <= 4);

    public NeutralNegativeDevelopment Copy() => this with
    {
        InputMatrix = (double[])InputMatrix.Clone(),
        OutputMatrix = OutputMatrix is null ? null : (double[])OutputMatrix.Clone(),
        BlackDensity = (double[])BlackDensity.Clone(),
        WhiteDensity = (double[])WhiteDensity.Clone(),
    };

    public static double[,] InputTransformFor(RawColorMetadata? camera)
    {
        if (camera is null) return ColorSpaces.Convert(ColorPipeline.Working, ColorSpaces.Srgb);
        double[] wb = camera.WhiteBalance is { Length: 3 } gains ? gains : [1, 1, 1];
        var matrix = new double[3, 3];
        // Diagonal gains are absorbed by the measured density endpoints. Mixing native
        // camera channels before the logarithm changes the dye-density relationships.
        for (int c = 0; c < 3; c++) matrix[c, c] = wb[c];
        return matrix;
    }

    public static double[,] OutputTransformFor(RawColorMetadata? camera)
    {
        if (camera is null) return ColorSpaces.Convert(ColorSpaces.Srgb, ColorPipeline.Working);
        if (camera.CameraToLinearSrgb is not { Length: 3 } rows || rows.Any(row => row is not { Length: 3 }))
            throw new ArgumentException(CoreText.T("RAW 缺少有效颜色矩阵。"));
        var matrix = new double[3, 3];
        for (int r = 0; r < 3; r++)
        for (int c = 0; c < 3; c++) matrix[r, c] = rows[r][c];
        return CameraCharacterization.ToWorking(matrix)
            ?? throw new ArgumentException(CoreText.T("RAW 缺少有效颜色矩阵。"));
    }

    public static NeutralNegativeDevelopment? Fit(ImageBuffer corrected, ExposureRegion region,
        double[,] inputMatrix, double[,]? outputMatrix = null)
    {
        var samples = new List<double[]>();
        int step = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(corrected.PixelCount / 60_000d)));
        var matrix = inputMatrix.Cast<double>().ToArray();
        if (matrix.Length != 9 || matrix.Any(v => !double.IsFinite(v))) return null;
        for (int y = 0; y < corrected.Height; y += step)
        for (int x = 0; x < corrected.Width; x += step)
        {
            if (!region.Contains((x + .5) / corrected.Width, (y + .5) / corrected.Height)) continue;
            int i = (y * corrected.Width + x) * 3;
            double[] rgb = Transform(corrected.Data, i, matrix);
            if (rgb.Any(v => !double.IsFinite(v) || v < .00001 || v > 1.5)) continue;
            samples.Add(rgb.Select(v => -Math.Log10(v)).ToArray());
        }
        if (samples.Count < 160) return null;
        var black = new double[3];
        var white = new double[3];
        for (int c = 0; c < 3; c++)
        {
            double[] values = samples.Select(s => s[c]).Order().ToArray();
            black[c] = Quantile(values, .005);
            white[c] = Quantile(values, .995);
            if (white[c] - black[c] < .10) return null;
        }

        // Co-sited near-neutral pixels refine channel slopes in two tonal bands.
        // Saturated objects do not become a white reference merely by occupying a large area.
        var neutral = samples.Select(s => Enumerable.Range(0, 3)
            .Select(c => (s[c] - black[c]) / (white[c] - black[c])).ToArray())
            .Where(s => s.Min() > .10 && s.Max() < .90 && s.Max() - s.Min() < .10)
            .OrderBy(s => s[1]).ToArray();
        bool evidence = false;
        int band = neutral.Length / 3;
        if (band >= Math.Max(24, samples.Count / 60))
        {
            var low = neutral.Take(band).ToArray();
            var high = neutral.TakeLast(band).ToArray();
            double lowGreen = Median(low.Select(s => s[1])), highGreen = Median(high.Select(s => s[1]));
            if (highGreen - lowGreen > .23)
            {
                evidence = true;
                foreach (int c in new[] { 0, 2 })
                {
                    double lowColor = Median(low.Select(s => s[c])), highColor = Median(high.Select(s => s[c]));
                    double slope = Math.Clamp((highColor - lowColor) / (highGreen - lowGreen), .85, 1.15);
                    double offset = Math.Clamp((lowColor + highColor - slope * (lowGreen + highGreen)) / 2, -.06, .06);
                    double span = white[c] - black[c];
                    black[c] += .75 * offset * span;
                    white[c] = black[c] + span * (1 + .75 * (slope - 1));
                }
            }
        }
        var result = new NeutralNegativeDevelopment(matrix, black, white, evidence)
        {
            OutputMatrix = outputMatrix?.Cast<double>().ToArray(),
        };
        return result.IsValid ? result : null;
    }

    public ImageBuffer Invert(ImageBuffer source)
    {
        var result = new ImageBuffer(source.Width, source.Height);
        double floor = Math.Pow(10, -DensityRange);
        double[,] outputMatrix = OutputMatrix is null
            ? ColorSpaces.Convert(ColorSpaces.Srgb, ColorPipeline.Working) : new double[3, 3];
        if (OutputMatrix is { } characterized)
            for (int r = 0; r < 3; r++)
            for (int c = 0; c < 3; c++) outputMatrix[r, c] = characterized[r * 3 + c];
        ParallelSweep.OverPixels(source.PixelCount, (from, to) =>
        {
            for (int i = from; i < to; i += 3)
            {
                double r = source.Data[i], g = source.Data[i + 1], b = source.Data[i + 2];
                for (int c = 0; c < 3; c++)
                {
                    int m = c * 3;
                    double transmission = Math.Max(1e-7, InputMatrix[m] * r + InputMatrix[m + 1] * g + InputMatrix[m + 2] * b);
                    double fraction = (-Math.Log10(transmission) - BlackDensity[c]) / (WhiteDensity[c] - BlackDensity[c]);
                    double exponent = Math.Clamp((fraction - 1) * DensityRange, -10, 3);
                    result.Data[i + c] = (float)Math.Max(0, (Math.Pow(10, exponent) - floor) / (1 - floor));
                }
            }
        });
        OutputRender.ApplyMatrix(result.Data, outputMatrix, ColorPipeline.Working, GamutMapping.PreserveExtended);
        return result;
    }

    private static double[] Transform(float[] pixels, int i, double[] matrix) =>
    [
        matrix[0] * pixels[i] + matrix[1] * pixels[i + 1] + matrix[2] * pixels[i + 2],
        matrix[3] * pixels[i] + matrix[4] * pixels[i + 1] + matrix[5] * pixels[i + 2],
        matrix[6] * pixels[i] + matrix[7] * pixels[i + 1] + matrix[8] * pixels[i + 2],
    ];

    private static double Quantile(double[] sorted, double fraction) => sorted[(int)((sorted.Length - 1) * fraction)];
    private static double Median(IEnumerable<double> values) => Quantile(values.Order().ToArray(), .5);

    /// <summary>Both RGB anchors come from co-sited samples, grouped by their joint
    /// transmission. The whole scan supplies the base anchor; only the selected picture
    /// supplies the high-density anchor. A gap with a colour-ratio discontinuity separates
    /// film from the light board or opaque holder. Endpoints are estimates, not D-max measurements.</summary>
    public static NeutralNegativeDevelopment? FitJointEndpoints(ImageBuffer corrected,
        ExposureRegion picture, double[,] inputMatrix, double[,]? outputMatrix = null,
        double[]? filmBaseReference = null)
    {
        double[] matrix = inputMatrix.Cast<double>().ToArray();
        if (matrix.Length != 9 || matrix.Any(v => !double.IsFinite(v))) return null;
        var whole = new JointHistogram();
        var inner = new JointHistogram();
        int step = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(corrected.PixelCount / 60_000d)));
        for (int y = 0; y < corrected.Height; y += step)
        for (int x = 0; x < corrected.Width; x += step)
        {
            var rgb = Transform(corrected.Data, (y * corrected.Width + x) * 3, matrix);
            if (rgb.Any(v => !double.IsFinite(v) || v <= 1e-6 || v > 4)) continue;
            whole.Add(rgb);
            if (picture.Contains((x + .5) / corrected.Width, (y + .5) / corrected.Height)) inner.Add(rgb);
        }
        if (inner.Total < 160) return null;
        double[] seed = inner.Mean();
        double[]? filmBase = whole.Anchor(seed, ascending: true);
        if (filmBaseReference is { Length: 3 } reference && reference.All(v => double.IsFinite(v) && v > 0))
            filmBase = Transform(reference.Select(v => (float)v).ToArray(), 0, matrix);
        double[]? dense = inner.Anchor(seed, ascending: false);
        if (filmBase is null || dense is null) return null;
        var result = new NeutralNegativeDevelopment(matrix,
            filmBase.Select(v => -Math.Log10(v)).ToArray(), dense.Select(v => -Math.Log10(v)).ToArray(), false)
        {
            Method = NeutralNegativeMethod.JointEndpoints,
            OutputMatrix = outputMatrix?.Cast<double>().ToArray(),
        };
        return result.IsValid ? result : null;
    }

    /// <summary>Separate the image black point from the physical film base. Limit
    /// the influence of the leader and keep detail above the picture white point.</summary>
    public static NeutralNegativeDevelopment? FitBalanced(ImageBuffer corrected, ExposureRegion picture,
        double[,] input, double[,]? output = null, double[]? filmBase = null)
    {
        var scene = Fit(corrected, picture, input, output);
        if (scene is null) return null;
        var joint = FitJointEndpoints(corrected, picture, input, output, filmBase);
        var black = new double[3];
        var white = new double[3];
        // A common displacement in normalized density does not introduce channel
        // crossover. Never borrow the hue of a single bright object for the whole image.
        double Span(int c) => scene.WhiteDensity[c] - scene.BlackDensity[c];
        double gap = joint is null ? 0 : Median(Enumerable.Range(0, 3)
            .Select(c => (scene.BlackDensity[c] - joint.BlackDensity[c]) / Span(c)));
        double toe = Math.Clamp(.20 * gap, .012, .055);
        var nearWhite = new List<double[]>();
        int step = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(corrected.PixelCount / 60000d)));
        int count = 0;
        for (int y = 0; y < corrected.Height; y += step)
        for (int x = 0; x < corrected.Width; x += step)
        {
            if (!picture.Contains((x + .5) / corrected.Width, (y + .5) / corrected.Height)) continue;
            var v = Transform(corrected.Data, (y * corrected.Width + x) * 3, scene.InputMatrix);
            if (v.Any(d => !double.IsFinite(d) || d < .00001 || d > 1.5)) continue;
            count++;
            for (int c = 0; c < 3; c++) v[c] = (-Math.Log10(v[c]) - scene.BlackDensity[c]) / Span(c);
            if (v.Min() > .74 && v.Max() < 1.01 && v.Max() - v.Min() < .055) nearWhite.Add(v);
        }
        bool reliable = nearWhite.Count >= Math.Max(48, count / 40);
        double shoulder = .035 + .045 * Math.Clamp(nearWhite.Count / (.15 * Math.Max(1, count)), 0, 1);
        for (int c = 0; c < 3; c++)
        {
            double bias = reliable ? Math.Clamp(Median(nearWhite.Select(v => v[c] - v[1])), -.025, .025) : 0;
            black[c] = scene.BlackDensity[c] - toe * Span(c);
            white[c] = scene.WhiteDensity[c] + (shoulder + .8 * bias) * Span(c);
        }
        var result = scene with { BlackDensity = black, WhiteDensity = white,
            Method = NeutralNegativeMethod.Balanced, HasNeutralEvidence = reliable || scene.HasNeutralEvidence };
        return result.IsValid ? result : null;
    }

    private sealed class JointHistogram
    {
        private readonly int[] _counts = new int[256];
        private readonly double[,] _sums = new double[256, 3];
        public int Total { get; private set; }
        public void Add(double[] rgb)
        {
            int bin = Math.Clamp((int)(rgb.Average() * 255), 0, 255);
            _counts[bin]++;
            Total++;
            for (int c = 0; c < 3; c++) _sums[bin, c] += rgb[c];
        }
        public double[] Mean() => Enumerable.Range(0, 3)
            .Select(c => Enumerable.Range(0, 256).Sum(i => _sums[i, c]) / Total).ToArray();
        public double[]? Anchor(double[] seed, bool ascending)
        {
            int start = Math.Clamp((int)(seed.Average() * 255), 0, 255);
            int minimum = Math.Max(2, Total / 2000), selected = -1;
            double[] previous = seed;
            for (int i = start; i is >= 0 and < 256; i += ascending ? 1 : -1)
            {
                if (_counts[i] < minimum) continue;
                double[] next = Enumerable.Range(0, 3).Select(c => _sums[i, c] / _counts[i]).ToArray();
                double brightness = next.Average();
                if (brightness < .001 || brightness > .95) break;
                double jump = Math.Max(brightness / previous.Average(), previous.Average() / brightness);
                double redRatio = next[0] / next[1], blueRatio = next[1] / next[2];
                double ratioChange = Math.Max(Math.Abs(redRatio / (previous[0] / previous[1]) - 1),
                    Math.Abs(blueRatio / (previous[1] / previous[2]) - 1));
                if (jump > 8 || jump > 1.8 && ratioChange > .30) break;
                previous = next;
                selected = i;
            }
            if (selected < 0) return null;
            int count = 0;
            var anchor = new double[3];
            for (int i = Math.Max(0, selected - 2); i <= Math.Min(255, selected + 2); i++)
            {
                if (_counts[i] == 0) continue;
                double[] mean = Enumerable.Range(0, 3).Select(c => _sums[i, c] / _counts[i]).ToArray();
                if (Enumerable.Range(0, 3).Any(c => mean[c] / previous[c] is < .5 or > 2)) continue;
                count += _counts[i];
                for (int c = 0; c < 3; c++) anchor[c] += _sums[i, c];
            }
            return count > 0 ? anchor.Select(v => v / count).ToArray() : null;
        }
    }
}

/// <summary>Independent finishing controls for the two negative conversion modes.</summary>
public sealed record NegativeGradeState(double[] WhiteBalance, double Exposure, double Black, double White,
    double Contrast, double Highlights, double Shadows, double Saturation,
    ExposurePoint[] Master, ExposurePoint[] Red, ExposurePoint[] Green, ExposurePoint[] Blue,
    bool PreserveHue, bool HasEndpoints)
{
    public PrinterLights PrinterLights { get; init; }
    public bool IsValid => WhiteBalance is { Length: 3 } && WhiteBalance.All(v => double.IsFinite(v) && v > 0)
        && PrinterLights == PrinterLights.Clamp()
        && double.IsFinite(Exposure + Black + White + Contrast + Highlights + Shadows + Saturation)
        && new[] { Master, Red, Green, Blue }.All(points => points is not null
            && points.All(p => double.IsFinite(p.X + p.Y)));

    public static NegativeGradeState Capture(FrameParams p) => new((double[])p.WbGains.Clone(),
        p.ExposureEv, p.BlackPoint, p.WhitePoint, p.Contrast, p.Highlights, p.Shadows, p.Saturation,
        Points(p.CurvePointsM), Points(p.CurvePointsR), Points(p.CurvePointsG), Points(p.CurvePointsB),
        p.CurvePreserveHue, p.CurveHasEndpoints) { PrinterLights = p.PrinterLights };

    private static ExposurePoint[] Points(List<(double X, double Y)> points) => points.Select(v => new ExposurePoint(v.X, v.Y)).ToArray();
    public void Apply(FrameParams p)
    {
        p.WbGains = (double[])WhiteBalance.Clone();
        p.ExposureEv = Exposure;
        p.PrinterLights = PrinterLights;
        p.BlackPoint = Black;
        p.WhitePoint = White;
        p.Contrast = Contrast;
        p.Highlights = Highlights;
        p.Shadows = Shadows;
        p.Saturation = Saturation;
        p.CurvePointsM = Master.Select(v => (v.X, v.Y)).ToList();
        p.CurvePointsR = Red.Select(v => (v.X, v.Y)).ToList();
        p.CurvePointsG = Green.Select(v => (v.X, v.Y)).ToList();
        p.CurvePointsB = Blue.Select(v => (v.X, v.Y)).ToList();
        p.CurvePreserveHue = PreserveHue;
        p.CurveHasEndpoints = HasEndpoints;
    }

    public NegativeGradeState Copy() => this with
    {
        WhiteBalance = (double[])WhiteBalance.Clone(), Master = (ExposurePoint[])Master.Clone(),
        Red = (ExposurePoint[])Red.Clone(), Green = (ExposurePoint[])Green.Clone(), Blue = (ExposurePoint[])Blue.Clone(),
    };

    public static void SelectMode(FrameParams p, bool neutral)
    {
        if (p.NeutralNegativeEnabled == neutral) return;
        if (neutral)
        {
            p.StyledGrade = Capture(p);
            (p.NeutralGrade ?? Capture(new FrameParams())).Apply(p);
        }
        else
        {
            p.NeutralGrade = Capture(p);
            p.StyledGrade?.Apply(p);
        }
        p.NeutralNegativeEnabled = neutral;
    }
}
