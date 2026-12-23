using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using OpenRevelare.Core;
using OpenRevelare.Gui.Models;
using OpenRevelare.Gui.Services;

namespace OpenRevelare.Gui.Views;

public partial class MainWindow
{
    private LumixCaptureWindow? _lumixWindow;
    private CancellationTokenSource? _lumixSession;

    private void RefreshLumixLabel() =>
        TetherLabel.Text = _lumixSession is null ? Loc.T("联机翻拍") : Loc.T("结束联机");

    private async void OnLumixCaptureClick(object? sender, RoutedEventArgs args)
    {
        if (!OperatingSystem.IsMacOSVersionAtLeast(14) || Vm is not { } vm) return;
        if (_lumixSession is not null)
        {
            StopLumixCapture();
            return;
        }

        bool capturePositive = vm.IsPositiveFilm;
        bool captureMonochrome = vm.Monochrome;
        Catalog.Roll? rollAtStart = vm.CurrentRoll;
        bool startNew = true;
        if (rollAtStart is not null && vm.Frames.Count > 0 && RawDecode.IsRawExtension(vm.Frames[0].Path))
        {
            bool chosen = false;
            await new InfoDialog(Loc.T("联机翻拍"), Loc.F($"将后续保存的 RW2 加入「{rollAtStart.Title}」，或从首张 RW2 建立与当前片型相同的联机卷。"))
                .WithAction(Loc.T("加入当前卷"), Loc.T("取消"), () => { startNew = false; chosen = true; })
                .WithSecondaryAction(Loc.T("新建联机卷"), () => chosen = true)
                .ShowDialog(this);
            if (!chosen) return;
        }

        IReadOnlyList<IStorageFolder> folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = Loc.T("选择接收 RW2 的本地文件夹"),
            AllowMultiple = false,
        });
        if (folders.FirstOrDefault()?.TryGetLocalPath() is not { } folder || _lumixSession is not null) return;

        string bundle = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Helpers", "PianguangCamera.app"));
        string executable = Path.Combine(bundle, "Contents", "MacOS", "PianguangCamera");
        if (!File.Exists(executable))
        {
            await new InfoDialog(Loc.T("联机翻拍"), Loc.T("当前运行目录缺少片光 USB 相机组件。请使用片光的 macOS 应用包。")).ShowDialog(this);
            return;
        }

        try
        {
            var watcher = await Task.Run(() => new LumixCaptureFolder(folder));
            if (_lumixSession is not null) return;
            var window = new LumixCaptureWindow(executable, watcher.Folder) { SlideCaptureMode = () => vm.IsPositiveFilm };
            _lumixWindow = window;
            var cancellation = _lumixSession = new CancellationTokenSource();
            window.Closed += (_, _) => { if (ReferenceEquals(_lumixWindow, window)) StopLumixCapture(); };
            window.Show(this);
            RefreshLumixLabel();
            LumixCaptureStatus.IsVisible = true;
            LumixCaptureStatus.Text = startNew ? Loc.T("等待首张 RW2，届时新建联机卷") : Loc.F($"等待 RW2 → {rollAtStart?.Title}");
            _ = FollowLumixFolderAsync(watcher, rollAtStart?.Id, startNew, cancellation, capturePositive, captureMonochrome);
        }
        catch (Exception ex)
        {
            StopLumixCapture();
            await new InfoDialog(Loc.T("联机启动失败"), ex.Message).ShowDialog(this);
        }
    }

    private async Task FollowLumixFolderAsync(LumixCaptureFolder watcher, string? targetId, bool startNew,
        CancellationTokenSource cancellation, bool capturePositive, bool captureMonochrome)
    {
        CancellationToken token = cancellation.Token;
        int count = 0;
        int unchangedAttempts = 0;
        string camera = "";
        try
        {
            while (true)
            {
                await Task.Delay(750, token);
                if (_lumixWindow is null || Vm is not { } vm) break;
                if (vm.IsBusy || vm.HasLongTask) continue;
                if (vm.CurrentRoll?.Id != targetId)
                {
                    string paused = Loc.T("联机导入暂停 · 切回联机卷后继续");
                    if (LumixCaptureStatus.Text != paused)
                        _lumixWindow?.ShowImportStatus(paused);
                    LumixCaptureStatus.Text = paused;
                    continue;
                }

                string[] ready = await Task.Run(() => watcher.Poll(DateTime.UtcNow), token);
                token.ThrowIfCancellationRequested();
                if (vm.CurrentRoll?.Id != targetId || vm.IsBusy || vm.HasLongTask) continue;
                if (ready.Length == 0) continue;
                if (string.IsNullOrEmpty(camera))
                {
                    camera = await Task.Run(() => RawDecode.TryReadCameraName(ready[0]), token);
                    token.ThrowIfCancellationRequested();
                    if (vm.CurrentRoll?.Id != targetId || vm.IsBusy || vm.HasLongTask) continue;
                }

                if (startNew)
                {
                    var config = new ImportConfig
                    {
                        IsPositiveFilm = capturePositive,
                        Monochrome = captureMonochrome,
                        AutoInvert = Settings.Current.AutoInvertOnImport && !capturePositive,
                    };
                    config.Paths.AddRange(ready);
                    await vm.LoadRollWithConfigAsync(config);
                    if (vm.CurrentRoll is { } newRoll && newRoll.Id != targetId)
                    {
                        targetId = newRoll.Id;
                        startNew = false;
                        vm.EnterDevelop();
                    }
                }
                else await vm.AddImagesAsync(ready);

                token.ThrowIfCancellationRequested();
                var imported = vm.Frames.Where(frame => !frame.IsVirtual)
                    .Select(frame => frame.Path).ToHashSet(StringComparer.Ordinal);
                int added = 0;
                foreach (string path in ready.Where(imported.Contains))
                {
                    watcher.MarkImported(path);
                    count++;
                    added++;
                }
                if (added == 0)
                {
                    if (++unchangedAttempts >= 3)
                    {
                        LumixCaptureStatus.Text = Loc.T("RW2 已保存，加入卷失败 · ") + vm.StatusText;
                        StopLumixCapture(keepStatus: true);
                        return;
                    }
                    continue;
                }
                unchangedAttempts = 0;
                string label = camera.Length > 0 ? $" · {camera}" : "";
                LumixCaptureStatus.Text = Loc.F($"已接收 {count} 张 RW2{label} · {Path.GetFileName(ready.Last(imported.Contains))}");
                _lumixWindow?.ShowImportStatus(LumixCaptureStatus.Text);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!ReferenceEquals(cancellation, _lumixSession)) return;
            LumixCaptureStatus.Text = Loc.T("联机导入停止 · ") + ex.Message;
            StopLumixCapture(keepStatus: true);
        }
        finally
        {
            if (ReferenceEquals(cancellation, _lumixSession))
                StopLumixCapture(keepStatus: count > 0);
            cancellation.Dispose();
        }
    }

    private void StopLumixCapture(bool keepStatus = false)
    {
        var session = _lumixSession;
        _lumixSession = null;
        session?.Cancel();
        var window = _lumixWindow;
        _lumixWindow = null;
        if (window?.IsVisible == true) window.Close();
        RefreshLumixLabel();
        LumixCaptureStatus.IsVisible = keepStatus;
    }
}
