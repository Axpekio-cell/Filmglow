using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using OpenRevelare.Core;
using OpenRevelare.Gui.Interop;
using OpenRevelare.Gui.Models;
using OpenRevelare.Gui.Services;
using OpenRevelare.Presentation;

namespace OpenRevelare.Gui.ViewModels;

/// <summary>
/// <see cref="MainViewModel"/> —— 全分辨率导出。
/// </summary>
public partial class MainViewModel
{
    // ── Export (full resolution) ────────────────────────────────────────────────
    public async Task ExportAsync(string path, ExportOptions opt)
    {
        if (CurrentFrame is not { } frame || !HasImage) return;
        if (!CanExportProject()) return;
        if (!TryBeginLongTask(Loc.T("正在导出 …"), out var owner)) return;
        CancellationToken ct = owner.Token;
        try
        {
            opt = opt.Clone();
            FrameParams p = BuildParams();
            string srcPath = frame.Path;
            // Overwrite stays the rule for a single export: the save dialog already asked, and the
            // format came from the options dialog rather than being guessed from the extension.
            if (Path.GetDirectoryName(Path.GetFullPath(path)) is { } outDir) ExportFile.CleanupStale(outDir);
            FrameParams ep = ForExport(p, opt);
            ColorPipelineVersion pipelineVersion = _colorPipelineVersion;
            TiffInputAssumption tiffInputAssumption = _tiffInputAssumption;
            var exportBox = SplitCropOf(frame);
            await PreparePhotoExportAsync();
            JpegIO.JpegFit? fit = await Task.Run(() =>
                ExportPhoto(srcPath, exportBox, ep, path, opt, pipelineVersion, tiffInputAssumption, ct), ct);
            StatusText = Loc.F($"已导出：{Path.GetFileName(path)} · {opt.Summary()}") + DescribeFit(fit);
        }
        catch (OperationCanceledException) { StatusText = Loc.T("导出已取消"); }
        catch (Exception ex)
        {
            StatusText = Loc.T("导出失败：") + ex.Message;
        }
        finally { EndPhotoExport(owner); }
    }

    internal bool PhotoExportActive => _photoExportActive;
    private bool _photoExportActive;
    private TaskCompletionSource? _patchExportWait;

    private async Task PreparePhotoExportAsync()
    {
        _photoExportActive = true;
        _patchIdleCts?.Cancel();
        _patchCts?.Cancel();
        _patchQueued = null;
        if (_patchRunning)
        {
            _patchExportWait = new(TaskCreationOptions.RunContinuationsAsynchronously);
            await _patchExportWait.Task;
            _patchExportWait = null;
        }
        Patch = null;
        _regionSlot = null;
        _detailRawCache.Clear();
        _patchDirty = false;
        // The slot gate can be held across a decode. Keep any wait off the UI thread.
        await Task.Run(() => { lock (_fullSlotGate) _fullSlot = null; });
    }

    private void EndPhotoExport(CancellationTokenSource owner)
    {
        _photoExportActive = false;
        EndLongTask(owner);
        ReleaseBulkBuffers();
    }

    // ══ Sharp patch (local full-resolution zoom) ════════════════════════════════
    //
    // The cached preview is box-downsampled 6× on a 60 MP frame, so zooming magnifies preview
    // pixels and invents nothing — focus, grain and sharpness are simply not visible in the GUI.
    // Past a zoom threshold the view asks for the visible slice to be re-rendered from the
    // ORIGINAL pixels (RegionRender), and blits it over the corresponding part of the preview.
    //
    // Ported from the Python GUI's _HiresWorker, including the two things that make it feel
    // right rather than merely correct: the request carries a pan margin so small movements
    // reuse the patch, and the RESULT carries the rectangle it actually covers — the request is
    // rounded to whole displayed pixels, and blitting against the asked-for rect instead of the
    // realised one lands the patch fractionally off, where it shimmers against the preview.

    /// <summary>A rendered patch and the normalised rect of the displayed frame it covers.</summary>
    public sealed record SharpPatch(
        Bitmap Image,
        RenderedFrame Frame,
        PresentationScene Scene,
        double X,
        double Y,
        double W,
        double H, int Factor = 1);

    // Property is `Patch`, not `SharpPatch` — a generated property may not share its name
    // with the type it holds.
    [ObservableProperty] private SharpPatch? _patch;

    partial void OnPatchChanging(SharpPatch? oldValue, SharpPatch? newValue)
    {
        if (!ReferenceEquals(oldValue?.Image, newValue?.Image)) Retire(oldValue?.Image);
    }

    partial void OnPatchChanged(SharpPatch? value) => InvalidatePresentation();

    // Diagnostic masks are separate normalized layers, above both the base and the detail image.
    internal static string DetailCaption(int factor, bool clipping, bool sprocket) =>
        (factor == 1 ? Loc.T("原图") : Loc.F($"原图 1/{factor}")) +
        (clipping || sprocket ? " · " + Loc.T("预览蒙版") : "");

    /// <summary>The most a patch may be grown past what is visible, per side. Beyond this the
    /// extra pixels stop buying seam-free pans and start being render time nobody sees.</summary>
    private const double MaxRoiGrowth = 1.7;

    /// <summary>
    /// Grow <paramref name="roi"/> about its centre to use up <see cref="RegionRender.MaxSourcePixels"/>,
    /// given that it currently costs <paramref name="cost"/> source pixels. Clamped to the frame
    /// and to <see cref="MaxRoiGrowth"/>; never shrinks.
    /// </summary>
    internal static RegionRender.Roi GrowRoiIntoBudget(RegionRender.Roi roi, long cost)
    {
        if (cost <= 0) return roi;
        double linear = Math.Min(MaxRoiGrowth, Math.Sqrt(RegionRender.MaxSourcePixels / (double)cost));
        if (linear <= 1.0) return roi;

        double w = Math.Min(1.0, roi.W * linear), h = Math.Min(1.0, roi.H * linear);
        double cx = roi.X + roi.W / 2, cy = roi.Y + roi.H / 2;
        // Centred, then slid back inside the frame — which is what keeps a patch near an edge as
        // wide as one in the middle rather than losing the half that fell outside.
        double x = Math.Clamp(cx - w / 2, 0, 1 - w);
        double y = Math.Clamp(cy - h / 2, 0, 1 - h);
        return new RegionRender.Roi(x, y, w, h);
    }

    private CancellationTokenSource? _patchCts;
    private int _patchToken;

    // Single-flight, with a trailing re-fire — the same shape as the source's _hires_pending.
    //
    // A wheel gesture is a dozen notches in a second and each one asks for a patch. Cancelling
    // the previous request is not enough: cancellation is only observed BETWEEN steps, so
    // several requests sail into the full-resolution decode together, and before the lock in
    // LoadFullLinear they each decoded their own ~690 MB copy. Measured: the process reached
    // 3.8 GB after one wheel gesture.
    //
    // So at most one render runs. Anything asked for while it does is remembered as the LATEST
    // wanted region and fired once, when the running one finishes — the intermediate zoom levels
    // the wheel passed through are never worth rendering anyway.
    private volatile bool _patchRunning;
    internal readonly record struct DetailRequest(int FrameVersion, RegionRender.Roi Roi, SourceStamp Source)
    {
        internal bool Matches(int frameVersion, RegionRender.Roi roi, string path) =>
            FrameVersion == frameVersion && Roi == roi && Source == SourceStamp.TryCapture(path);
    }
    private DetailRequest? _requestedPatch;
    private RegionRender.Roi? _patchQueued;

    /// <summary>The decoded source rectangle the last patches were built from, kept so a small
    /// pan does not re-decode. Frame-space origin + the pixels.</summary>
    private sealed record RegionSlot(
        string Path,
        ColorPipelineVersion PipelineVersion,
        TiffInputAssumption TiffInputAssumption,
        WorkingFrame Working,
        int X0,
        int Y0,
        int X1,
        int Y1,
        SourceStamp Source, int Factor = 1, int GridWidth = 0, int GridHeight = 0);
    private RegionSlot? _regionSlot;
    private readonly DetailRawCache _detailRawCache;

    /// <summary>
    /// Ceiling on the decoded slice, in source pixels — and, because of where the time goes, the
    /// thing that decides how often pixel-peeping has to wait at all.
    ///
    /// A region decode is ~94% unpack, which is whole-file and cannot be narrowed: the crop box
    /// only saves demosaic and output. So the box costs almost the same whatever size it is, and
    /// decoding the SMALLEST box that satisfies the request is the worst of both — the same
    /// second of unpack, and a cache that the next pan or zoom-out immediately misses, buying
    /// another second. Decoding the LARGEST box the memory budget allows costs the same second
    /// once and then answers every subsequent request in the area for free.
    ///
    /// 16 MP is ~190 MB as float RGB, on the order of the full-resolution slot the export path
    /// already holds, and it only exists while the user is zoomed in. On a frame at or below it
    /// the whole file is taken in one go and nothing in that frame ever decodes twice.
    /// </summary>
    private const long RegionSlotMaxPixels = 16_000_000;

    /// <summary>
    /// Grow <paramref name="need"/> about its own centre to fill <see cref="RegionSlotMaxPixels"/>,
    /// clamped to the frame. Keeps the need's aspect so the slack is spread the way a pan is
    /// likely to use it, and never shrinks the request.
    /// </summary>
    internal static (int X0, int Y0, int X1, int Y1) ExpandToSlotBudget(
        (int X0, int Y0, int X1, int Y1) need, int frameW, int frameH)
    {
        long frame = (long)frameW * frameH;
        if (frame <= RegionSlotMaxPixels) return (0, 0, frameW, frameH);   // take it whole

        double w = Math.Max(1, need.X1 - need.X0), h = Math.Max(1, need.Y1 - need.Y0);
        // Area scales with the square of a linear factor applied to both sides.
        double grow = Math.Sqrt(RegionSlotMaxPixels / (w * h));
        if (grow <= 1.0) return need;

        double cx = (need.X0 + need.X1) / 2.0, cy = (need.Y0 + need.Y1) / 2.0;
        double hw = w * grow / 2.0, hh = h * grow / 2.0;
        int x0 = (int)Math.Max(0, Math.Floor(cx - hw)), y0 = (int)Math.Max(0, Math.Floor(cy - hh));
        int x1 = (int)Math.Min(frameW, Math.Ceiling(cx + hw)), y1 = (int)Math.Min(frameH, Math.Ceiling(cy + hh));
        // Clamping at one edge frees budget the other side can use, which is what keeps a patch
        // near a border as well cached as one in the middle.
        return (Math.Min(x0, need.X0), Math.Min(y0, need.Y0),
                Math.Max(x1, need.X1), Math.Max(y1, need.Y1));
    }

    /// <summary>
    /// The decoded slice covering <paramref name="need"/>, from the cache when it already does.
    /// Null means this source cannot be region-decoded and the caller should fall back.
    /// Runs on the patch worker thread; the slot is only touched from there and from the
    /// UI-thread invalidation points, which never overlap because patches are single-flight.
    /// </summary>
    private WorkingFrame? RegionSliceFor(
        string path,
        (int X0, int Y0, int X1, int Y1) need,
        int frameW,
        int frameH,
        ColorPipelineVersion pipelineVersion,
        TiffInputAssumption tiffInputAssumption)
    {
        using var regionTrace = RenderTrace.Scope("zoom.region-read");
        SourceStamp stamp = SourceStamp.Capture(path);
        if (_regionSlot is { Factor: 1 } s && string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase)
            && s.Source == stamp
            && s.PipelineVersion == pipelineVersion
            && s.TiffInputAssumption == tiffInputAssumption
            && s.X0 <= need.X0 && s.Y0 <= need.Y0 && s.X1 >= need.X1 && s.Y1 >= need.Y1)
            return s.Working;

        // A full-resolution decode may already be resident from dust analysis or a source that
        // cannot be region-decoded. Reuse it for requests covered by the same source grid.
        FullSlot? full;
        lock (_fullSlotGate) full = _fullSlot;
        if (full is { Box: null }
            && full.Source == stamp
            && string.Equals(full.Path, path, StringComparison.OrdinalIgnoreCase)
            && full.PipelineVersion == pipelineVersion
            && full.TiffInputAssumption == tiffInputAssumption
            // Only when it really is THIS frame's grid. A split roll's full slot holds the whole
            // scan while frameW/frameH are derived by scaling the region entry back up, and the
            // two can land a pixel or two apart — enough to offset every patch on the frame.
            && full.Working.Pixels.Width == frameW
            && full.Working.Pixels.Height == frameH)
        {
            _regionSlot = new RegionSlot(
                path, pipelineVersion, tiffInputAssumption, full.Working,
                0, 0, full.Working.Pixels.Width, full.Working.Pixels.Height, stamp);
            return full.Working;
        }

        var (x0, y0, x1, y1) = ExpandToSlotBudget(need, frameW, frameH);

        (WorkingFrame Slice, int X0, int Y0)? DecodeRegion() => ImageIo.LoadWorkingRegion(
            path, x0, y0, x1 - x0, y1 - y0, frameW, frameH,
            pipelineVersion, ColorManagement, tiffInputAssumption);
        (WorkingFrame Slice, int X0, int Y0)? decoded;
        try
        {
            decoded = RawDecode.IsRawExtension(path)
                ? ImageIo.WithWindowSource(path, pipelineVersion, ColorManagement, tiffInputAssumption,
                    source => ((WorkingFrame Slice, int X0, int Y0)?)(source.Read(x0, y0, x1 - x0, y1 - y0, 1), x0, y0),
                    _detailRawCache)
                : DecodeRegion();
        }
        catch (RawDecode.UnsupportedWindowException) { decoded = DecodeRegion(); }
        if (decoded is not ({ } working, int gx, int gy)) return null;
        stamp.RequireCurrent();
        DecodedSources.Track(working, stamp);
        _regionSlot = new RegionSlot(
            path,
            pipelineVersion,
            tiffInputAssumption,
            working,
            gx,
            gy,
            gx + working.Pixels.Width,
            gy + working.Pixels.Height, stamp);
        return working;
    }

    // At shallow zoom the field of view can still cover most of a 96 MP negative.
    // Read full-quality sensor rows, then box-filter on a source-aligned grid.
    // Only this reduced slice and one decode strip need to coexist.
    private RenderedRegion RenderScaledDetail(string path, SourceStamp stamp, int frameW, int frameH,
        FrameParams p, RegionRender.Roi roi, int factor, ColorPipelineVersion version,
        TiffInputAssumption assumption, bool negative, double[]? wb, CancellationToken ct)
    {
        var slot = _regionSlot;
        bool sameGrid = slot is not null && slot.Factor == factor && slot.Source == stamp &&
            slot.PipelineVersion == version && slot.TiffInputAssumption == assumption;
        int w = sameGrid ? slot!.GridWidth : frameW / factor;
        int h = sameGrid ? slot!.GridHeight : frameH / factor;
        var b = RegionRender.RequiredSourceBounds(w, h, p, roi);
        if (!sameGrid || slot!.X0 > b.X0 || slot.Y0 > b.Y0 || slot.X1 < b.X1 || slot.Y1 < b.Y1)
        {
            _regionSlot = null;
            WorkingFrame working = ImageIo.WithWindowSource(path, version, ColorManagement, assumption, source =>
            {
                // A split preview describes a rounded crop. Use the actual source grid
                // once it is open, even when the inferred dimensions differ by one pixel.
                w = Math.Max(1, source.Width / factor);
                h = Math.Max(1, source.Height / factor);
                b = RegionRender.RequiredSourceBounds(w, h, p, roi);
                int width = b.X1 - b.X0, height = b.Y1 - b.Y0;
                long? free = _previewAvailableBytes();
                int stripPixels = free is >= (1L << 30) ? 8_000_000 : 2_000_000;
                int rows = Math.Clamp(stripPixels / (width * factor) / factor, 1, height);
                var buffer = new ImageBuffer(width, height);
                WorkingFrame? first = null;
                for (int y = 0; y < height; y += rows)
                {
                    ct.ThrowIfCancellationRequested();
                    int count = Math.Min(rows, height - y);
                    var strip = source.Read(b.X0 * factor, (b.Y0 + y) * factor,
                        width * factor, count * factor, factor);
                    if (strip.Pixels.Width != width || strip.Pixels.Height != count)
                        throw new InvalidDataException("The decoded detail strip has an unexpected size.");
                    first ??= strip;
                    Array.Copy(strip.Pixels.Data, 0, buffer.Data, y * width * 3, strip.Pixels.Data.Length);
                }
                return first!.WithPixels(buffer.InheritSourceFrom(first.Pixels));
            }, _detailRawCache);
            ct.ThrowIfCancellationRequested();
            stamp.RequireCurrent();
            slot = new(path, version, assumption, working, b.X0, b.Y0, b.X1, b.Y1, stamp, factor, w, h);
            _regionSlot = slot;
        }
        return RegionRender.RenderFromSlice(slot.Working, slot.X0, slot.Y0, w, h, p, roi,
            version, ColorManagement, negative, wb);
    }

    // True once a patch has actually been rendered, i.e. there is something to clean up. Editing
    // without ever zooming in must not trigger a compacting collection on every pause.
    private bool _patchDirty;
    private CancellationTokenSource? _patchIdleCts;

    /// <summary>
    /// Debounced tidy-up after the user stops pixel-peeping.
    ///
    /// Release intermediate buffers after cancellation, rendering or returning to fit.
    /// At fit the decoded slice can also be dropped.
    /// </summary>
    private async void SchedulePatchCleanup()
    {
        if (_photoExportActive || !_patchDirty) return;
        _patchIdleCts?.Cancel();
        var cts = new CancellationTokenSource();
        _patchIdleCts = cts;
        try { await Task.Delay(1500, cts.Token); } catch (OperationCanceledException) { return; }
        if (_patchRunning || _patchQueued is not null || !_patchDirty) return;

        _patchDirty = false;
        if (Patch is null)
        {
            _regionSlot = null;
            _detailRawCache.Clear();
            lock (_fullSlotGate) _fullSlot = null;
        }
        ReleaseBulkBuffers();
    }

    /// <summary>Drop the patch — the preview underneath is authoritative again. Called whenever
    /// the render changes (any edit) or the user zooms back out.</summary>
    public void ClearSharpPatch()
    {
        _patchCts?.Cancel();
        _patchToken++;
        _requestedPatch = null;
        _patchQueued = null;   // whatever was waiting is for a view/render that no longer exists
        if (Patch is not null) Patch = null;
        SchedulePatchCleanup();
    }

    /// <summary>
    /// Request a sharp patch covering <paramref name="roi"/> (normalised, in displayed-frame
    /// coordinates). A superseded request is cancelled. Large views use source-filtered strips
    /// while smaller regions retain every original pixel.
    /// </summary>
    public async Task RequestSharpPatchAsync(RegionRender.Roi roi)
    {
        using var patchTrace = RenderTrace.Scope("zoom.patch.total");
        if (_photoExportActive || CurrentFrame is not { } frame || !HasImage) return;
        CancelPreviewWarmup();
        // The before-edits view strips Stage 2 from a chain the region renderer applies whole, so
        // there is no matching patch to render and the (soft) preview stands in. The NEGATIVE view
        // does have one — see the negative flag threaded below.
        if (_showingBeforeEdits) return;
        bool negative = _showingNegative;
        // Read on the UI thread, where CurrentFrame is safe to touch, and captured for the
        // background render — the patch must carry the same gain as the preview it lands on.
        double[]? negativeWb = negative ? CurrentNegativeWb() : null;

        FrameParams p = WithDustReviewPreview(BuildParams());
        string srcPath = frame.Path;
        int frameW, frameH;

        // A split-only cache may have just the rounded margin's dimensions.
        var splitPre = SplitCropOf(frame);
        var fullEntry = _previews.Get(PreviewKey(srcPath, null));
        if (fullEntry is not null)
            (frameW, frameH) = (fullEntry.SourceWidth, fullEntry.SourceHeight);
        else if (splitPre is { } sp && _previews.Get(PreviewKey(srcPath, sp)) is { } part)
            (frameW, frameH) = ((int)Math.Round(part.SourceWidth / Math.Max(sp.W, 1e-9)),
                                (int)Math.Round(part.SourceHeight / Math.Max(sp.H, 1e-9)));
        else return;
        // Layout and progress notifications can repeat a request without moving the
        // viewport. Edits/frame switches invalidate this identity in ClearSharpPatch.
        if (_patchCts is { IsCancellationRequested: false } && (_patchRunning || Patch is not null)
            && _requestedPatch?.Matches(_switchToken, roi, srcPath) == true)
            return;
        // One at a time; the newest request wins the queue slot.
        if (_patchRunning) { _patchQueued = roi; _patchCts?.Cancel(); return; }

        if (negative) p.SprocketEnabled = false; // a negative viewer never paints a positive mask
        var maskReference = !p.IsPositiveFilm && p.SprocketEnabled && p.SprocketAutomatic35mm
            ? fullEntry?.Working.Pixels : null;
        var geometry = p;
        if (maskReference is not null)
        {
            geometry = p.Clone();
            geometry.SprocketEnabled = false; // global rows are measured on the whole preview below
        }
        var requested = roi;
        long cost = RegionRender.SourcePixelsFor(frameW, frameH, geometry, roi);
        int factor = 1;
        if (cost <= RegionRender.MaxSourcePixels)
            roi = GrowRoiIntoBudget(roi, cost);
        else
        {
            // Bound both the inputs (lens halos, global masks) and the output patch.
            var (displayW, displayH) = RegionRender.DisplayedSize(frameW, frameH, p);
            double pixels = Math.Max(cost, displayW * roi.W * displayH * roi.H);
            factor = Math.Min(Math.Min(frameW, frameH),
                (int)Math.Ceiling(Math.Sqrt(pixels / 4_000_000d)));
        }

        _patchRunning = true;

        _patchCts?.Cancel();
        var cts = new CancellationTokenSource();
        _patchCts = cts;
        int tok = ++_patchToken;

        ColorPipelineVersion pipelineVersion = _colorPipelineVersion;
        TiffInputAssumption tiffInputAssumption = _tiffInputAssumption;
        bool needsDecode = _fullSlot is null || _fullSlot.Box is not null
                           || _fullSlot.PipelineVersion != pipelineVersion
                           || _fullSlot.TiffInputAssumption != tiffInputAssumption
                           || !string.Equals(_fullSlot.Path, srcPath, StringComparison.OrdinalIgnoreCase);
        if (needsDecode) ReportBackground(Loc.T("载入全分辨率 …"));
        try
        {
            SourceStamp patchSource = SourceStamp.Capture(srcPath);
            _requestedPatch = new DetailRequest(_switchToken, requested, patchSource);
            _patchDirty = true;
            var result = await Task.Run(() =>
            {
                SetSlideCameraWhiteBalance(p, srcPath);
                if (maskReference is not null) p = Pipeline.WithPreviewPerforations(maskReference, p);
                cts.Token.ThrowIfCancellationRequested();
                RenderedRegion region;
                if (factor > 1)
                    region = ExportExecution.RunLowMemory(() => RenderScaledDetail(srcPath, patchSource,
                        frameW, frameH, p, roi, factor, pipelineVersion, tiffInputAssumption,
                        negative, negativeWb, cts.Token));
                else
                {
                    // Same bounds either way — the two views now share a geometry chain, so they
                    // read the same rectangle of the same file. Kept as the named call because it
                    // states which view is being asked for, and because getting this wrong is silent:
                    // a region decode sized off the other view hands back a patch of somewhere else.
                    var need = negative
                        ? RegionRender.RequiredSourceBoundsNegative(frameW, frameH, p, roi)
                        : RegionRender.RequiredSourceBounds(frameW, frameH, p, roi);
                    WorkingFrame? slice = RegionSliceFor(
                        srcPath,
                        need,
                        frameW,
                        frameH,
                        pipelineVersion,
                        tiffInputAssumption);
                    cts.Token.ThrowIfCancellationRequested();
                    if (slice is not null)
                    {
                        RegionSlot s = _regionSlot!;
                        region = RegionRender.RenderFromSlice(
                            slice,
                            s.X0,
                            s.Y0,
                            frameW,
                            frameH,
                            p,
                            roi,
                            pipelineVersion,
                            ColorManagement,
                            negative,
                            negativeWb);
                    }
                    else
                    {
                        // The DNG-Converter backend cannot region-decode. Fall back to the whole
                        // frame, which is what this path always used to do.
                        WorkingFrame full = LoadFullWorking(
                            srcPath,
                            pipelineVersion,
                            tiffInputAssumption);
                        cts.Token.ThrowIfCancellationRequested();
                        region = RegionRender.Render(
                            full,
                            p,
                            roi,
                            pipelineVersion,
                            ColorManagement,
                            negative,
                            negativeWb);
                    }
                }
                cts.Token.ThrowIfCancellationRequested();
                PresentationScene scene = ConvertPreviewScene(region.Frame);
                RegionRender.Roi realised = region.Realised;
                return new SharpPatch(
                    BuildFallbackBitmap(region.Frame, scene),
                    region.Frame,
                    scene,
                    realised.X,
                    realised.Y,
                    realised.W,
                    realised.H, factor);
            }, cts.Token);

            if (tok != _patchToken || cts.IsCancellationRequested || !patchSource.IsCurrent)
            { result?.Image.Dispose(); return; }
            if (result is not null) { Patch = result; _patchDirty = true; }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _requestedPatch = null;
            StatusText = Loc.T("局部全分辨率渲染失败：") + ex.Message;
        }
        finally
        {
            _patchRunning = false;
            _patchExportWait?.TrySetResult();
            if (needsDecode) ReportBackground("");

            if (_patchQueued is { } next)
            {
                // Fire the newest region that arrived while this one was busy. AFTER
                // _patchRunning is cleared, so the re-entry takes the normal path. No compaction
                // mid-burst — the next render would only re-dirty the heap.
                _patchQueued = null;
                _ = RequestSharpPatchAsync(next);
            }
            else
            {
                // Burst over — tidy up once the user has actually stopped moving. A patch
                // allowed the full MaxSourcePixels budget allocates a few hundred megabytes of
                // intermediates (source slice, distortion copy, inverted frame, output), all
                // dead once the bitmap exists and all on a heap the runtime never compacts by
                // itself: three zoom cycles walked the process from 1.3 GB to 2.1 GB.
                SchedulePatchCleanup();
            }
        }
    }

}
