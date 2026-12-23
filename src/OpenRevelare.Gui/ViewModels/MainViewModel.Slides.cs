using System.Collections.ObjectModel;
using OpenRevelare.Core;
using OpenRevelare.Gui.Services;

namespace OpenRevelare.Gui.ViewModels;

public partial class MainViewModel
{
    private SlideLightReference? _slideLight;
    private PositiveViewingMode _slideView;
    private double _slideViewStrength = 100;
    private string _slideExposureText = "";
    private bool _slideTaskRunning;
    private CancellationTokenSource? _slideExposureCts;
    private bool _slideNeutralAutomatic;
    private double[]? _slideNeutralGains;

    public ObservableCollection<SlideLightReference> SlideLightPresets { get; } =
        new((Settings.Current.SlideLights ?? []).Where(p => p is { IsValid: true }));
    public SlideLightReference? SelectedSlideLightPreset { get; set; }
    public string SlideLightStatus => _slideLight is { } p ? Loc.F($"光源预设 · {p.Name}")
        : _positiveWhiteReferenceSet ? Loc.T("光源 · 当前帧手动采样") : Loc.T("光源 · 使用文件白平衡");
    public string SlideExposureText
    {
        get => _slideExposureText;
        private set => SetProperty(ref _slideExposureText, value);
    }
    public bool SlideTaskRunning
    {
        get => _slideTaskRunning;
        private set => SetProperty(ref _slideTaskRunning, value);
    }

    public bool CanAdjustSlideView => _slideView != PositiveViewingMode.Original;

    public int SlideViewIndex
    {
        get => (int)_slideView;
        set
        {
            if (!Enum.IsDefined((PositiveViewingMode)value) || _slideView == (PositiveViewingMode)value) return;
            if (_suppressRender || _restoring) { _slideView = (PositiveViewingMode)value; return; }
            EditSlide(() =>
            {
                SetProperty(ref _slideView, (PositiveViewingMode)value, nameof(SlideViewIndex));
                OnPropertyChanged(nameof(CanAdjustSlideView));
            });
        }
    }
    public double SlideViewStrength
    {
        get => _slideViewStrength;
        set
        {
            value = Math.Clamp(value, 0, 100);
            if (value == _slideViewStrength) return;
            if (_suppressRender || _restoring) { _slideViewStrength = value; return; }
            EditSlide(() => SetProperty(ref _slideViewStrength, value));
        }
    }
    public bool SlideNeutralAutomatic
    {
        get => _slideNeutralAutomatic;
        set
        {
            if (value == _slideNeutralAutomatic || _suppressRender || _restoring) return;
            EditSlide(() =>
            {
                SetProperty(ref _slideNeutralAutomatic, value);
                _slideNeutralGains = value ? EstimateSlideNeutral() : null;
            });
            StatusText = !value ? Loc.T("已使用光源校准与手动调色")
                : _slideNeutralGains is null ? Loc.T("画面内没有可靠中性色，已使用光源校准")
                : Loc.T("已按成像区中性色校正，可关闭自动中性色对比");
        }
    }

    private double[]? EstimateSlideNeutral()
    {
        if (_previewLinear is not { } raw) return null;
        var p = ForPreview(BuildParams());
        p.QuarterTurns = 0; p.Rotation = 0; p.CropRect = null;
        p.FlipH = p.FlipV = false; p.DustEnabled = false;
        p.SlideNeutralGains = null;
        var positive = Pipeline.ProcessFrame(Resample.Box(raw, 850), p);
        return Monochrome ? null : PositiveFilmCalibration.EstimateNeutral(positive, LocalAnalysisCorners);
    }

    private void EditSlide(Action edit)
    {
        if (!IsPositiveFilm || !_paramsLoaded || CurrentFrame is null || IsBusy || SlideTaskRunning) return;
        CommitUndo();
        edit();
        MarkEdit();
        ScheduleRender(markEdit: false);
        CommitLiveParams(CurrentFrame);
        CommitUndo();
        SetThumbnail(CurrentFrame, null);
        RestartThumbnails();
    }

    private void LoadSlideSettings(FrameParams p)
    {
        _slideExposureCts?.Cancel();
        _slideLight = p.SlideLight?.Copy();
        _slideView = p.PositiveView;
        _slideViewStrength = p.PositiveViewStrength * 100;
        _slideNeutralAutomatic = p.SlideNeutralAutomatic;
        _slideNeutralGains = p.SlideNeutralGains is null ? null : (double[])p.SlideNeutralGains.Clone();
        SlideExposureText = "";
        foreach (string name in new[] { nameof(SlideLightStatus), nameof(SlideViewIndex),
            nameof(SlideViewStrength), nameof(SlideNeutralAutomatic), nameof(CanAdjustSlideView) }) OnPropertyChanged(name);
    }

    public async Task ImportSlideLightAsync(string path, string name)
    {
        if (!IsPositiveFilm || SlideTaskRunning || IsBusy || CurrentFrame is not { } frame) return;
        SlideTaskRunning = true;
        try
        {
            if (!RawDecode.IsRawExtension(path)) throw new ArgumentException(Loc.T("请选择空灯板 RAW 原片。"));
            var stamp = SourceStamp.Capture(path);
            var reference = await Task.Run(() =>
            {
                var pixels = RawDecode.DecodeRawDownsampled(path, RawDecode.FbddMode.Off, [750], RawDecode.Demosaic.Preview).Previews[0];
                var measured = SlideLightReference.Measure(pixels, name, RawDecode.TryReadCameraName(path));
                stamp.RequireCurrent();
                return measured;
            });
            if (_disposed || frame != CurrentFrame || !IsPositiveFilm) return;
            SlideTaskRunning = false;
            string requestedName = reference.Name;
            int suffix = 2;
            while (SlideLightPresets.Any(p => p.Name == reference.Name))
                reference = reference with { Name = requestedName + " (" + suffix++ + ")" };
            SlideLightPresets.Add(reference);
            Settings.Current.SlideLights = SlideLightPresets.Select(p => p.Copy()).ToList();
            Settings.Save();
            SelectedSlideLightPreset = reference;
            OnPropertyChanged(nameof(SelectedSlideLightPreset));
            ApplySlideLight(reference);
        }
        catch (Exception ex) { StatusText = Loc.F($"光源参考读取失败：{ex.Message}"); }
        finally { SlideTaskRunning = false; }
    }

    private void ApplySlideLight(SlideLightReference reference)
    {
        if (CurrentFrame is not { } frame || !RawDecode.IsRawExtension(frame.Path))
        {
            StatusText = Loc.T("光源预设适用于相机 RAW；扫描 TIFF 请使用文件颜色配置。");
            return;
        }
        string camera = RawDecode.TryReadCameraName(frame.Path);
        if (camera != reference.Camera)
        {
            StatusText = Loc.T("参考图与当前照片的相机型号不同，请为这台相机重新采集光源参考。");
            return;
        }
        EditSlide(() =>
        {
            _slideLight = reference.Copy();
            _slideNeutralGains = null;
            _slideNeutralAutomatic = false;
            OnPropertyChanged(nameof(SlideLightStatus));
            OnPropertyChanged(nameof(SlideNeutralAutomatic));
        });
        StatusText = SlideLightStatus;
    }

    public void ApplySelectedSlideLight()
    {
        if (SelectedSlideLightPreset is { IsValid: true } reference) ApplySlideLight(reference);
    }

    public void DeleteSelectedSlideLight()
    {
        if (SelectedSlideLightPreset is not { } reference) return;
        SlideLightPresets.Remove(reference);
        Settings.Current.SlideLights = SlideLightPresets.Select(p => p.Copy()).ToList();
        Settings.Save();
        SelectedSlideLightPreset = null;
        OnPropertyChanged(nameof(SelectedSlideLightPreset));
        StatusText = Loc.T("已移除保存的预设，工程中的校准数值继续随工程保存");
    }

    public void ApplySlideLightToTargets()
    {
        if (!IsPositiveFilm || CurrentFrame is null || _slideLight is not { IsValid: true } reference || SlideTaskRunning) return;
        var targets = FrameScope.OtherFrames(Frames, CurrentFrame, HasFrameSelection);
        if (targets.Any(f => !f.Params.IsPositiveFilm || !RawDecode.IsRawExtension(f.Path)
            || RawDecode.TryReadCameraName(f.Path) != reference.Camera))
        {
            StatusText = Loc.T("目标包含其他相机或非正片 RAW，请只勾选使用同一光源拍摄的正片。");
            return;
        }
        if (TryApplyBatch(targets, p =>
        {
            p.SlideLight = reference.Copy();
            p.SlideNeutralGains = null;
            p.SlideNeutralAutomatic = false;
        }, CurrentFrame))
        {
            RestartThumbnails();
            StatusText = Loc.F($"已把光源校准应用到 {targets.Count} 帧");
        }
    }

    public void DetectSlidePictureArea()
    {
        if (!IsPositiveFilm || IsBusy || SlideTaskRunning || _previewLinear is not { } raw) return;
        TrySample(Loc.T("自动识别画面"), () =>
        {
            _previewStamp?.RequireCurrent();
            var p = ForPreview(BuildParams());
            var oriented = FilmAutoCrop.Prepare(Resample.Box(raw, 1000), p);
            if (PositivePictureArea.Find(oriented, p.CropRect) is { } area)
                SetSlidePictureRegion(MapDisplayedAnalysisCorners(area, p));
            else StatusText = Loc.T("未能可靠识别反转片画面，请用「框选画面」指定成像区。");
        });
    }

    public void SetSlidePictureRegion(ExposureRegion region)
    {
        EditSlide(() =>
        {
            SetAnalysisSelection(region);
            if (_slideNeutralAutomatic) _slideNeutralGains = EstimateSlideNeutral();
            SlideExposureText = "";
        });
        StatusText = Loc.T("已设置反转片成像区，可检查 RAW 曝光");
    }

    public async Task DiagnoseSlideExposureAsync()
    {
        if (!IsPositiveFilm || IsBusy || SlideTaskRunning || CurrentFrame is not { } frame) return;
        if (!RawDecode.IsRawExtension(frame.Path))
        {
            StatusText = Loc.T("RAW 曝光检查需要相机原始文件。");
            return;
        }
        if (_analysisCorners is not { } region)
        {
            DetectSlidePictureArea();
            if (_analysisCorners is not { } found) return;
            region = found;
        }
        var stamp = SourceStamp.Capture(frame.Path);
        using var cancellation = new CancellationTokenSource();
        _slideExposureCts = cancellation;
        SlideTaskRunning = true;
        SlideExposureText = Loc.T("正在抽样检查成像区 RAW，按条带读取…");
        try
        {
            var report = await Task.Run(() => SlideExposureReport.Read(frame.Path, region, cancellation.Token));
            stamp.RequireCurrent();
            if (_disposed || frame != CurrentFrame || _analysisCorners != region) return;
            SlideExposureText = report.Description;
            StatusText = report.NearWhiteFraction.Max() > .001
                ? Loc.T("成像区存在近饱和样本，建议降低翻拍曝光并试拍对比")
                : Loc.T("抽样检查完成，未发现大面积近饱和高光");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (frame == CurrentFrame) SlideExposureText = Loc.F($"RAW 检查失败：{ex.Message}");
        }
        finally { _slideExposureCts = null; SlideTaskRunning = false; }
    }
}
