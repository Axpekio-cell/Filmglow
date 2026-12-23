using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace OpenRevelare.Gui.Views;

public partial class MainWindow
{
    private async void OnImportSlideLight(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { IsPositiveFilm: true, IsBusy: false, SlideTaskRunning: false } vm) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Loc.T("选择曝光适中、无遮挡的空灯板 RAW"),
            AllowMultiple = false,
        });
        if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
        string? name = await new PromptDialog(Loc.T("保存翻拍光源预设"),
            Loc.T("输入相机、灯板与镜头设置，便于下次选择"), Path.GetFileNameWithoutExtension(path)).ShowDialog<string?>(this);
        if (!string.IsNullOrWhiteSpace(name)) await vm.ImportSlideLightAsync(path, name);
    }

    private void OnSlidePickNeutral(object? sender, RoutedEventArgs e)
    {
        if (Vm is { } vm) vm.SlideNeutralAutomatic = false;
        OnSampleDisplayNeutralClick(sender, e);
    }

    private void OnApplySlideLight(object? sender, RoutedEventArgs e) => Vm?.ApplySelectedSlideLight();
    private void OnDeleteSlideLight(object? sender, RoutedEventArgs e) => Vm?.DeleteSelectedSlideLight();
    private void OnSyncSlideLight(object? sender, RoutedEventArgs e) => Vm?.ApplySlideLightToTargets();
    private async void OnDiagnoseSlide(object? sender, RoutedEventArgs e)
    {
        if (Vm is { } vm) await vm.DiagnoseSlideExposureAsync();
    }
}
