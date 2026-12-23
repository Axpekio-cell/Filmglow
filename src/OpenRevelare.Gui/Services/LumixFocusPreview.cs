using Avalonia.Media.Imaging;
using OpenRevelare.Core;
using OpenRevelare.Gui.Interop;

namespace OpenRevelare.Gui.Services;

internal sealed record LumixFocusPreview(Bitmap Image, int SourceWidth, int SourceHeight, bool Regional, string ExposureText = "")
{
    public static LumixFocusPreview FromRaw(string path, double centerX, double centerY, CancellationToken cancellation, bool diagnoseSlide = false)
    {
        cancellation.ThrowIfCancellationRequested();
        ImageBuffer image;
        int width, height;
        ImageBuffer? overview = null;
        // The regular S5M2X picture fits in memory. A 96 MP high-resolution RAW is
        // displayed as a native-pixel neighborhood around the selected point.
        long estimated = RawDecode.EstimateDecodePixels(path);
        bool regional = estimated > 36_000_000 ||
            (PhysicalMemory.TryGetAvailableBytes(out long available) && available < 1_500_000_000);
        if (regional)
        {
            (var previews, var sourceWidth, var sourceHeight) = RawDecode.DecodeRawDownsampled(path, RawDecode.FbddMode.Off, [640],
                RawDecode.Demosaic.Preview);
            overview = previews[0];
            width = sourceWidth; height = sourceHeight;
            cancellation.ThrowIfCancellationRequested();
            int patchWidth = Math.Min(width, 1600), patchHeight = Math.Min(height, 1200);
            int x = Math.Clamp((int)Math.Round(centerX * width) - patchWidth / 2, 0, width - patchWidth);
            int y = Math.Clamp((int)Math.Round(centerY * height) - patchHeight / 2, 0, height - patchHeight);
            var (slice, x0, y0) = RawDecode.DecodeRawRegion(path, RawDecode.RawBackend.LibRaw, RawDecode.FbddMode.Off,
                x, y, patchWidth, patchHeight, width, height)
                ?? throw new InvalidDataException("这张 RAW 无法读取全分辨率局部");
            image = Geometry.ApplyCrop(slice, ((double)(x - x0) / slice.Width, (double)(y - y0) / slice.Height,
                (double)patchWidth / slice.Width, (double)patchHeight / slice.Height));
        }
        else
        {
            image = RawDecode.DecodeRaw(path);
            (width, height) = (image.Width, image.Height);
        }

        cancellation.ThrowIfCancellationRequested();
        string exposureText = "";
        if (diagnoseSlide)
        {
            try
            {
                var area = PositivePictureArea.Find(Resample.Box(overview ?? image, 900));
                exposureText = area is { } selected
                    ? SlideExposureReport.Read(path, selected, cancellation).Description
                    : "未能可靠识别成像区，请接收 RAW 后在修片中框选检查。";
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or ArgumentException)
            {
                exposureText = "RAW 曝光检查失败 · " + ex.Message;
            }
        }
        var cameraToWorking = CameraCharacterization.ToWorking(RawDecode.CameraToSrgbMatrix(path));
        NegativeView.Prepare(image.Data, RawDecode.CameraWhiteBalance(path), cameraToWorking);
        NegativeView.ToDisplay(image.Data, ColorSpaces.Srgb);
        cancellation.ThrowIfCancellationRequested();
        return new LumixFocusPreview(BitmapConvert.ToBitmap(image), width, height, regional, exposureText);
    }
}
