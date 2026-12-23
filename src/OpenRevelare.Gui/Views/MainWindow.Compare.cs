using Avalonia.Controls;
using Avalonia.Threading;
using OpenRevelare.Gui.Controls;
using OpenRevelare.Presentation;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using OpenRevelare.Gui.Models;
using OpenRevelare.Gui.Services;

namespace OpenRevelare.Gui.Views;

public partial class MainWindow
{
    private Bitmap? _referenceBitmap;
    private RollFrame? _referenceFrame;
    private int _referenceRequest;

    // Pin the immutable scene before the VM moves to the next frame. A bitmap alone
    // bypasses the monitor transform and HDR soft proof on the native display paths.
    private PresentationScene? _referenceScene;
    private float _referenceHeadroom;
    private IPreviewHost? _referenceHost;
    private bool _drawingReference;
    private int _referenceRevision;

    private void AttachReferenceHost()
    {
        if (ActivePreview?.CurrentContract is null || Vm is not { } vm || _referenceHost != null || _referenceScene == null) return;
        IPreviewHost host = OperatingSystem.IsMacOS() ? new MacOSPreviewHost() : new WindowsPreviewHost();
        _referenceHost = host;
        host.ConfigureColorManagement(vm.PresentationColorManagement);
        ((Control)host).PropertyChanged += OnReferencePropertyChanged;
        host.PresentationRecoveryRequested += OnReferenceChanged;
        ReferenceSurface.SizeChanged += OnReferenceChanged;
        ReferenceSurface.Children.Add((Control)host);
    }

    private void OnReferencePropertyChanged(object? sender, Avalonia.AvaloniaPropertyChangedEventArgs args)
    {
        if (args.Property.Name == nameof(IPreviewHost.CurrentContract)) QueueReference();
    }

    private void OnReferenceChanged(object? sender, EventArgs args) => QueueReference();

    private void QueueReference()
    {
        if (_referenceScene == null) return;
        _referenceRevision++;
        if (_drawingReference) return;
        _drawingReference = true;
        Dispatcher.UIThread.Post(DrawReference, DispatcherPriority.Background);
    }

    private async void DrawReference()
    {
        try
        {
            // Coalesce resizes and discard obsolete frames after repinning or closing.
            int revision;
            do
            {
                revision = _referenceRevision;
                if (_referenceHost is not { CurrentContract: { } contract } host ||
                    _referenceScene is not { } scene || Vm is not { } vm) return;
                var bounds = ReferenceSurface.Bounds;
                if (bounds.Width <= 0 || bounds.Height <= 0) return;
                var size = new OpenRevelare.Presentation.PixelSize(
                    RoundPhysical(bounds.Width, RenderScaling), RoundPhysical(bounds.Height, RenderScaling));
                var geometry = new PreviewViewportGeometry(scene.Size,
                    new PreviewSize(bounds.Width, bounds.Height), RenderScaling, 1, new PreviewPoint(0, 0));
                var destination = RoundUnclipped(geometry.DisplayedImagePhysical);
                var color = ParseViewerBackground();
                float headroom = _referenceHeadroom;
                var buffer = await Task.Run(() =>
                {
                    var background = PresentationSceneFactory.SolidSrgb(color.R, color.G, color.B,
                        byte.MaxValue, contract.ReferenceWhiteScale);
                    var fitted = FitForDisplay(scene, headroom, contract);
                    var final = CpuPresentationCompositor.Compose(background, size,
                        [new PresentationOverlay(fitted, destination)]);
                    return vm.BuildPresentationBuffer(final, contract);
                });
                if (revision == _referenceRevision && host == _referenceHost && contract == host.CurrentContract)
                    host.PresentNewest(buffer);
            } while (revision != _referenceRevision);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            DetachReferenceHost();
            ReportWindowsCompositionFailure(_windowsPresentationEpoch, ex);
        }
        finally { _drawingReference = false; }
    }

    private void DetachReferenceHost()
    {
        _referenceRevision++;
        if (_referenceHost is not { } host) return;
        _referenceHost = null;
        ReferenceSurface.SizeChanged -= OnReferenceChanged;
        ((Control)host).PropertyChanged -= OnReferencePropertyChanged;
        host.PresentationRecoveryRequested -= OnReferenceChanged;
        ReferenceSurface.Children.Remove((Control)host);
        host.Dispose();
    }

    private void ReleaseReference()
    {
        _referenceRequest++;
        _referenceScene = null;
        DetachReferenceHost();
        ReferencePane.IsVisible = false;
        PreviewViewport.Margin = default;
        CompareBtn.IsChecked = false;
        CompareLayout.ColumnDefinitions[0].Width = new GridLength(0);
        ReferenceImage.Source = null;
        _referenceBitmap?.Dispose();
        _referenceBitmap = null;
        _referenceFrame = null;
    }

    private void OnCompareClick(object? sender, RoutedEventArgs args)
    {
        if (CompareBtn.IsChecked == true) PinReference(true);
        else { ReleaseReference(); ResetZoom(); }
    }

    private void OnRepinClick(object? sender, RoutedEventArgs args) => PinReference(false);

    private async void PinReference(bool advance)
    {
        if (Vm is not { CurrentFrame: { } source, HasOtherFrames: true, IsBusy: false } vm)
        {
            CompareBtn.IsChecked = _referenceFrame != null;
            return;
        }
        int request = ++_referenceRequest;
        try
        {
            if (_mode == SampleMode.Crop) CommitCrop();
            else if (_mode != SampleMode.None) ExitMode();
            if (ViewNegBtn.IsChecked == true) ToggleNegative();
            await vm.ScheduledRenderTask;
            if (request != _referenceRequest || !IsVisible) return;
            if (source != vm.CurrentFrame || vm.IsLibraryMode || !vm.ScheduledRenderTask.IsCompletedSuccessfully
                || !vm.Frames.Contains(source) || vm.CopyPositivePreview() is not { } bitmap)
            {
                CompareBtn.IsChecked = _referenceFrame != null;
                vm.StatusText = Loc.T("请等待成片预览完成后再固定样片。");
                return;
            }
            var previous = _referenceBitmap;
            _referenceBitmap = bitmap;
            _referenceFrame = source;
            ReferenceImage.Source = bitmap;
            previous?.Dispose();
            ReferenceLabel.Text = Loc.T("样片") + "  ·  " + source.FileName;
            CompareLayout.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
            PreviewViewport.Margin = new Avalonia.Thickness(3, 0, 0, 0);
            ReferencePane.IsVisible = true;
            _referenceScene = vm.PreviewScene;
            _referenceHeadroom = vm.PreviewHighlightHeadroom;
            AttachReferenceHost();
            QueueReference();
            ResetZoom();
            int index = vm.Frames.IndexOf(source);
            if (advance && index + 1 < vm.Frames.Count) vm.CurrentFrame = vm.Frames[index + 1];
            else vm.StatusText = Loc.T("左侧样片已固定。可在胶片栏选择右图。");
        }
        catch (Exception ex)
        {
            if (request != _referenceRequest) return;
            ReleaseReference();
            vm.StatusText = Loc.T("样片固定失败 · ") + ex.Message;
        }
    }
}
