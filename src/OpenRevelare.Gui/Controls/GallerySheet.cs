using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using OpenRevelare.Gui.Services;
using OpenRevelare.Gui.Models;

namespace OpenRevelare.Gui.Controls;

/// <summary>Fit a cached print to the mount, including rolls with the previous wordmark.</summary>
public sealed class GallerySheet : Control
{
    public static readonly StyledProperty<Bitmap?> SourceProperty =
        AvaloniaProperty.Register<GallerySheet, Bitmap?>(nameof(Source));
    public Bitmap? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public static readonly StyledProperty<RollNotes?> NotesProperty =
        AvaloniaProperty.Register<GallerySheet, RollNotes?>(nameof(Notes));
    public RollNotes? Notes
    {
        get => GetValue(NotesProperty);
        set => SetValue(NotesProperty, value);
    }

    static GallerySheet() => AffectsRender<GallerySheet>(SourceProperty, NotesProperty);

    public override void Render(DrawingContext context)
    {
        if (Source is not { } sheet || Bounds.Width <= 0 || Bounds.Height <= 0) return;
        var px = sheet.PixelSize;
        double scale = Math.Min(Bounds.Width / px.Width, Bounds.Height / px.Height);
        var page = new Rect(Bounds.Size).CenterRect(new Rect(0, 0, px.Width * scale, px.Height * scale));
        context.DrawImage(sheet, page);
        double height = SheetInfoBar.HeightFor(px.Width) * scale;
        var footer = new Rect(page.X, page.Bottom - height, page.Width, height);
        if (Notes is not { } notes)
        {
            SheetInfoBar.DrawBrand(context, footer, SheetTheme.For(Settings.Current.SheetStyle));
            return;
        }

        // Draw at a common design size to keep the label grid identical at thumbnail scale.
        const int width = (int)SheetDesign.ReferenceWidth;
        using var transform = context.PushTransform(Matrix.CreateScale(footer.Width / width,
            height / SheetInfoBar.HeightFor(width)) * Matrix.CreateTranslation(footer.X, footer.Y));
        SheetInfoBar.Draw(context, notes, width, 0, SheetTheme.For(Settings.Current.SheetStyle));
    }
}
