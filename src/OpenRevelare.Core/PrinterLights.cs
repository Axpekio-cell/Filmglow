namespace OpenRevelare.Core;

/// <summary>Subtractive digital printer lights. One point is 0.025 optical density.
/// C/M/Y reduce red/green/blue respectively; D reduces all channels. Values are finishing
/// controls, independent of the negative's measured endpoints and camera characterization.</summary>
public readonly record struct PrinterLights(int C, int M, int Y, int D)
{
    public const int Limit = 50;
    public const double DensityPerPoint = .025;
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsIdentity => C == 0 && M == 0 && Y == 0 && D == 0;
    public PrinterLights Clamp() => new(Math.Clamp(C, -Limit, Limit), Math.Clamp(M, -Limit, Limit),
        Math.Clamp(Y, -Limit, Limit), Math.Clamp(D, -Limit, Limit));

    internal void Apply(float[] working, bool monochrome)
    {
        var lights = Clamp();
        if (monochrome) lights = lights with { C = 0, M = 0, Y = 0 };
        if (lights.IsIdentity) return; // Old projects retain exactly the same pixels.
        double rGain = Math.Pow(10, -DensityPerPoint * (lights.C + lights.D));
        double gGain = Math.Pow(10, -DensityPerPoint * (lights.M + lights.D));
        double bGain = Math.Pow(10, -DensityPerPoint * (lights.Y + lights.D));
        var toRgb = ColorSpaces.Convert(ColorPipeline.Working, ColorSpaces.Srgb);
        var toWorking = ColorSpaces.Convert(ColorSpaces.Srgb, ColorPipeline.Working);
        var matrix = new double[3, 3];
        double[] gains = [rGain, gGain, bGain];
        for (int row = 0; row < 3; row++)
        for (int col = 0; col < 3; col++)
        for (int k = 0; k < 3; k++) matrix[row, col] += toWorking[row, k] * gains[k] * toRgb[k, col];
        OutputRender.ApplyMatrix(working, matrix, ColorPipeline.Working, GamutMapping.PreserveExtended);
    }
}
