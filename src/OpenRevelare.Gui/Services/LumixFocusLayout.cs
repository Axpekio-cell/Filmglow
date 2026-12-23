using Avalonia;

namespace OpenRevelare.Gui.Services;

internal static class LumixFocusLayout
{
    internal static (Rect ImageRect, double Scaling) Calculate(Size view, PixelSize pixels,
        double displayScaling, int zoom, Point anchor)
    {
        double scaling = zoom <= 0
            ? Math.Min(view.Width / pixels.Width, view.Height / pixels.Height)
            : (1 << (zoom - 1)) / displayScaling;
        double width = pixels.Width * scaling, height = pixels.Height * scaling;
        double x = AxisOrigin(view.Width, width, anchor.X);
        double y = AxisOrigin(view.Height, height, anchor.Y);
        if (zoom > 0)
        {
            x = Math.Round(x * displayScaling) / displayScaling;
            y = Math.Round(y * displayScaling) / displayScaling;
        }
        return (new Rect(x, y, width, height), scaling);
    }

    internal static Point AnchorAt(Point point, Rect image) =>
        new((point.X - image.X) / image.Width, (point.Y - image.Y) / image.Height);

    private static double AxisOrigin(double viewport, double image, double anchor) =>
        image <= viewport ? (viewport - image) / 2 : Math.Clamp(viewport / 2 - anchor * image, viewport - image, 0);
}
