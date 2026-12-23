using System.Text;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using OpenRevelare.Gui.Models;

namespace OpenRevelare.Gui.Services;

/// <summary>
/// The roll record printed below the frames.
///
/// It follows a physical contact-print convention: a substantial lab record paired with
/// the roll identity, large enough to anchor a print while remaining secondary to the negatives.
/// Empty fields disappear and the remaining fields close up rather than reserving blank cells.
///
/// The left lock-up contains only the dedicated wordmark. Metadata keeps its semantic row groups,
/// but each row is packed from only the values that exist; completely empty rows disappear too.
/// </summary>
public static class SheetInfoBar
{
    private const double RefWidth = SheetDesign.ReferenceWidth;

    // A restrained CJK serif gives the lab record an archival/editorial voice while keeping
    // Chinese, Latin letters and numerals in one family rather than mixing per-glyph fallbacks.
    private static readonly FontFamily Face =
        new("Noto Serif SC, Source Han Serif SC, Songti SC, SimSun, serif");
    private static readonly FontFamily JapaneseFace =
        new("Hiragino Mincho ProN, Yu Mincho, Noto Serif CJK JP, serif");
    // Only access these from the UI compositing pass, never the grid worker.
    private static readonly Lazy<Bitmap> LightMark = new(() => LoadMark("filmglow-paper"));
    private static readonly Lazy<Bitmap> DarkMark = new(() => LoadMark("filmglow"));

    private static Bitmap LoadMark(string asset)
    {
        using var stream = Avalonia.Platform.AssetLoader.Open(
            new Uri($"avares://OpenRevelare/Assets/icons/{asset}.png"));
        return new Bitmap(stream);
    }

    /// <summary>Height the footer will occupy for a given sheet width.</summary>
    public static int HeightFor(int width) => (int)Math.Round(Metrics.Of(width).BarHeight);

    /// <summary>Render the footer at <paramref name="width"/> px. Must run on the UI thread.</summary>
    public static RenderTargetBitmap Render(RollNotes n, int width, SheetTheme theme)
    {
        var rtb = new RenderTargetBitmap(new PixelSize(width, HeightFor(width)), new Vector(96, 96));
        using (DrawingContext ctx = rtb.CreateDrawingContext())
            Draw(ctx, n, width, 0, theme);
        return rtb;
    }

    // A cached gallery JPEG contains labels from the language used at save time.
    // Reprint just the footer on the copy, preserving the cache and original metadata.
    internal static RenderTargetBitmap LocalizedCover(Bitmap cached, RollNotes? notes, SheetTheme theme)
    {
        var size = cached.PixelSize;
        var result = new RenderTargetBitmap(size, new Vector(96, 96));
        using var ctx = result.CreateDrawingContext();
        ctx.DrawImage(cached, new Rect(0, 0, size.Width, size.Height));
        int footerHeight = HeightFor(size.Width);
        if (notes is null)
            DrawBrand(ctx, new Rect(0, size.Height - footerHeight, size.Width, footerHeight), theme);
        else
            Draw(ctx, notes, size.Width, size.Height - footerHeight, theme);
        return result;
    }

    /// <summary>Draw the footer into an existing context at the given vertical offset.</summary>
    public static void Draw(DrawingContext ctx, RollNotes n, int width, double top, SheetTheme theme)
    {
        Metrics m = Metrics.Of(width);
        ctx.FillRectangle(theme.BarBg, new Rect(0, top, width, m.BarHeight));
        ctx.FillRectangle(theme.Rule, new Rect(0, top, width, m.Hairline));

        DrawBrand(ctx, new Rect(0, top, width, m.BarHeight), theme);

        double fieldsW = width - m.BrandReserveW - m.Pad;
        var rows = new[]
        {
            Filled((Loc.T("卷号"), n.RollNumber), (Loc.T("胶卷"), n.FilmStock), (Loc.T("相机"), n.CameraBody)),
            Filled((Loc.T("日期"), n.DevDate), (Loc.T("冲洗店"), n.DevLab), (Loc.T("地点"), n.Location)),
            Filled(("ISO / EI", n.FilmIso), (Loc.T("工艺"), n.DevProcess)),
            Filled((Loc.T("备注"), n.RollNote)),
        };
        var visibleRows = rows.Where(row => row.Length > 0).ToArray();
        double[] tracks = visibleRows.Any(row => row.Length == 3)
            ? ColumnTracks(fieldsW, m.ItemGap)
            : [(fieldsW - m.ItemGap) / 2, (fieldsW - m.ItemGap) / 2];
        double[] labelCols = new double[3];
        foreach ((string Label, string Value)[] row in visibleRows)
        for (int col = 0; col < row.Length; col++)
        {
            double measured = Text(row[col].Label, m.MetadataSize,
                                   theme.BarLabel, FontWeight.Medium).Width + m.LabelValueGap;
            labelCols[col] = Math.Max(labelCols[col], Math.Min(measured, tracks[col] * 0.68));
        }
        double firstY = top + (m.BarHeight - m.RowH * Math.Max(0, visibleRows.Length - 1)) / 2;

        for (int row = 0; row < visibleRows.Length; row++)
            DrawRow(ctx, m, m.BrandReserveW, firstY + row * m.RowH,
                    tracks, labelCols, visibleRows[row], theme);
    }

    private static (string Label, string Value)[] Filled(
        params (string Label, string Value)[] fields) =>
        fields.Where(field => !string.IsNullOrWhiteSpace(field.Value)).ToArray();

    private static double[] ColumnTracks(double width, double gap)
    {
        double usable = width - gap * 2;
        return [usable * 0.30, usable * 0.35, usable * 0.35];
    }

    private static void DrawRow(DrawingContext ctx, Metrics m, double x, double midY,
                                double[] tracks, double[] labelCols,
                                (string Label, string Value)[] fields,
                                SheetTheme theme)
    {
        // Let the last visible value use all remaining columns.
        int columns = tracks.Length;
        for (int i = 0; i < fields.Length; i++)
        {
            int span = i == fields.Length - 1 ? columns - i : 1;
            double cellW = tracks.Skip(i).Take(span).Sum() + m.ItemGap * (span - 1);
            DrawPair(ctx, m, x, midY, cellW, labelCols[i],
                     fields[i].Label, fields[i].Value, theme);
            x += cellW + m.ItemGap;
        }
    }

    // The same opaque panel is painted over the logo of older cached sheets in the
    // library. Keep the metadata's starting position and the photo grid untouched.
    internal static void DrawBrand(DrawingContext ctx, Rect footer, SheetTheme theme)
    {
        if (footer.Width <= 0 || footer.Height <= 0) return;
        var m = Metrics.Of((int)RefWidth);
        using var transform = ctx.PushTransform(Matrix.CreateScale(footer.Width / RefWidth,
            footer.Height / m.BarHeight) * Matrix.CreateTranslation(footer.X, footer.Y));
        ctx.FillRectangle(theme.BarBg, new Rect(0, m.Hairline, m.BrandReserveW - 21, m.BarHeight - m.Hairline));
        var mark = theme == SheetTheme.Light ? LightMark.Value : DarkMark.Value;
        ctx.DrawImage(mark, new Rect(76, 70, 108, 108));
        var word = Loc.Current == "zh"
            ? Text("片光", 70, theme.Wordmark, FontWeight.Bold)
            : Text("Filmglow", new Typeface(new FontFamily("Baskerville, Georgia, serif")), 65, theme.Wordmark);
        if (word.Width > 335)
            word = Text("Filmglow", new Typeface(new FontFamily("Baskerville, Georgia, serif")), 65 * 335 / word.Width, theme.Wordmark);
        ctx.DrawText(word, new Point(205, (m.BarHeight - word.Height) / 2));
        ctx.FillRectangle(theme.Rule, new Rect(m.BrandReserveW - 32, 54, m.Hairline, 140));
    }

    private static void DrawPair(DrawingContext ctx, Metrics m, double x, double midY,
                                 double width, double labelColW,
                                 string labelText, string valueText,
                                 SheetTheme theme)
    {
        if (string.IsNullOrWhiteSpace(valueText)) return;

        FormattedText label = Text(labelText, m.MetadataSize, theme.BarLabel, FontWeight.Medium);
        FormattedText value = Text(valueText.Trim(), m.MetadataSize,
                                   theme.BarValue, FontWeight.Bold);
        double labelLineH = label.Height;
        double valueLineH = value.Height;
        label.MaxTextHeight = labelLineH;
        label.MaxTextWidth = Math.Max(m.MetadataSize, labelColW - m.LabelValueGap);
        label.Trimming = TextTrimming.CharacterEllipsis;
        double valueX = x + labelColW;
        value.MaxTextHeight = valueLineH;
        value.MaxTextWidth = Math.Max(m.MetadataSize, width - labelColW);
        value.Trimming = TextTrimming.CharacterEllipsis;

        ctx.DrawText(label, new Point(x, midY - InkCenter(label)));
        ctx.DrawText(value, new Point(valueX, midY - InkCenter(value)));
    }

    // Align the visible letterforms, independent of the face's reserved line gap.
    private static double InkCenter(FormattedText run) =>
        run.Height + run.OverhangAfter - run.Extent / 2;

    // Fallback inside a single shaped run can mix incompatible vertical metrics
    // (e.g. 摄 and 怀 among Mincho glyphs). Pick one face for the whole field.
    private static Typeface FieldFace(string value, FontWeight weight)
    {
        string[] families = Loc.Current == "ja"
            ? ["Hiragino Mincho ProN", "Yu Mincho", "Noto Serif CJK JP", "Songti SC", "PingFang SC", "Microsoft YaHei"]
            : ["Songti SC", "Noto Serif SC", "SimSun", "PingFang SC", "Hiragino Mincho ProN"];
        foreach (string family in families)
        {
            var face = new Typeface(family, FontStyle.Normal, weight);
            if (!FontManager.Current.TryGetGlyphTypeface(face, out var font)) continue;
            bool covers = true;
            foreach (var rune in value.EnumerateRunes())
                if (!Rune.IsWhiteSpace(rune) && !font.TryGetGlyph((uint)rune.Value, out _))
                {
                    covers = false;
                    break;
                }
            if (covers) return face;
        }
        return new Typeface(Loc.Current == "ja" ? JapaneseFace : Face, FontStyle.Normal, weight);
    }

    internal static FormattedText Text(string s, double size, IBrush brush, FontWeight weight) =>
        new(s, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            FieldFace(s, weight), size, brush);

    private static FormattedText Text(string s, Typeface typeface, double size, IBrush brush) =>
        new(s, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            typeface, size, brush);

    private readonly struct Metrics
    {
        public readonly double Pad, Hairline, BarHeight, RowH;
        public readonly double BrandReserveW;
        public readonly double MetadataSize, LabelValueGap, ItemGap;

        private Metrics(double s)
        {
            Pad = SheetDesign.PaperInset * s;
            Hairline = Math.Max(1, Math.Round(2 * s));
            BarHeight = 248 * s;
            RowH = 60 * s;

            BrandReserveW = 590 * s;

            MetadataSize = 29 * s;
            LabelValueGap = 13 * s;
            ItemGap = 26 * s;
        }

        public static Metrics Of(int width) => new(width / RefWidth);
    }
}
