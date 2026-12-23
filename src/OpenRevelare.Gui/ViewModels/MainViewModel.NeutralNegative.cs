using OpenRevelare.Core;
using OpenRevelare.Gui.Models;
using OpenRevelare.Gui.Services;

namespace OpenRevelare.Gui.ViewModels;

public partial class MainViewModel
{
    private bool _neutralNegativeEnabled;
    private NeutralNegativeDevelopment? _neutralNegative;
    private NegativeGradeState? _styledGrade, _neutralGrade;
    private NeutralNegativeMethod _neutralMethod = NeutralNegativeMethod.Balanced;

    public int NeutralMethodIndex
    {
        get => _neutralMethod switch { NeutralNegativeMethod.JointEndpoints => 0, NeutralNegativeMethod.IndependentChannels => 1, _ => 2 };
        set
        {
            if (value is not (0 or 1 or 2) || value == NeutralMethodIndex || IsBusy || RollAnalysisPending) return;
            var method = value switch { 0 => NeutralNegativeMethod.JointEndpoints, 1 => NeutralNegativeMethod.IndependentChannels, _ => NeutralNegativeMethod.Balanced };
            if (_neutralNegative is null) { _neutralMethod = method; OnPropertyChanged(); return; }
            _ = CalibrateNeutralNegativeAsync(false, method: method);
        }
    }

    public string NeutralNegativeEndpoints => _neutralNegative is not { } n ? "" :
        Loc.F($"片基透射锚点：R {Math.Pow(10, -n.BlackDensity[0]):F4} · G {Math.Pow(10, -n.BlackDensity[1]):F4} · B {Math.Pow(10, -n.BlackDensity[2]):F4}")
        + "\n" + Loc.F($"高密度锚点：R {Math.Pow(10, -n.WhiteDensity[0]):F4} · G {Math.Pow(10, -n.WhiteDensity[1]):F4} · B {Math.Pow(10, -n.WhiteDensity[2]):F4}");

    public bool UseNeutralNegative => IsNegativeFilm && !Monochrome && _neutralNegativeEnabled && _neutralNegative is { IsValid: true };
    public bool CanEditStyledCalibration => !UseNeutralNegative;

    // A failed first automatic fit leaves the styled grade active. Keep a manual way in.
    private bool _offerManualNeutral;
    public bool ShowNeutralSelection => CanEditNegativeChannels && (UseNeutralNegative || _offerManualNeutral);
    public string NeutralNegativeStatus => _neutralNegative is null ? Loc.T("选择中性自动后测量成像区")
        : _neutralNegative.Method == NeutralNegativeMethod.Balanced
        ? (_neutralNegative.HasNeutralEvidence ? Loc.T("均衡中性 · 已按画面校准明暗和中性色") : Loc.T("均衡中性 · 已保护高光，颜色为场景估计"))
        : _neutralNegative.Method == NeutralNegativeMethod.JointEndpoints
        ? Loc.T("联合端点 · 同组像素的 RGB 校准；高密度锚点来自画面估计")
        : _neutralNegative.HasNeutralEvidence ? Loc.T("中性自动 · 已按成像区对齐通道，并以中性色细化校准")
        : Loc.T("中性自动 · 已按成像区统计对齐通道，颜色为自动估计");
    public string NegativeAutoRollHint => UseNeutralNegative
        ? Loc.T("逐帧分析整卷，保存每张照片的中性参考与独立成片调整。")
        : UseMediumFormatCalibration
        ? Loc.T("从片边校准片基，按整卷画面估计亮端。保留已锁定的有效片基。")
        : Loc.T("遍历整卷解出片基/端点、白平衡、D-max 与黑白场，一套参数应用到所有帧。覆盖已有的白平衡与色阶，不改动裁切。");
    public string NegativeAutoFrameHint => UseNeutralNegative
        ? Loc.T("重新分析当前帧的中性参考，保留本模式的成片调整。")
        : UseMediumFormatCalibration
        ? Loc.T("仅用当前画面估计亮端，其他帧保留原校准。")
        : Loc.T("只对当前帧做同样的自动流程，不动其他帧、也不改动裁切——用于整卷参数对这一张不合适时。");

    public int NegativeModeIndex
    {
        get => _neutralNegativeEnabled ? 1 : 0;
        set
        {
            if (value is not (0 or 1) || (value == 1) == _neutralNegativeEnabled
                || !_paramsLoaded || !IsNegativeFilm || Monochrome || IsBusy) return;
            if (value == 1 && _neutralNegative is null)
            {
                _ = CalibrateNeutralNegativeAsync(false);
                OnPropertyChanged(nameof(NegativeModeIndex));
                return;
            }
            CancelRollAnalysis();
            CommitUndo();
            var p = CurrentParamsForStorage();
            NegativeGradeState.SelectMode(p, value == 1);
            CurrentFrame!.Params = p;
            LoadParams(p);
            MarkEdit();
            ScheduleRender(markEdit: false);
            CommitLiveParams(CurrentFrame);
            CommitUndo();
            SetThumbnail(CurrentFrame, null);
            RestartThumbnails();
            StatusText = value == 1 ? NeutralNegativeStatus : Loc.T("已切回现有风格去色罩");
        }
    }

    private void LoadNeutralNegativeSettings(FrameParams p)
    {
        _offerManualNeutral = false;
        _neutralNegativeEnabled = p.NeutralNegativeEnabled;
        _neutralNegative = p.NeutralNegative?.Copy();
        _neutralMethod = _neutralNegative?.Method ?? NeutralNegativeMethod.Balanced;
        _styledGrade = p.StyledGrade?.Copy();
        _neutralGrade = p.NeutralGrade?.Copy();
        NotifyNegativeMode();
    }

    private void NotifyNegativeMode()
    {
        foreach (string name in new[] { nameof(UseNeutralNegative), nameof(CanEditStyledCalibration), nameof(ShowNeutralSelection),
            nameof(NegativeModeIndex), nameof(NeutralNegativeStatus), nameof(DisplayedAnalysisCorners),
            nameof(DisplayedAnalysisRegion), nameof(PrintLutHint), nameof(NegativeAutoRollHint), nameof(NegativeAutoFrameHint) }) OnPropertyChanged(name);
        OnPropertyChanged(nameof(NeutralMethodIndex));
        OnPropertyChanged(nameof(NeutralNegativeEndpoints));
    }

    private static ExposureRegion? FindNeutralPicture(ImageBuffer mask, FrameParams p, RollFrame frame,
        (double X, double Y, double W, double H)? margin, bool redetect)
    {
        if (!redetect && p.NeutralNegative?.Picture is { } reference)
            return LocalPatch(reference, margin);
        if (!redetect && frame.Params.AnalysisCorners is { } selected)
            return LocalPatch(selected, margin);
        if (!redetect && frame.Params.AnalysisRect is { } manual)
            return LocalPatch(ExposureRegion.Rectangle(manual), margin);
        double lamp = Sprocket.EstimateColorNegativeBoardThreshold(mask);
        double[] filmBase = FilmBase.EstimateTBaseByMode(mask, lamp < Sprocket.NoBoard ? lamp : null)
            ?? TBaseFromDensity(p.DMinPerChannel);
        var oriented = Geometry.ApplyOrientation(mask, p.QuarterTurns, p.FlipH, p.FlipV);
        int width = oriented.Width, height = oriented.Height;
        oriented = Geometry.ApplyRotation(oriented, p.Rotation, fill: 0);
        var picture = NegativePictureArea.Find(oriented, filmBase, out _, p.CropRect);
        if (picture is null && p.CropRect is not null)
            picture = ExposureRegion.Rectangle((.04, .04, .92, .92));
        return picture?.Transform(point =>
        {
            if (p.CropRect is { } c) point = new(c.X + point.X * c.W, c.Y + point.Y * c.H);
            if (p.Rotation != 0) point = RotateSelectionPoint(point, p.Rotation, width, height);
            if (p.FlipV) point = new(point.X, 1 - point.Y);
            if (p.FlipH) point = new(1 - point.X, point.Y);
            for (int i = 0; i < (p.QuarterTurns % 4 + 4) % 4; i++) point = new(point.Y, 1 - point.X);
            return point;
        });
    }

    public async Task CalibrateNeutralNegativeAsync(bool wholeRoll, ExposureRegion? chosen = null,
        NeutralNegativeMethod? method = null, bool redetect = false)
    {
        if (_disposed || IsPositiveFilm || Monochrome || !_paramsLoaded || CurrentFrame is not { } current || IsBusy) return;
        CancelRollAnalysis();
        using var owner = new CancellationTokenSource();
        _autoInvertCts = owner;
        _rollProgressOwner = owner;
        var token = owner.Token;
        var selectedMethod = method ?? _neutralMethod;
        CommitLiveParams(current);
        int edit = _editVersion;
        var targets = wholeRoll ? Frames.ToArray() : [current];
        var snapshot = new SourceSnapshot(targets.Select(f => f.Path));
        var results = new List<(RollFrame Frame, FrameParams Params)>();
        var failures = new List<string>();
        RollAnalysisPending = true;
        try
        {
            foreach (var frame in targets)
            {
                token.ThrowIfCancellationRequested();
                ReportRollAnalysisProgress(owner, Loc.F($"中性自动 · {results.Count + failures.Count + 1}/{targets.Length} 帧"));
                try
                {
                    var p = frame.Params.Clone();
                    CalibrationSources.RequireCurrent(p);
                    var margin = SplitCropOf(frame);
                    var entry = await PreviewAsync(frame.Path, margin).WaitAsync(token);
                    var pixels = Resample.Box(entry.Working.Pixels, AnalysisMaxEdge);
                    var optical = ForRegion(p.Clone(), frame, margin);
                    optical.DustEnabled = false;
                    var fit = await Task.Run(() =>
                    {
                        var (mask, values) = Pipeline.NegativeCalibrationPixels(pixels, optical);
                        var picture = chosen is { } selection && frame == current ? selection
                            : FindNeutralPicture(mask, optical, frame, margin, redetect);
                        if (picture is null) throw new InvalidOperationException(Loc.T("请框选成像区后重新运行中性自动。"));
                        RawColorMetadata? camera = RawDecode.IsRawExtension(frame.Path)
                            && optical.InputPrimaries is null && optical.DecoupleMatrix is null
                            ? RawDecode.ReadColorMetadata(frame.Path) : null;
                        if (camera is { CameraToLinearSrgb: null })
                            throw new InvalidOperationException(Loc.T("RAW 缺少颜色矩阵，请使用带色彩配置的 TIFF。"));
                        var input = NeutralNegativeDevelopment.InputTransformFor(camera);
                        var output = NeutralNegativeDevelopment.OutputTransformFor(camera);
                        double lamp = Sprocket.EstimateColorNegativeBoardThreshold(mask);
                        double[]? filmBase = lamp < Sprocket.NoBoard
                            ? FilmBase.EstimateTBaseByMode(mask, lamp, values) : null;
                        if (filmBase is not null && (filmBase.Min() <= 0 || filmBase.Max() >= .98
                            || filmBase[0] / filmBase[2] < 1.1)) filmBase = null;
                        var measured = (selectedMethod switch
                        {
                            NeutralNegativeMethod.Balanced => NeutralNegativeDevelopment.FitBalanced(values, picture.Value, input, output, filmBase),
                            NeutralNegativeMethod.JointEndpoints => NeutralNegativeDevelopment.FitJointEndpoints(values, picture.Value, input, output, filmBase),
                            _ => NeutralNegativeDevelopment.Fit(values, picture.Value, input, output)
                        })
                            ?? throw new InvalidOperationException(Loc.T("成像区缺少可用的明暗变化，请扩大选框或使用手动校准。"));
                        var sourcePicture = margin is { } m
                            ? picture.Value.Transform(v => new(m.X + v.X * m.W, m.Y + v.Y * m.H)) : picture.Value;
                        return measured with { Picture = sourcePicture };
                    }, token);
                    NegativeGradeState.SelectMode(p, true);
                    p.NeutralNegative = fit;
                    results.Add((frame, p));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    failures.Add(frame.FileName + " · " + ex.Message);
                }
            }
            token.ThrowIfCancellationRequested();
            snapshot.RequireCurrent();
            if (_disposed || edit != _editVersion || current != CurrentFrame)
            {
                StatusText = Loc.T("编辑内容已变化，请重新运行中性自动。");
                return;
            }
            if (results.Count == 0)
            {
                _offerManualNeutral = true;
                StatusText = Loc.T("中性自动未应用 · ") + string.Join(" / ", failures.Take(3));
                return;
            }
            CommitUndo();
            foreach (var result in results) result.Frame.Params = result.Params;
            LoadParams(current.Params);
            _offerManualNeutral = results.All(r => r.Frame != current);
            MarkEdit();
            ScheduleRender(markEdit: false);
            CommitUndo();
            foreach (var result in results) SetThumbnail(result.Frame, null);
            RestartThumbnails();
            StatusText = Loc.F($"中性自动完成 · {results.Count} 帧")
                + (failures.Count > 0 ? Loc.F($" · {failures.Count} 帧需要手动选框") + " · " + string.Join(" / ", failures.Take(2))
                    : " · " + NeutralNegativeStatus);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { StatusText = Loc.T("中性自动未应用 · ") + ex.Message; }
        finally
        {
            if (ReferenceEquals(_autoInvertCts, owner))
            {
                _autoInvertCts = null;
                _rollProgressOwner = null;
                RollAnalysisPending = false;
                RollAnalysisProgress = "";
                NotifyNegativeMode();
            }
        }
    }
}
