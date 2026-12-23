namespace OpenRevelare.Core;

public readonly record struct ExposurePoint(double X, double Y);

/// <summary>The four source-space corners of a drawn exposure box, in perimeter order.</summary>
public readonly record struct ExposureRegion(ExposurePoint A, ExposurePoint B, ExposurePoint C, ExposurePoint D)
{
    public static ExposureRegion Rectangle((double X, double Y, double W, double H) r)
        => new(new(r.X, r.Y), new(r.X + r.W, r.Y), new(r.X + r.W, r.Y + r.H), new(r.X, r.Y + r.H));

    public ExposureRegion Transform(Func<ExposurePoint, ExposurePoint> map)
        => new(map(A), map(B), map(C), map(D));

    public (double X, double Y, double W, double H) Bounds()
    {
        double left = Math.Min(Math.Min(A.X, B.X), Math.Min(C.X, D.X));
        double top = Math.Min(Math.Min(A.Y, B.Y), Math.Min(C.Y, D.Y));
        double right = Math.Max(Math.Max(A.X, B.X), Math.Max(C.X, D.X));
        double bottom = Math.Max(Math.Max(A.Y, B.Y), Math.Max(C.Y, D.Y));
        return (left, top, right - left, bottom - top);
    }

    public bool Contains(double x, double y)
    {
        double a = Edge(A, B, x, y), b = Edge(B, C, x, y), c = Edge(C, D, x, y), d = Edge(D, A, x, y);
        return (a >= 0 && b >= 0 && c >= 0 && d >= 0) || (a <= 0 && b <= 0 && c <= 0 && d <= 0);
    }

    private static double Edge(ExposurePoint a, ExposurePoint b, double x, double y)
        => (b.X - a.X) * (y - a.Y) - (b.Y - a.Y) * (x - a.X);
}
