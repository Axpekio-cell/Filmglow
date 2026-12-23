using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using OpenRevelare.Core;
using OpenRevelare.Gui.Interop;
using OpenRevelare.Gui.Models;
using OpenRevelare.Gui.Services;

namespace OpenRevelare.Gui.ViewModels;

/// <summary>
/// <see cref="MainViewModel"/> —— 参数广播 / 复制粘贴（按 <see cref="Models.SyncOptions"/> 过滤字段）。
/// </summary>
public partial class MainViewModel
{
    // ── Broadcast / copy-paste (fields gated by SyncOptions) ────────────────────
    public SyncOptions Sync { get; } = new();
    private FrameParams? _calClipboard, _sceneClipboard;
    [ObservableProperty] private bool _hasCalClipboard;
    [ObservableProperty] private bool _hasSceneClipboard;

    /// <summary>Context for roll-wide actions, shown before the user applies either one.</summary>
    private string RollBroadcastHint => CurrentFrame is { } source
        ? HasFrameSelection
            ? Loc.F($"来自 {source.FileName} → 勾选 {ContextTargetCount} 帧 · 可撤销")
            : Loc.F($"来自 {source.FileName} → 其余 {ContextTargetCount} 帧 · 可撤销")
        : "";
    public string CalibrationBroadcastHint => RollBroadcastHint.Length == 0 ? "" :
        RollBroadcastHint + "\n" + Loc.T("同步：") + string.Join("、", new[]
        {
            Sync.CalFilmBase ? Loc.T("片基与端点") : "",
            Sync.CalChroma ? Loc.T("色度") : "",
            Sync.CalLens ? Loc.T("镜头与平场") : "",
            Loc.T("整卷输出意图"),
        }.Where(s => s.Length > 0));
    public string SceneBroadcastHint => RollBroadcastHint.Length == 0 ? "" :
        RollBroadcastHint + "\n" + Loc.T("同步：") + (string.Join("、", new[]
        {
            Sync.SceneWb ? Loc.T("白平衡 / CMY 光号") : "",
            Sync.SceneExposure ? Loc.T("曝光 / D 光号") : "",
            Sync.SceneTone ? Loc.T("影调") : "",
            Sync.SceneCurves ? Loc.T("曲线") : "",
        }.Where(s => s.Length > 0)) is { Length: > 0 } selected ? selected : Loc.T("未选择同步项"));

    private void NotifyRollBroadcastHints()
    {
        OnPropertyChanged(nameof(CalibrationBroadcastHint));
        OnPropertyChanged(nameof(SceneBroadcastHint));
        foreach (string property in new[] { nameof(RollCaption), nameof(CurrentFrameIdentity), nameof(CurrentFramePosition),
            nameof(SelectedFrameCount), nameof(HasFrameSelection), nameof(SelectionContext), nameof(FrameSelectionSummary),
            nameof(HasOtherFrames), nameof(CanApplySceneToRoll), nameof(ContextTargetCount),
            nameof(CanApplyContextTargets), nameof(BroadcastSourceText), nameof(BroadcastTargetText),
            nameof(CalibrationApplyLabel), nameof(SceneApplyLabel), nameof(CompositionTargetLabel),
            nameof(CropBatchDetectionLabel), nameof(CanSyncReferenceCrop), nameof(CropSyncLabel), nameof(GeometrySyncLabel), nameof(SprocketSyncLabel) }) OnPropertyChanged(property);
    }
    private bool HasSceneSyncGroups => Sync.SceneWb || Sync.SceneExposure || Sync.SceneTone || Sync.SceneCurves;
    private bool CheckSceneSyncGroups(bool scene)
    {
        if (!scene || HasSceneSyncGroups) return true;
        StatusText = Loc.T("未选择成片调整同步项，请在编辑菜单中选择。");
        return false;
    }

    /// <summary>Copy Stage-1 calibration (per SyncOptions) from the current frame to every other frame.</summary>
    public void ApplyCalibrationToRoll() => Broadcast(cal: true, scene: false, onlySelected: false, Loc.T("标定"));

    /// <summary>Copy Stage-2 scene adjustments (per SyncOptions) from the current frame to every other frame.</summary>
    public void ApplySceneToRoll() => Broadcast(cal: false, scene: true, onlySelected: false, Loc.T("场景"));

    /// <summary>The visible inspector footer follows the explicit checked-frame context; the
    /// File/Edit menu's “整卷” commands above remain truly roll-wide.</summary>
    public void ApplyCalibrationToTargets() =>
        Broadcast(cal: true, scene: false, onlySelected: HasFrameSelection, Loc.T("标定"));

    public void ApplySceneToTargets() =>
        Broadcast(cal: false, scene: true, onlySelected: HasFrameSelection, Loc.T("场景"));

    /// <summary>Explicit mask broadcast; never part of Cineon or Display copy/paste.</summary>
    public void ApplySprocketToFrames()
    {
        if (CurrentFrame is null) return;
        bool hadSelection = Frames.Any(f => f.IsSelected);
        FrameParams source = CurrentParamsForStorage();
        var targets = FrameScope.OtherFrames(Frames, CurrentFrame, hadSelection);
        if (!TryApplyBatch(targets, d =>
        {
            d.SprocketEnabled = source.SprocketEnabled;
            d.SprocketAutomatic35mm = source.SprocketAutomatic35mm;
            d.SprocketThreshold = source.SprocketThreshold;
        }, CurrentFrame)) return;
        if (hadSelection) ClearStripSelection();
        StatusText = hadSelection
            ? Loc.F($"已把齿孔遮罩应用到勾选的 {targets.Count} 帧")
            : Loc.F($"已把齿孔遮罩应用到整卷（{targets.Count} 帧）");
        RestartThumbnails();
    }

    public void CopyCalibration() { _calClipboard = CurrentParamsForStorage(); HasCalClipboard = true; StatusText = Loc.T("已复制底片校准"); }
    public void CopyScene() { _sceneClipboard = CurrentParamsForStorage(); HasSceneClipboard = true; StatusText = Loc.T("已复制成片调整"); }

    /// <summary>Paste the copied calibration onto the ticked frames.</summary>
    public void PasteCalibrationToSelected() => Paste(_calClipboard, cal: true, scene: false, Loc.T("标定"));
    public void PasteSceneToSelected() => Paste(_sceneClipboard, cal: false, scene: true, Loc.T("场景"));

    /// <summary>
    /// Paste onto the CURRENT frame only — the one-to-one case the roll-wide broadcasts could not
    /// express. Matching one frame to another is a matter of ticking it in the strip and pasting
    /// to "selected"; successful batch actions clear their one-shot selection themselves.
    /// </summary>
    public void PasteCalibrationToCurrent() => PasteToCurrent(_calClipboard, cal: true, scene: false, Loc.T("标定"));
    public void PasteSceneToCurrent() => PasteToCurrent(_sceneClipboard, cal: false, scene: true, Loc.T("场景"));

    private void PasteToCurrent(FrameParams? clip, bool cal, bool scene, string what)
    {
        if (CurrentFrame is null) return;
        if (clip is null) { StatusText = Loc.F($"尚未复制{what}"); return; }
        if (!CheckSceneSyncGroups(scene)) return;
        CommitUndo();   // close the previous edit as its own undo step

        // Through the live controls, not the stored params: the live values are the truth for
        // the frame on screen, and pasting must not silently discard an uncommitted tweak to a
        // group the paste does not cover. Restore render-only suppressions before storing.
        FrameParams target = CurrentParamsForStorage();
        CopyGroups(clip, target, cal, scene);
        CurrentFrame.Params = target;
        LoadParams(target);          // push the result back into the controls
        SetThumbnail(CurrentFrame, null);
        StatusText = Loc.F($"已粘贴{what}到当前帧");
        MarkEdit();
        ScheduleRender();
        RestartThumbnails();
    }

    /// <summary>
    /// Snapshot the current controls for a parameter operation that writes a frame or clipboard.
    /// The crop tool deliberately suppresses the crop in render params so its frame can be placed
    /// over the excluded pixels; that suppression must never leak into copy/paste storage.
    /// </summary>
    private FrameParams CurrentParamsForStorage()
        => LiveParams.ForStorage(BuildParams(), _cropEditing, _cropRect);

    /// <summary>
    /// The 几何 panel's own broadcast: the current frame's orientation and straighten angle onto
    /// the ticked frames, or the whole roll when none are ticked. Deliberately ignores the 同步项
    /// geometry ticks — those default to off; this button IS the request.
    ///
    /// The crop is NOT carried: a crop is a composition drawn on one picture, and a roll that was
    /// shot sideways needs the turn on every frame but the framing on none of them. Crops travel
    /// through 同步项 → 裁切 with the paste commands, where asking for it is explicit.
    /// </summary>
    public void ApplyGeometryToFrames()
    {
        if (CurrentFrame is null) return;
        bool hadSelection = Frames.Any(f => f.IsSelected);
        // Through ForStorage: with the crop tool open BuildParams suppresses the crop for the
        // render, and stored (here, and on every target) that null would erase it.
        FrameParams src = LiveParams.ForStorage(BuildParams(), _cropEditing, _cropRect);
        bool onlySelected = hadSelection;
        var targets = FrameScope.OtherFrames(Frames, CurrentFrame, onlySelected);
        if (!TryApplyBatch(targets, d =>
        {
            d.QuarterTurns = src.QuarterTurns; d.FlipH = src.FlipH; d.FlipV = src.FlipV;
            d.Rotation = src.Rotation;
        }, CurrentFrame)) return;
        int n = targets.Count;
        StatusText = onlySelected
            ? Loc.F($"已把旋转 / 翻转和拉直应用到勾选的 {n} 帧")
            : Loc.F($"已把旋转 / 翻转和拉直应用到整卷（{n} 帧）");
        if (hadSelection) ClearStripSelection();
        RestartThumbnails();
    }

    public void SyncFrameEdits(FrameEditGroups groups, bool selectedOnly) => _ = SyncFrameEditsAsync(groups, selectedOnly);

    public async Task SyncFrameEditsAsync(FrameEditGroups groups, bool selectedOnly)
    {
        if (CurrentFrame is null || !_paramsLoaded || IsBusy || groups == FrameEditGroups.None) return;
        var source = CurrentParamsForStorage();
        var targets = FrameScope.OtherFrames(Frames, CurrentFrame, selectedOnly);
        void Apply(FrameParams target)
        {
            var rawCrop = UnorientRect(target.CropRect, target);
            bool oldH = target.FlipH, oldV = target.FlipV;
            int oldTurns = target.QuarterTurns;
            if (groups.HasFlag(FrameEditGroups.Horizontal)) target.FlipH = source.FlipH;
            if (groups.HasFlag(FrameEditGroups.Vertical)) target.FlipV = source.FlipV;
            if (groups.HasFlag(FrameEditGroups.Rotation))
            {
                target.QuarterTurns = source.QuarterTurns;
                target.Rotation = source.Rotation;
            }
            else if ((oldH ^ oldV) != (target.FlipH ^ target.FlipV))
                target.Rotation = -target.Rotation;
            if (groups.HasFlag(FrameEditGroups.Crop))
                target.CropRect = RebaseCrop(source, target);
            else if (oldH != target.FlipH || oldV != target.FlipV || oldTurns != target.QuarterTurns)
                target.CropRect = OrientRect(rawCrop, target);

            bool calibration = groups.HasFlag(FrameEditGroups.Calibration);
            bool range = groups.HasFlag(FrameEditGroups.Range);
            if ((calibration || range) && (source.IsPositiveFilm != target.IsPositiveFilm || source.Monochrome != target.Monochrome))
                throw new InvalidOperationException(Loc.T("同步底片校准或区域显影时，来源与目标需要使用相同的底片类型。"));
            CopyGroups(source, target, calibration, groups.HasFlag(FrameEditGroups.Scene));
            if (calibration && Sync.CalFilmBase) target.LockRangeFilmBase = source.LockRangeFilmBase;
            if (range && source.RangeDevelopment is { } fit)
            {
                target.RangeDevelopment = fit;
                target.RangeMethod = source.RangeMethod;
                var region = source.AnalysisCorners ?? (source.AnalysisRect is { } rect ? ExposureRegion.Rectangle(rect) : (ExposureRegion?)null);
                var from = source.SplitCell ?? (0d, 0d, 1d, 1d);
                var to = target.SplitCell ?? (0d, 0d, 1d, 1d);
                ExposureRegion? Rebase(ExposureRegion? box) => from != to && from.W > 0 && from.H > 0
                    ? box?.Transform(p => new(to.X + (p.X - from.X) * to.W / from.W,
                        to.Y + (p.Y - from.Y) * to.H / from.H)) : box;
                target.RangeNeutralManual = source.RangeNeutralManual;
                target.RangeNeutralPatch = Rebase(source.RangeNeutralPatch);
                region = Rebase(region);
                target.AnalysisCorners = region;
                target.AnalysisRect = region?.Bounds();
            }
            if (groups.HasFlag(FrameEditGroups.RangeStyle) && source.RangeDevelopment is { } style)
            {
                if (target.IsPositiveFilm || target.UseNeutralNegative || target.Monochrome != source.Monochrome)
                    throw new InvalidOperationException(Loc.T("请仅选择同类型的现有风格负片。"));
                target.RangeMethod = source.RangeMethod;
                if (target.RangeDevelopment is { } existing)
                    target.RangeDevelopment = existing with { Tone = style.Tone, ExpandedTone = style.ExpandedTone };
            }
        }
        if (groups.HasFlag(FrameEditGroups.RangeRefit))
        {
            if (RollAnalysisPending || targets.Count == 0 || source.RangeDevelopment is not { } style) return;
            var current = CurrentFrame;
            int revision = _editVersion;
            using var owner = new CancellationTokenSource();
            _autoInvertCts = owner;
            _rollProgressOwner = owner;
            RollAnalysisPending = true;
            var token = owner.Token;
            try
            {
                var snapshot = new SourceSnapshot(targets.Append(current).Select(f => f.Path));
                var prepared = BatchParameterEdit.Prepare(targets, Apply, current);
                int n = 0;
                foreach (var (frame, p) in prepared)
                {
                    token.ThrowIfCancellationRequested();
                    ReportRollAnalysisProgress(owner, Loc.F($"逐帧显影 · {++n}/{targets.Count}"));
                    if (p.IsPositiveFilm || p.UseNeutralNegative || p.Monochrome != source.Monochrome)
                        throw new InvalidOperationException(Loc.T("请仅选择同类型的现有风格负片。"));
                    CalibrationSources.RequireCurrent(p);
                    var pre = SplitCropOf(frame);
                    var entry = await PreviewAsync(frame.Path, pre).WaitAsync(token);
                    var region = MediumPicture(p, pre);
                    var local = LocalPatch(p.RangeNeutralPatch, pre);
                    var working = entry.Working;
                    var fitted = await Task.Run(() =>
                    {
                        var small = working.WithPixels(Resample.Box(working.Pixels, 1000));
                        if (region is null)
                        {
                            var values = Pipeline.NegativeCalibrationPixels(small.Pixels, p.Clone()).Values;
                            var filmBase = TBaseFromDensity(p.DMinPerChannel);
                            for (int c = 0; c < 3; c++) filmBase[c] *= p.TBase[c];
                            region = NegativePictureArea.Find(values, filmBase, out _, null);
                        }
                        return region is { } area ? FitSelectedPicture(small, p.Clone(), area, area.Bounds(),
                            source.RangeMethod, style.Tone, style.ColorStrength, local) : null;
                    }, token);
                    if (fitted is null || region is not { } box)
                        throw new InvalidOperationException(frame.FileName + Loc.T(" 缺少可用的成像区，请先框选。"));
                    p.AnalysisCorners = pre is { } m ? box.Transform(v => new(m.X + v.X*m.W,m.Y + v.Y*m.H)) : box;
                    p.AnalysisRect = p.AnalysisCorners.Value.Bounds();
                    p.RangeMethod = source.RangeMethod;
                    p.RangeDevelopment = fitted with { ExpandedTone = style.ExpandedTone };
                }
                token.ThrowIfCancellationRequested();
                snapshot.RequireCurrent();
                if (_disposed || revision != _editVersion || CurrentFrame != current || targets.Any(f => !Frames.Contains(f))) return;
                CommitUndo();
                foreach (var (frame,p) in prepared) { frame.Params = p; SetThumbnail(frame, null); }
                MarkEdit();
                CommitUndo();
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { StatusText = Loc.F($"批量操作未应用：{ex.Message}"); return; }
            finally
            {
                if (ReferenceEquals(_autoInvertCts, owner))
                {
                    _autoInvertCts = null;
                    _rollProgressOwner = null;
                    RollAnalysisPending = false;
                    RollAnalysisProgress = "";
                }
            }
        }
        else if (!TryApplyBatch(targets, Apply, CurrentFrame)) return;
        StatusText = Loc.F($"已将本帧所选参数同步到 {targets.Count} 帧");
        RestartThumbnails();
    }

    /// <summary>Broadcast the current crop as an explicit framing operation.</summary>
    public void ApplyCropToFrames()
    {
        if (CurrentFrame is null || IsBusy || !_paramsLoaded) return;
        if (CurrentCrop is null)
        {
            StatusText = Loc.T("请先拖框设定本帧裁切，再同步参考框。");
            return;
        }
        bool hadSelection = Frames.Any(f => f.IsSelected);
        FrameParams source = LiveParams.ForStorage(BuildParams(), _cropEditing, _cropRect);
        var targets = FrameScope.OtherFrames(Frames, CurrentFrame, hadSelection);
        if (!TryApplyBatch(targets, d => d.CropRect = RebaseCrop(source, d), CurrentFrame)) return;
        if (hadSelection) ClearStripSelection();
        StatusText = hadSelection
            ? Loc.F($"已把裁切应用到勾选的 {targets.Count} 帧")
            : Loc.F($"已把裁切应用到整卷（{targets.Count} 帧）");
        RestartThumbnails();
    }

    private void Broadcast(bool cal, bool scene, bool onlySelected, string what)
    {
        if (CurrentFrame is null) return;
        if (!CheckSceneSyncGroups(scene)) return;
        FrameParams src = LiveParams.ForStorage(BuildParams(), _cropEditing, _cropRect);   // never store a suppressed crop
        var targets = FrameScope.OtherFrames(Frames, CurrentFrame, onlySelected);
        if (!TryApplyBatch(targets, d => CopyGroups(src, d, cal, scene), CurrentFrame)) return;
        int n = targets.Count;
        StatusText = onlySelected ? Loc.F($"已把{what}应用到选中 {n} 帧") : Loc.F($"已应用{what}到整卷（{n} 帧）");
        RestartThumbnails();
    }

    private void Paste(FrameParams? clip, bool cal, bool scene, string what)
    {
        if (clip is null) { StatusText = Loc.F($"尚未复制{what}"); return; }
        if (!CheckSceneSyncGroups(scene)) return;
        var targets = FrameScope.OtherFrames(Frames, CurrentFrame, selectedOnly: true);
        if (!TryApplyBatch(targets, d => CopyGroups(clip, d, cal, scene))) return;
        int n = targets.Count;
        StatusText = n == 0 ? Loc.F($"没有选中的目标帧（在胶片条勾选帧）") : Loc.F($"已把{what}粘贴到 {n} 帧");
        if (n > 0) ClearStripSelection();
        RestartThumbnails();
    }

    private bool TryApplyBatch(IReadOnlyList<RollFrame> targets, Action<FrameParams> edit,
        RollFrame? source = null)
    {
        if (targets.Count == 0)
        {
            StatusText = Loc.T("没有选中的目标帧（在胶片条勾选帧）");
            return false;
        }
        IReadOnlyList<(RollFrame Frame, FrameParams Params)> prepared;
        try { prepared = BatchParameterEdit.Prepare(targets, edit, source); }
        catch (Exception ex)
        {
            StatusText = Loc.F($"批量操作未应用：{ex.Message}");
            return false;
        }

        // Preparation has no side effects. Publish only on this UI-thread turn, after all
        // targets succeeded; commit both boundaries so the next slider edit is a separate undo.
        CommitUndo();
        foreach (var (frame, next) in prepared)
        {
            frame.Params = next;
            SetThumbnail(frame, null);
        }
        MarkEdit();
        CommitUndo();
        return true;
    }

    /// <summary>Copy the SyncOptions-enabled field groups from s into d.</summary>
    private void CopyGroups(FrameParams s, FrameParams d, bool cal, bool scene)
    {
        if (cal)
        {
            // 片基与两端一起走，没有单独的「白平衡」开关。两端端点就是白平衡（通道间差即
            // 色偏），而它们又是相对片基测的密度——分成两个开关就必然出现「只勾一个」的
            // 半套标定：换了片基却不换端点，等于让目标帧拿一把新尺子去量旧刻度。
            if (Sync.CalFilmBase)
            {
                NegativeGradeState.SelectMode(d, s.NeutralNegativeEnabled);
                d.NeutralNegative = s.NeutralNegative?.Copy();
                d.TBase = (double[])s.TBase.Clone();
                d.DMinPerChannel = (double[])s.DMinPerChannel.Clone();
                d.SlideLight = s.SlideLight?.Copy();
                d.SlideNeutralAutomatic = false;
                d.SlideNeutralGains = null;
                d.PositiveCalibrated = s.PositiveCalibrated;
                d.PositiveWhiteReferenceSet = s.PositiveWhiteReferenceSet;
                d.PositiveBlackReferenceSet = s.PositiveBlackReferenceSet;
                d.DMaxPerChannel = (double[])s.DMaxPerChannel.Clone();
            }
            if (Sync.CalChroma) { d.ChromaChannelScale = (double[])s.ChromaChannelScale.Clone(); }
            if (Sync.CalLens) { d.LensCorrectionDiagnostic = s.LensCorrectionDiagnostic; d.EmbeddedLens = s.EmbeddedLens?.Copy(); d.LensCorrectionOrigin = s.LensCorrectionOrigin; d.LensCorrectionHasVignette = s.LensCorrectionHasVignette; d.DistortionK1 = s.DistortionK1; d.VignetteAmount = s.VignetteAmount; d.VignetteFalloff = s.VignetteFalloff; d.LccFlatField = s.LccFlatField; d.Lensfun = s.Lensfun; d.LensfunEnabled = s.LensfunEnabled; }
            d.OutputIntent = s.OutputIntent;   // intent is roll-uniform
        }
        if (scene)
        {
            if (Sync.SceneWb)
            {
                d.WbGains = (double[])s.WbGains.Clone();
                d.PrinterLights = d.PrinterLights with { C = s.PrinterLights.C, M = s.PrinterLights.M, Y = s.PrinterLights.Y };
            }
            if (Sync.SceneExposure)
            {
                d.ExposureEv = s.ExposureEv;
                d.PrinterLights = d.PrinterLights with { D = s.PrinterLights.D };
            }
            if (Sync.SceneTone)
            {
                d.PositiveView = s.PositiveView; d.PositiveViewStrength = s.PositiveViewStrength;
                d.SlideNeutralAutomatic = s.SlideNeutralAutomatic;
                d.SlideNeutralGains = s.SlideNeutralGains is null ? null : (double[])s.SlideNeutralGains.Clone();
                d.BlackPoint = s.BlackPoint; d.WhitePoint = s.WhitePoint; d.Contrast = s.Contrast;
                d.Highlights = s.Highlights; d.Shadows = s.Shadows; d.Saturation = s.Saturation;
            }
            if (Sync.SceneCurves)
            {
                d.CurvePointsM = new List<(double, double)>(s.CurvePointsM);
                d.CurvePointsR = new List<(double, double)>(s.CurvePointsR);
                d.CurvePointsG = new List<(double, double)>(s.CurvePointsG);
                d.CurvePointsB = new List<(double, double)>(s.CurvePointsB);
                d.CurvePreserveHue = s.CurvePreserveHue;
                // Travels WITH the points — the flag says how to read them, so copying one
                // without the other would re-anchor the curve on the receiving frames.
                d.CurveHasEndpoints = s.CurveHasEndpoints;
            }
        }
    }

    /// <summary>
    /// The source frame's crop, expressed against the TARGET frame's own negative.
    ///
    /// The algebra is <see cref="CropRebase"/>'s; what this adds is the orientation round trip.
    /// The cells are FILE-space rects while the crop is stored ORIENTED, so this takes the same
    /// three steps <see cref="ForRegion"/> does: down to file space, across, back out to the
    /// TARGET's orientation — which may differ from the source's, and by this point in
    /// <see cref="CopyGroups"/> is already whatever the sync left it.
    /// </summary>
    private static (double X, double Y, double W, double H)? RebaseCrop(FrameParams s, FrameParams d)
    {
        if (s.CropRect is not { } rect) return null;   // "no crop" travels as-is
        return OrientRect(CropRebase.Rebase(UnorientRect(rect, s)!.Value, s.SplitCell, d.SplitCell), d);
    }

}
