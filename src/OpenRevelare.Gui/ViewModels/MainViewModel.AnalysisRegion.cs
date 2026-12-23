using CommunityToolkit.Mvvm.ComponentModel;
using OpenRevelare.Core;
using OpenRevelare.Gui.Models;
using OpenRevelare.Gui.Services;
using Box = (double X, double Y, double W, double H);

namespace OpenRevelare.Gui.ViewModels;

public partial class MainViewModel
{
    private Box? _analysisRect;
    private ExposureRegion? _analysisCorners;
    private ExposureRangeDevelopment? _rangeDevelopment;
    public bool HasRangeDevelopment => _rangeDevelopment is not null;

    private ExposureRangeMethod _rangeMethod;
    public int RangeMethodIndex
    {
        get => (int)_rangeMethod;
        set
        {
            var method = (ExposureRangeMethod)value;
            if (!Enum.IsDefined(method) || method == _rangeMethod || !_paramsLoaded || _suppressRender || _restoring) return;
            if (IsBusy || IsPositiveFilm || UseNeutralNegative) return;
            if (HasAnalysisRegion)
            {
                DevelopAnalysisRegion(null, method: method);
                if (_rangeMethod != method) OnPropertyChanged(nameof(RangeMethodIndex));
                return;
            }
            CommitUndo();
            SetRangeMethod(method);
            MarkEdit();
            CommitLiveParams(CurrentFrame);
            CommitUndo();
        }
    }

    private void SetRangeMethod(ExposureRangeMethod method) =>
        SetProperty(ref _rangeMethod, method, nameof(RangeMethodIndex));

    private bool _rangeNeutralManual;
    private ExposureRegion? _rangeNeutralPatch;

    public bool AutomaticRangeNeutral
    {
        get => !_rangeNeutralManual;
        set
        {
            if (value == AutomaticRangeNeutral || _suppressRender || _restoring || !_paramsLoaded
                || IsBusy || IsPositiveFilm || Monochrome || UseNeutralNegative) return;
            if (_rangeDevelopment is not null && HasAnalysisRegion)
            {
                DevelopAnalysisRegion(null, manualNeutral: !value);
                OnPropertyChanged(nameof(AutomaticRangeNeutral));
                return;
            }
            CancelRollAnalysis();
            CommitUndo();
            SetRangeNeutral(!value, _rangeNeutralPatch);
            MarkEdit();
            CommitLiveParams(CurrentFrame);
            CommitUndo();
        }
    }

    private void SetRangeNeutral(bool manual, ExposureRegion? patch)
    {
        _rangeNeutralPatch = patch;
        SetProperty(ref _rangeNeutralManual, manual, nameof(AutomaticRangeNeutral));
    }

    public void PickRangeNeutral(ExposureRegion localPatch)
    {
        if (_rangeNeutralManual && !Monochrome && HasAnalysisRegion)
            DevelopAnalysisRegion(null, manualNeutral: true, pickedPatch: localPatch);
    }

    private static ExposureRegion? LocalPatch(ExposureRegion? patch, Box? margin) =>
        margin is { } m ? patch?.Transform(v => new((v.X - m.X) / m.W, (v.Y - m.Y) / m.H)) : patch;

    private ExposureRegion? SourceRegion(ExposureRegion? region) =>
        _previewMargin is { } m ? region?.Transform(v => new(m.X + v.X * m.W, m.Y + v.Y * m.H)) : region;

    [ObservableProperty] private int _rangeToneIndex;
    [ObservableProperty] private double _rangeColorStrength = 75;
    [ObservableProperty] private bool _lockRangeFilmBase;

    partial void OnRangeToneIndexChanged(int value)
    {
        if (_suppressRender || _restoring || !_paramsLoaded || IsPositiveFilm || UseNeutralNegative || !Enum.IsDefined((ExposureRangeTone)value)) return;
        if (_rangeDevelopment is { } fit)
        {
            CancelRollAnalysis();
            CommitUndo();
            FinishRangeEdit(CurrentFrame, fit with { Tone = (ExposureRangeTone)value, ExpandedTone = value != 0 });
        }
        else if (HasAnalysisRegion && !IsBusy) DevelopAnalysisRegion(null);
    }

    partial void OnLockRangeFilmBaseChanged(bool value)
    {
        if (!_paramsLoaded || _suppressRender) return;
        MarkEdit();
        CommitLiveParams(CurrentFrame);
    }

    public bool HasAnalysisRegion => _analysisRect is not null;

    [ObservableProperty] private bool _showAnalysisRegion = true;

    private Box? LocalAnalysisRect => _analysisRect is { } area
        ? WithinPreview(_previewMargin is { } margin ? Relative(area, margin) : area) : null;

    private ExposureRegion? LocalAnalysisCorners => _analysisCorners is { } corners && _previewMargin is { } margin
        ? corners.Transform(p => new((p.X - margin.X) / margin.W, (p.Y - margin.Y) / margin.H)) : _analysisCorners;

    public ExposureRegion? DisplayedAnalysisCorners
    {
        get
        {
            var region = UseNeutralNegative ? LocalPatch(_neutralNegative?.Picture, _previewMargin)
                : LocalAnalysisCorners ?? (LocalAnalysisRect is { } local ? ExposureRegion.Rectangle(local) : (ExposureRegion?)null);
            if (UseMediumFormatCalibration && !UseNeutralNegative && ShowMeteringArea && CurrentFrame is { } current)
                region = _metering.GetValueOrDefault(current)?.Area;
            if (region is not { } selected) return null;
            FrameParams p = ForPreview(BuildParams());
            var size = CropFrameSize;
            return selected.Transform(point =>
            {
                for (int i = 0; i < ((p.QuarterTurns % 4 + 4) % 4); i++) point = new(1 - point.Y, point.X);
                if (p.FlipH) point = new(1 - point.X, point.Y);
                if (p.FlipV) point = new(point.X, 1 - point.Y);
                if (p.Rotation != 0 && size is { } extent)
                    point = RotateSelectionPoint(point, -p.Rotation, extent.W, extent.H);
                return p.CropRect is { } c ? new((point.X - c.X) / c.W, (point.Y - c.Y) / c.H) : point;
            });
        }
    }

    public Box? DisplayedAnalysisRegion => DisplayedAnalysisCorners is { } corners
        ? WithinPreview(corners.Bounds()) : null;

    private static Box? WithinPreview(Box area, double minimum = 0.015)
    {
        double left = Math.Clamp(area.X, 0, 1), right = Math.Clamp(area.X + area.W, 0, 1);
        double top = Math.Clamp(area.Y, 0, 1), bottom = Math.Clamp(area.Y + area.H, 0, 1);
        return right - left >= minimum && bottom - top >= minimum ? (left, top, right - left, bottom - top) : null;
    }

    public ExposureRegion? MapDisplayedAnalysisRegion(Box displayed, double minimum = 0.015)
    {
        if (!_paramsLoaded || CurrentFrame is null || IsBusy || WithinPreview(displayed, minimum) is not { } area) return null;
        return MapDisplayedAnalysisCorners(ExposureRegion.Rectangle(area), ForPreview(BuildParams()));
    }

    private ExposureRegion MapDisplayedAnalysisCorners(ExposureRegion displayed, FrameParams current)
    {
        var size = CropFrameSize;
        return displayed.Transform(point =>
        {
            if (current.CropRect is { } c) point = new(c.X + point.X * c.W, c.Y + point.Y * c.H);
            if (current.Rotation != 0 && size is { } extent)
                point = RotateSelectionPoint(point, current.Rotation, extent.W, extent.H);
            if (current.FlipV) point = new(point.X, 1 - point.Y);
            if (current.FlipH) point = new(1 - point.X, point.Y);
            for (int i = 0; i < ((current.QuarterTurns % 4 + 4) % 4); i++) point = new(point.Y, 1 - point.X);
            return point;
        });
    }

    private static ExposurePoint RotateSelectionPoint(ExposurePoint point, double degrees, int width, int height)
    {
        double cx = (width - 1) / 2.0, cy = (height - 1) / 2.0;
        double angle = degrees * Math.PI / 180;
        double cos = Math.Cos(angle), sin = Math.Sin(angle);
        double x = point.X * width - cx, y = point.Y * height - cy;
        return new((cx + x * cos + y * sin) / width, (cy - x * sin + y * cos) / height);
    }

    private void SetAnalysisSelection(ExposureRegion? corners)
    {
        ShowMeteringArea = false;
        var source = SourceRegion(corners);
        _analysisRect = source?.Bounds();
        _analysisCorners = source;
        OnPropertyChanged(nameof(HasAnalysisRegion));
    }

    public void ClearAnalysisRegion()
    {
        if (UseNeutralNegative || !_paramsLoaded || CurrentFrame is null || _analysisRect is null) return;
        CancelRollAnalysis();
        CommitUndo();
        SetAnalysisSelection(null);
        FinishRangeEdit(CurrentFrame, null);
        StatusText = Loc.T("已清除分析框并恢复本帧的底片校准显影。");
    }

    private void SetRangeDevelopment(ExposureRangeDevelopment? value)
    {
        if (_rangeDevelopment == value) return;
        _rangeDevelopment = value;
        OnPropertyChanged(nameof(HasRangeDevelopment));
    }

    public void ResetRangeDevelopment()
    {
        if (UseNeutralNegative || _rangeDevelopment is null) return;
        CommitUndo();
        FinishRangeEdit(CurrentFrame, null);
        StatusText = Loc.T("已恢复本帧的底片校准显影。");
    }

    private void FinishRangeEdit(RollFrame? frame, ExposureRangeDevelopment? value)
    {
        SetRangeDevelopment(value);
        MarkEdit();
        ScheduleRender(markEdit: false);
        CommitLiveParams(frame);
        CommitUndo();
        if (frame is not null) SetThumbnail(frame, null);
        RestartThumbnails();
    }

    public void DetectAndDevelopAnalysisRegion()
    {
        if (IsPositiveFilm) { DetectSlidePictureArea(); return; }
        if (UseNeutralNegative) { _ = CalibrateNeutralNegativeAsync(false, redetect: true); return; }
        if (_previewLinear is not { } raw || !_paramsLoaded || IsPositiveFilm || IsBusy) return;
        TrySample(Loc.T("自动选框显影"), () =>
        {
            _previewStamp?.RequireCurrent();
            var p = ForPreview(BuildParams());
            CalibrationSources.RequireCurrent(p);
            var small = Resample.Box(raw, 900);
            TryRecoverRangeFilmBase(small, p);
            p.DustEnabled = false;
            var values = Pipeline.NegativeCalibrationPixels(small, p).Values;
            var visible = Geometry.ApplyOrientation(values, p.QuarterTurns, p.FlipH, p.FlipV);
            visible = Geometry.ApplyRotation(visible, p.Rotation, fill: 0);

            var filmBase = TBaseFromDensity(p.DMinPerChannel);
            for (int c = 0; c < filmBase.Length; c++) filmBase[c] *= p.TBase[c];
            if (NegativePictureArea.Find(visible, filmBase, out bool likelySlide, p.CropRect) is { } picture)
                DevelopAnalysisRegion(MapDisplayedAnalysisCorners(picture, p));
            else
                StatusText = likelySlide
                    ? Loc.T("疑似反转片。若底片本身已呈现正常明暗，请将底片类型改为「彩色正片（反转片）」。")
                    : Loc.T("未能可靠识别成像区域。请用「框选并显影」手动框选画面。");
        });
    }

    public void AutoDevelopAnalysisRegion()
    {
        if (UseNeutralNegative) { _ = CalibrateNeutralNegativeAsync(false); return; }
        if (HasAnalysisRegion) DevelopAnalysisRegion(null);
        else DetectAndDevelopAnalysisRegion();
    }

    public void DevelopAnalysisRegion(ExposureRegion region)
    {
        if (UseNeutralNegative) _ = CalibrateNeutralNegativeAsync(false, region);
        else if (IsPositiveFilm) SetSlidePictureRegion(region);
        else DevelopAnalysisRegion((ExposureRegion?)region);
    }

    private void DevelopAnalysisRegion(ExposureRegion? newRegion, ExposureRangeMethod? method = null,
        bool? manualNeutral = null, ExposureRegion? pickedPatch = null)
    {
        if (IsPositiveFilm || UseNeutralNegative || IsBusy || _previewWorking is not { } source || CurrentFrame is not { } frame
            || !_paramsLoaded || (newRegion?.Bounds() ?? LocalAnalysisRect) is not { } bounds
            || WithinPreview(bounds) is not { } area) return;

        TrySample(Loc.T("区域显影"), () =>
        {
            _previewStamp?.RequireCurrent();
            var baseline = BuildParams();
            CalibrationSources.RequireCurrent(baseline);
            ImageBuffer preview = Resample.Box(source.Pixels, 1000);
            bool repairedBase = !manualNeutral.HasValue && TryRecoverRangeFilmBase(preview, baseline);
            if (baseline.DMinPerChannel.All(d => d <= 0.001) && baseline.TBase.All(t => t >= 0.999))
            {
                StatusText = Loc.T("当前没有片基参照。请先做片基采样，或运行一次整卷校准。");
                return;
            }

            // Render the same optical correction and inversion as the final image, before any
            // display LUT, levels or manual grade. Fit only the selected pixels in that buffer.
            ExposureRegion? selection = newRegion ?? LocalAnalysisCorners;
            var tone = (ExposureRangeTone)Math.Clamp(RangeToneIndex, 0, 2);
            var selectedMethod = method ?? _rangeMethod;
            baseline.RangeNeutralManual = manualNeutral ?? _rangeNeutralManual;
            var patch = pickedPatch ?? LocalPatch(_rangeNeutralPatch, _previewMargin);
            var fit = FitSelectedPicture(source.WithPixels(preview), baseline.Clone(), selection, area,
                selectedMethod, tone, RangeColorStrength / 100, patch);
            if (fit is not null)
            {
                bool expanded = manualNeutral.HasValue && _rangeDevelopment is { } current
                    ? current.ExpandedTone : tone != ExposureRangeTone.Natural;
                fit = fit with { ExpandedTone = expanded };
            }
            if (fit is null)
            {
                StatusText = Loc.T("所选区域的明暗范围不足。请把框扩大到包含主体的阴影、中间调和高光。");
                return;
            }

            if (pickedPatch.HasValue && !fit.HasNeutralEvidence)
            {
                StatusText = Loc.T("取样区缺少可用像素，请在有细节的灰色或白色物体上重新拖框。");
                return;
            }
            CancelRollAnalysis();
            CommitUndo();
            SetRangeNeutral(baseline.RangeNeutralManual, pickedPatch.HasValue ? SourceRegion(pickedPatch) : _rangeNeutralPatch);
            if (repairedBase)
            {
                _suppressRender = true;
                try { DMinPerChannel = baseline.DMinPerChannel; }
                finally { _suppressRender = false; }
                InvalidateBaseEndpointDiagnostics();
                FilmBaseText = Loc.T("片基：从画面外重新估计");
            }
            SetRangeMethod(selectedMethod);
            if (newRegion.HasValue) SetAnalysisSelection(newRegion);
            FinishRangeEdit(frame, fit);
            StatusText = RangeResultText(fit);
        });
    }

    private string RangeResultText(ExposureRangeDevelopment fit)
    {
        if (Monochrome) return Loc.T("区域显影完成 · 已按框内明暗校准");
        if (fit.ColorStrength == 0) return Loc.T("区域显影完成 · 偏色修正强度为零");
        if (_rangeNeutralManual)
        {
            if (fit.HasNeutralEvidence) return Loc.T("区域显影完成 · 已使用手动指定的中性色");
            return _rangeNeutralPatch.HasValue
                ? Loc.T("已校准明暗 · 原取样区缺少可用像素，请重新指定中性色")
                : Loc.T("已校准明暗 · 点「指定中性色」后在画面上拖框");
        }
        return fit.HasNeutralEvidence ? Loc.T("区域显影完成 · 已自动识别中性色并校正偏色")
            : Loc.T("已校准明暗 · 框内未找到可靠中性色，已沿用原有色彩");
    }

    private ExposureRangeDevelopment? FitSelectedPicture(WorkingFrame source, FrameParams p, ExposureRegion? selection,
        Box bounds, ExposureRangeMethod method, ExposureRangeTone tone, double strength, ExposureRegion? localPatch)
    {
        p.RangeDevelopment = null;
        // A manual reference can be elsewhere on the same frame; keep the entire
        // image in analysis coordinates while the metering rectangle limits the tone fit.
        if (p.RangeNeutralManual) selection ??= ExposureRegion.Rectangle(bounds);
        p.CropRect = selection is null ? bounds : null;
        p.SplitCell = null;
        p.QuarterTurns = 0;
        p.Rotation = 0;
        p.FlipH = p.FlipV = false;
        p.SprocketEnabled = p.DustEnabled = false;
        p.OutputIntent = OutputIntent.None;
        var positive = Pipeline.Render(source, p, _colorPipelineVersion, ColorManagement).Pixels;
        return ExposureRangeDevelopment.Fit(positive, selection, tone, strength, p.Monochrome, method, p.RangeNeutralManual, localPatch);
    }

    private bool TryRecoverRangeFilmBase(ImageBuffer preview, FrameParams baseline)
    {
        if (LockRangeFilmBase || Monochrome || UseMediumFormatCalibration) return false;
        double lamp = Sprocket.EstimateColorNegativeBoardThreshold(preview);
        if (lamp >= Sprocket.NoBoard) return false;
        var values = Stage1Source(preview) ?? preview;
        double[]? candidate = FilmBase.EstimateTBaseByMode(preview, lamp, values);
        if (candidate is null || candidate.Min() <= 0 || candidate.Max() >= 0.98
            || candidate[0] / candidate[2] < 1.10) return false;

        // The lamp and the transmission mode are measured on the full frame, independent of
        // the selected picture. Keep an established base unless the old estimate was far too dark.
        double[] previous = TBaseFromDensity(baseline.DMinPerChannel);
        bool unset = baseline.DMinPerChannel.All(d => d <= 0.001) && baseline.TBase.All(t => t >= 0.999);
        if (!unset && candidate.Sum() <= previous.Sum() * 1.40) return false;
        double[] density = TBaseToDensity(candidate);
        if (density.Where((d, channel) => baseline.DMaxPerChannel[channel] - d < 0.12).Any()) return false;
        baseline.DMinPerChannel = density;
        return true;
    }
}
