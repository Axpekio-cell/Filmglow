using OpenRevelare.Core;
using OpenRevelare.Gui.Models;
using OpenRevelare.Gui.Services;

namespace OpenRevelare.Gui.ViewModels;

public partial class MainViewModel
{
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty] private bool _onlySelectedReferences;
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty] private bool _showMeteringArea;
    private Dictionary<RollFrame, MediumFormatCalibration.Measurement> _metering = new();
    public string MediumReport => _metering.Count == 0 ? "" : string.Join("\n", Frames.Select(f =>
        f.FileName + "  ·  " + (_metering.TryGetValue(f, out var info) ? info.Status switch
        {
            MediumFormatCalibration.SampleStatus.Accepted => Loc.T("亮度和颜色"),
            MediumFormatCalibration.SampleStatus.Outlier => Loc.T("仅亮度，偏色离群"),
            MediumFormatCalibration.SampleStatus.NarrowRange => Loc.T("明暗跨度不足"),
            MediumFormatCalibration.SampleStatus.ColourConflict => Loc.T("色彩分布不一致"),
            MediumFormatCalibration.SampleStatus.InvalidBase => Loc.T("片基无效"),
            _ => Loc.T("有效样本不足")
        } : Loc.T("未参与或重复画格"))));
    public bool HasMediumReport => CurrentFrame != null && Frames.Any(_metering.ContainsKey);
    private void NotifyMetering()
    {
        OnPropertyChanged(nameof(HasMediumReport));
        OnPropertyChanged(nameof(MediumReport));
        OnPropertyChanged(nameof(DisplayedAnalysisCorners));
    }
    partial void OnShowMeteringAreaChanged(bool value)
    {
        if (value) ShowAnalysisRegion = true;
        OnPropertyChanged(nameof(DisplayedAnalysisCorners));
    }
    private int _calibrationWorkflowIndex;
    public int CalibrationWorkflowIndex
    {
        get => _calibrationWorkflowIndex;
        set
        {
            if (value is not (0 or 1) || _calibrationWorkflowIndex == value) return;
            CancelRollAnalysis();
            AdoptCalibrationWorkflow(value == 1);
            MarkRollDirty();
        }
    }

    public bool UseMediumFormatCalibration => CalibrationWorkflowIndex == 1 && IsNegativeFilm && !Monochrome;

    private static bool Is120Format(string format) => format.TrimStart().StartsWith("120", StringComparison.OrdinalIgnoreCase);

    private void AdoptCalibrationWorkflow(bool medium)
    {
        SetProperty(ref _calibrationWorkflowIndex, medium ? 1 : 0, nameof(CalibrationWorkflowIndex));
        OnPropertyChanged(nameof(UseMediumFormatCalibration));
        OnPropertyChanged(nameof(NegativeAutoRollHint));
        OnPropertyChanged(nameof(NegativeAutoFrameHint));
    }

    private sealed record MediumInput(RollFrame Frame, string Key, WorkingFrame Source,
        FrameParams Settings, ExposureRegion? Picture, ExposureRegion? NeutralPatch, ImageBuffer Mask, ImageBuffer Values);

    private static ExposureRegion? MediumPicture(FrameParams p, (double X,double Y,double W,double H)? margin)
    {
        var bounds = p.AnalysisRect ?? UnorientRect(p.CropRect, p);
        ExposureRegion? region = p.AnalysisCorners ?? (bounds is { } b ? ExposureRegion.Rectangle(b) : null);
        return margin is { } m ? region?.Transform(v => new((v.X-m.X)/m.W,(v.Y-m.Y)/m.H)) : region;
    }

    private async Task CalibrateMediumFormatAsync(bool wholeRoll)
    {
        if (!_paramsLoaded || CurrentFrame is not { } current || !UseMediumFormatCalibration) return;
        _autoInvertCts?.Cancel();
        using var owner = new CancellationTokenSource();
        _autoInvertCts = owner;
        var token = owner.Token;
        RollAnalysisPending = true;
        try
        {
            CommitLiveParams(current);
            int edit = _editVersion;
            var targets = wholeRoll ? Frames.ToArray() : new[] { current };
            bool filter = wholeRoll && OnlySelectedReferences;
            var references = targets.Where(f => !filter || f.IsSelected).ToHashSet();
            if (references.Count == 0) throw new InvalidOperationException(Loc.T("请先勾选参与校准的参考帧。"));
            var snapshot = new SourceSnapshot(targets.Select(f => f.Path));
            var inputs = new List<MediumInput>();
            var small = new Dictionary<string, WorkingFrame>();
            foreach (var frame in targets)
            {
                token.ThrowIfCancellationRequested();
                var p = frame.Params.Clone();
                CalibrationSources.RequireCurrent(p);
                var pre = SplitCropOf(frame);
                string key = PreviewKey(frame.Path, pre);
                if (!small.TryGetValue(key, out var source))
                {
                    var entry = await PreviewAsync(frame.Path, pre).WaitAsync(token);
                    source = entry.Working.WithPixels(Resample.Box(entry.Working.Pixels, AnalysisMaxEdge));
                    small.Add(key, source);
                }
                var optical = p.Clone();
                optical.DustEnabled = false;
                var (mask, values) = Pipeline.NegativeCalibrationPixels(source.Pixels, optical);
                inputs.Add(new(frame, key, source, p, MediumPicture(p, pre), LocalPatch(p.RangeNeutralPatch, pre), mask, values));
                ReportRollAnalysisProgress(owner, Loc.F($"120 校准 · {inputs.Count}/{targets.Length} 帧"));
            }
            var unique = inputs.Where(i => references.Contains(i.Frame)).DistinctBy(i => i.Key).ToArray();
            var previousBase = !wholeRoll && _rollBaseCalibration is { Evidence: not FilmBaseEvidence.ContentInference, TotalFrames: > 1 } prior
                && TBaseToDensity(prior.TBase).Zip(current.Params.DMinPerChannel, (a,b) => Math.Abs(a-b)).Max() < .035
                ? prior : null;
            var result = await Task.Run(() =>
            {
                var masks = unique.Select(i => i.Mask).ToArray();
                var cuts = masks.Select(Sprocket.EstimateColorNegativeBoardThreshold).Where(v => v < Sprocket.NoBoard).Order().ToArray();
                double? cut = cuts.Length > 0 ? cuts[cuts.Length / 2] : null;
                var evidence = FilmBase.EstimateTBaseFromRollDetailed(masks, cut, unique.Select(i => i.Values).ToArray());
                bool inherited = evidence.Evidence == FilmBaseEvidence.ContentInference && previousBase is not null;
                if (inherited) evidence = previousBase!;
                var selected = inputs.First(i => i.Frame == current);
                bool hasManualBase = references.Contains(current) && selected.Settings.LockRangeFilmBase && selected.Settings.DMinPerChannel.Any(d => d > .001);
                if (!hasManualBase && evidence.Evidence == FilmBaseEvidence.ContentInference)
                    throw new InvalidOperationException(Loc.T("未找到可靠裸片基。请点「片基采样」，框选干净的未曝光片边并锁定，再运行校准。"));
                double[] common = hasManualBase ? selected.Settings.DMinPerChannel : TBaseToDensity(evidence.TBase);
                double[] BaseFor(MediumInput f) => f.Settings.LockRangeFilmBase && f.Settings.DMinPerChannel.Any(d => d > .001)
                    ? f.Settings.DMinPerChannel : common;
                var scenes = unique.Select(f => new MediumFormatCalibration.Frame(f.Values, f.Picture, TBaseFromDensity(BaseFor(f)))).ToArray();
                var notes = new MediumFormatCalibration.Measurement[scenes.Length];
                var high = MediumFormatCalibration.Estimate(scenes, token, notes) ?? throw new InvalidOperationException(
                    Loc.T("画格内缺少可用的明暗和色彩变化。请框选包含主体、阴影和亮部的画面，或用灰卡采样。"));
                int cleared = 0;
                foreach (var f in inputs)
                {
                    token.ThrowIfCancellationRequested();
                    var p = f.Settings;
                    // These endpoints use absolute density. Older projects may still have
                    // a non-unit reference from the original relative-density representation.
                    p.TBase = [1, 1, 1];
                    p.DMinPerChannel = (double[])BaseFor(f).Clone();
                    p.DMaxPerChannel = AddDMin(high.Density, p.DMinPerChannel);
                    if (p.RangeDevelopment is not { } previous) continue;
                    var fit = f.Picture is { } area ? FitSelectedPicture(f.Source, p.Clone(), area, area.Bounds(),
                        p.RangeMethod, previous.Tone, previous.ColorStrength, f.NeutralPatch) : null;
                    p.RangeDevelopment = fit is null ? null : fit with { ExpandedTone = previous.ExpandedTone };
                    if (fit is null) cleared++;
                }
                return (evidence, high, hasManualBase, inherited, cleared, notes);
            }, token);
            token.ThrowIfCancellationRequested();
            snapshot.RequireCurrent();
            foreach (var f in inputs) CalibrationSources.RequireCurrent(f.Settings);
            if (edit != _editVersion || !_paramsLoaded || !UseMediumFormatCalibration || CurrentFrame != current
                || targets.Any(f => !Frames.Contains(f)))
                throw new InvalidOperationException(Loc.T("分析期间画格或参数已更改，请重新运行。"));

            CommitUndo();
            foreach (var f in inputs) f.Frame.Params = f.Settings;
            _metering = unique.Select((f,i) => (f.Frame, Note: result.notes[i])).ToDictionary(v => v.Frame, v => v.Note);
            LoadParams(current.Params);
            NotifyMetering();
            var highlight = result.high with { RepresentativeFrame = Frames.IndexOf(unique[result.high.RepresentativeFrame].Frame) };
            UpdateCalibrationConfidence(result.evidence, highlight, false);
            _calibrationDiagnosticsRollWide = wholeRoll && !result.hasManualBase
                && inputs.All(f => !f.Settings.LockRangeFilmBase || f.Settings.DMinPerChannel.Zip(
                    TBaseToDensity(result.evidence.TBase), (a,b) => Math.Abs(a-b)).Max() < .035);
            if (result.hasManualBase) FilmBaseText = Loc.T("片基取自当前帧锁定的采样");
            else if (result.inherited) FilmBaseText = Loc.T("沿用整卷测得的片基");
            HighlightConfidenceText = Loc.F($"120 场景估计亮端 · {result.high.CandidateFrames}/{unique.Length} 帧提供依据");
            StatusText = Loc.T("120 无片头校准完成") + " · " + FilmBaseText + " · " + HighlightConfidenceText;
            if (result.cleared > 0) StatusText += Loc.F($" · {result.cleared} 帧的旧显影框需要重新选取");
            _legacyCalibration = NeedsRecalibration = false;
            MarkEdit();
            CommitUndo();
            foreach (var f in inputs) SetThumbnail(f.Frame, null);
            RestartThumbnails();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!token.IsCancellationRequested) StatusText = Loc.T("120 校准未应用 · ") + ex.Message; }
        finally
        {
            if (ReferenceEquals(_autoInvertCts, owner))
            {
                _autoInvertCts = null;
                RollAnalysisPending = false;
                RollAnalysisProgress = "";
                ReportBackground("");
            }
        }
    }
}
