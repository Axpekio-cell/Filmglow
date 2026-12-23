using Avalonia;
using Avalonia.Media.Imaging;
using OpenRevelare.Gui.Services;

namespace OpenRevelare.Gui.Controls;

/// <summary>Read the paper gutters of a saved gallery index. Old sheets don't store
/// cell coordinates. Never associate a partial set of rectangles with frame numbers.</summary>
internal static class IndexFrames
{
    internal static unsafe Rect[] Read(Bitmap sheet, int count)
    {
        int w = sheet.PixelSize.Width, h = sheet.PixelSize.Height;
        if (count < 1 || w < 160 || h < 120 || (long)w * h > 16_000_000 ||
            sheet.Format?.BitsPerPixel != 32) return [];
        var rgba = new byte[w * h * 4];
        fixed (byte* ptr = rgba)
            sheet.CopyPixels(new PixelRect(0, 0, w, h), (IntPtr)ptr, rgba.Length, w * 4);
        int sample = (2 * w + 2) * 4;
        bool Ink(int pos)
        {
            int k = pos * 4;
            return Math.Abs(rgba[k] - rgba[sample]) > 25 ||
                   Math.Abs(rgba[k+1] - rgba[sample+1]) > 25 ||
                   Math.Abs(rgba[k+2] - rgba[sample+2]) > 25;
        }

        int end = h - SheetInfoBar.HeightFor(w);
        if (end < 40) return [];
        var rows = new int[end];
        for (int y = 0; y < end; ++y)
            for (int x = 0; x < w; x += 2)
                if (Ink(y * w + x)) rows[y]++;
        var frames = new List<Rect>();
        foreach (var (top, bottom) in Bands(rows, w / 45, 3, h / 32))
        {
            var cols = new int[w];
            for (int y = top; y < bottom; y += 2)
                for (int x = 0; x < w; x++)
                    if (Ink(y * w + x)) cols[x]++;
            foreach (var (left, right) in Bands(cols, (bottom - top) / 14, 2, w / 45))
            {
                double aspect = (double)(right - left) / (bottom - top);
                if (aspect < .16 || aspect > 5.5) return [];
                frames.Add(new Rect(left, top, right - left, bottom - top));
            }
        }
        return frames.Count == count ? frames.ToArray() : [];
    }

    private static IEnumerable<(int Start, int End)> Bands(int[] line, int threshold, int gap, int min)
    {
        int start = -1, last = 0;
        for (int i = 0; i < line.Length + gap; i++)
        {
            if (i < line.Length && line[i] > threshold)
            {
                if (start < 0) start = i;
                last = i;
            }
            else if (start >= 0 && i - last >= gap)
            {
                if (last + 1 - start >= min) yield return (start, last + 1);
                start = -1;
            }
        }
    }
}
