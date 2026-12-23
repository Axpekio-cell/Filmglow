using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using OpenRevelare.Gui.Services;

namespace OpenRevelare.Gui.Views;

public partial class LumixCaptureWindow : Window
{
    internal Func<bool>? SlideCaptureMode { get; set; }

    private sealed record CameraEvent(string Kind, string Message);
    private static readonly JsonSerializerOptions CameraJson = new(JsonSerializerDefaults.Web);
    private static readonly Point Center = new(.5, .5);

    private readonly HashSet<string> _receivedNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly Stopwatch _transfer = new();
    private int _timeoutsOrErrors, _repeats, _readyCount, _focusCount;
    private readonly Queue<string> _events = new();
    private readonly DispatcherTimer _frames = new() { Interval = TimeSpan.FromMilliseconds(75) };
    private readonly CancellationTokenSource _lifetime = new();
    private string _executable = "";
    private string _folder = "";
    private string? _previewDirectory;
    private string? _previewPath;
    private Process? _camera;
    private Bitmap? _liveImage;
    private Bitmap? _previousLiveImage;
    private LumixFocusPreview? _focusPreview;
    private bool _closed, _pan, _reconnecting, _readingLive, _updatingQuality;
    private bool _cameraReady, _shotInProgress, _processingRaw;
    private DateTime _lastFrame;
    private Point _lastPointer;
    private Point _liveAnchor = Center, _rawAnchor = Center, _shotAnchor = Center;
    private int _liveZoom;
    private PixelSize _liveSize;

    public LumixCaptureWindow()
    {
        InitializeComponent();
        ZoomSelect.SelectionChanged += (_, _) => LayoutFrame();
        QualitySelect.SelectionChanged += OnQualityChanged;
        FrameBorder.SizeChanged += (_, _) => LayoutFrame();
        ScalingChanged += (_, _) => LayoutFrame();
        _frames.Tick += (_, _) => ReadFrameAsync();
        Closed += (_, _) => CloseCamera();
    }

    internal LumixCaptureWindow(string executable, string folder) : this()
    {
        _executable = executable;
        _folder = folder;
        FolderText.Text = folder;
        ToolTip.SetTip(FolderText, folder);
        Opened += (_, _) => Connect();
    }

    internal void ShowImportStatus(string status)
    {
        TransferText.Text = status;
        Record(status);
    }

    private Bitmap? CurrentImage => _focusPreview?.Image ?? _liveImage;
    private bool UsingRaw => _focusPreview is not null;

    private void UpdateCaptureControls()
    {
        bool ready = _cameraReady && !_shotInProgress && !_processingRaw && !_reconnecting;
        CaptureButton.IsEnabled = ready;
        FocusShotButton.IsEnabled = ready;
        ReconnectButton.IsEnabled = QualitySelect.IsEnabled = !_closed && !_shotInProgress && !_processingRaw && !_reconnecting;
    }

    private void Connect()
    {
        _lastFrame = DateTime.MinValue;
        _liveSize = default;
        _cameraReady = _shotInProgress = false;
        ConnectionText.Text = Loc.T("正在打开 USB 相机会话…");
        TransferText.Text = Loc.T("等待拍摄");
        ImageInfoText.Text = Loc.T("等待实时取景");
        QualityText.Text = "";
        NoFrameText.Text = Loc.T("相机 USB 模式请选择 PC(Tether)");
        CameraImage.Source = null;
        CameraImage.IsVisible = false;
        NoFrameText.IsVisible = true;
        ReleaseFocusPreview();
        _liveImage?.Dispose();
        _previousLiveImage?.Dispose();
        _liveImage = _previousLiveImage = null;
        UpdateCaptureControls();
        try
        {
            _previewDirectory ??= Directory.CreateTempSubdirectory("pianguang-live-").FullName;
            _previewPath = Path.Combine(_previewDirectory, "frame.jpg");
            File.Delete(_previewPath);
            var start = new ProcessStartInfo(_executable)
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            start.ArgumentList.Add(_folder);
            start.ArgumentList.Add(_previewPath);
            if (QualitySelect.SelectedIndex == 1) start.ArgumentList.Add("--camera-default");
            var camera = new Process { StartInfo = start, EnableRaisingEvents = true };
            _camera = camera;
            camera.OutputDataReceived += (_, args) => Receive(camera, args.Data);
            camera.ErrorDataReceived += (_, args) =>
            {
                if (args.Data is { Length: > 0 } text)
                    Dispatcher.UIThread.Post(() => { if (ReferenceEquals(camera, _camera)) Record(text); });
            };
            camera.Exited += (_, _) => Dispatcher.UIThread.Post(() => Ended(camera));
            camera.Start();
            camera.BeginOutputReadLine();
            camera.BeginErrorReadLine();
            _frames.Start();
        }
        catch (Exception ex)
        {
            ConnectionText.Text = Loc.T("无法启动相机组件 · ") + ex.Message;
            Record(ConnectionText.Text);
            _ = StopCameraAsync();
        }
    }

    private void Receive(Process camera, string? line)
    {
        if (string.IsNullOrEmpty(line)) return;
        CameraEvent? entry;
        try { entry = JsonSerializer.Deserialize<CameraEvent>(line, CameraJson); }
        catch (JsonException) { return; }
        if (entry is null) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (!ReferenceEquals(camera, _camera)) return;
            Record(entry.Message);
            switch (entry.Kind)
            {
                case "ready":
                    _readyCount++;
                    _cameraReady = true;
                    UpdateCaptureControls();
                    break;
                case "usb":
                case "session":
                    ConnectionText.Text = entry.Message;
                    break;
                case "quality":
                    QualityText.Text = entry.Message;
                    ToolTip.SetTip(QualityText, entry.Message);
                    break;
                case "live":
                case "preview-error":
                    NoFrameText.Text = entry.Message;
                    if (!UsingRaw && entry.Kind == "preview-error" && DateTime.UtcNow - _lastFrame > TimeSpan.FromSeconds(3))
                    {
                        CameraImage.IsVisible = false;
                        NoFrameText.IsVisible = true;
                    }
                    break;
                case "shooting":
                    if (!_transfer.IsRunning) _transfer.Restart();
                    _shotInProgress = true;
                    TransferText.Text = entry.Message;
                    UpdateCaptureControls();
                    break;
                case "focus-saved":
                    _transfer.Reset();
                    _focusCount++;
                    _shotInProgress = false;
                    _ = OpenRawFocusAsync(camera, entry.Message);
                    break;
                case "saved":
                case "shot-error":
                    if (entry.Kind == "saved")
                    {
                        if (!_receivedNames.Add(entry.Message)) _repeats++;
                        if (_transfer.IsRunning) Record($"快门准备到保存 · {_transfer.ElapsedMilliseconds} ms");
                    }
                    else _timeoutsOrErrors++;
                    _transfer.Reset();
                    _shotInProgress = false;
                    TransferText.Text = entry.Kind == "saved" ? Loc.T("RAW 已保存 · ") + entry.Message : entry.Message;
                    UpdateCaptureControls();
                    break;
                case "error":
                    _timeoutsOrErrors++;
                    _transfer.Reset();
                    _cameraReady = false;
                    ConnectionText.Text = entry.Message;
                    UpdateCaptureControls();
                    break;
                case "warning":
                    TransferText.Text = entry.Message;
                    break;
            }
        });
    }

    private void Record(string line)
    {
        _events.Enqueue($"{DateTime.Now:HH:mm:ss}  {line}");
        if (_events.Count > 100) _events.Dequeue();
    }

    private void Ended(Process camera)
    {
        if (!ReferenceEquals(camera, _camera)) return;
        _transfer.Reset();
        _cameraReady = _shotInProgress = false;
        UpdateCaptureControls();
        _frames.Stop();
        if (!UsingRaw)
        {
            CameraImage.IsVisible = false;
            NoFrameText.IsVisible = true;
            NoFrameText.Text = Loc.T("相机会话已结束，可重新连接");
        }
        Record($"相机组件退出 · {camera.ExitCode}");
        if (_closed || _reconnecting || camera.ExitCode != 3 || QualitySelect.SelectedIndex == 1) return;

        _updatingQuality = true;
        QualitySelect.SelectedIndex = 1;
        _updatingQuality = false;
        Record("最高画质查询超时，自动回到相机原画质并重连");
        _ = ReconnectAsync();
    }

    private async void ReadFrameAsync()
    {
        if (_previewPath is not { } path || _camera is not { } camera || _readingLive || UsingRaw || _closed) return;
        _readingLive = true;
        try
        {
            DateTime previousTime = _lastFrame;
            var (frame, modified) = await Task.Run(() => ReadNewFrame(path, previousTime));
            if (frame is null) return;
            if (!ReferenceEquals(camera, _camera) || _closed)
            {
                frame.Dispose();
                return;
            }
            _lastFrame = modified;
            _previousLiveImage?.Dispose();
            _previousLiveImage = _liveImage;
            _liveImage = frame;
            if (frame.PixelSize != _liveSize)
            {
                _liveSize = frame.PixelSize;
                Record($"实际 USB JPEG · {_liveSize.Width} × {_liveSize.Height}");
            }
            if (!UsingRaw) PresentFrame();
        }
        catch (IOException) { }
        catch (InvalidOperationException) { }
        finally { _readingLive = false; }
    }

    private static (Bitmap? Image, DateTime Modified) ReadNewFrame(string path, DateTime previous)
    {
        DateTime modified = File.GetLastWriteTimeUtc(path);
        if (modified <= previous || !File.Exists(path)) return (null, previous);
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return (new Bitmap(stream), modified);
    }

    private void PresentFrame()
    {
        Bitmap? image = CurrentImage;
        CameraImage.Source = image;
        CameraImage.IsVisible = image is not null;
        NoFrameText.IsVisible = image is null;
        BackToLiveButton.IsVisible = UsingRaw;

        ImageInfoText.Text = _focusPreview is { } raw
            ? Loc.F($"RAW 对焦 · {raw.SourceWidth} × {raw.SourceHeight}") +
                (raw.Regional ? Loc.F($" · 原尺寸局部 {image!.PixelSize.Width} × {image.PixelSize.Height}") : "")
            : image is null ? Loc.T("等待实时取景") : Loc.F($"USB 实时 JPEG · {_liveSize.Width} × {_liveSize.Height}");
        LayoutFrame();
    }

    private (Rect ImageRect, double Scaling) CurrentLayout(PixelSize pixels)
    {
        var view = FrameBorder.Bounds.Size;
        return LumixFocusLayout.Calculate(view, pixels, RenderScaling, ZoomSelect.SelectedIndex,
            UsingRaw ? _rawAnchor : _liveAnchor);
    }

    private void LayoutFrame()
    {
        if (CurrentImage is not { } image || FrameBorder.Bounds.Width <= 0 || FrameBorder.Bounds.Height <= 0) return;
        var (rect, _) = CurrentLayout(image.PixelSize);
        CameraImage.Width = rect.Width;
        CameraImage.Height = rect.Height;
        Canvas.SetLeft(CameraImage, rect.X);
        Canvas.SetTop(CameraImage, rect.Y);
        RenderOptions.SetBitmapInterpolationMode(CameraImage, ZoomSelect.SelectedIndex == 0
            ? BitmapInterpolationMode.MediumQuality : BitmapInterpolationMode.None);
    }

    private void SetAnchor(Point point)
    {
        point = new Point(Math.Clamp(point.X, 0, 1), Math.Clamp(point.Y, 0, 1));
        if (UsingRaw) _rawAnchor = point; else _liveAnchor = point;
    }

    private void OnPanPressed(object? sender, PointerPressedEventArgs e)
    {
        if (CurrentImage is not { } image || !e.GetCurrentPoint(PanSurface).Properties.IsLeftButtonPressed) return;
        var point = e.GetPosition(PanSurface);
        var (area, fitScale) = CurrentLayout(image.PixelSize);
        if (!area.Contains(point)) return;
        if (ZoomSelect.SelectedIndex == 0)
        {
            SetAnchor(LumixFocusLayout.AnchorAt(point, area));
            double screenPixelsPerSourcePixel = fitScale * RenderScaling;
            int zoom = 1;
            while (zoom < ZoomSelect.ItemCount - 1 && (1 << (zoom - 1)) <= screenPixelsPerSourcePixel)
                zoom++;
            ZoomSelect.SelectedIndex = zoom;
            LayoutFrame();
        }
        _lastPointer = point;
        _pan = true;
        e.Pointer.Capture(PanSurface);
        e.Handled = true;
    }

    private void OnPanMoved(object? sender, PointerEventArgs e)
    {
        if (!_pan || !ReferenceEquals(e.Pointer.Captured, PanSurface) || CurrentImage is not { } image) return;
        var point = e.GetPosition(PanSurface);
        var (area, _) = CurrentLayout(image.PixelSize);
        var center = new Point(FrameBorder.Bounds.Width / 2, FrameBorder.Bounds.Height / 2);
        SetAnchor(LumixFocusLayout.AnchorAt(center - (point - _lastPointer), area));
        _lastPointer = point;
        LayoutFrame();
    }

    private void OnPanReleased(object? sender, PointerReleasedEventArgs e)
    {
        _pan = false;
        e.Pointer.Capture(null);
    }

    private async void OnTakePhoto(object? sender, RoutedEventArgs e) => await RequestShotAsync(focus: false);
    private async void OnFocusShot(object? sender, RoutedEventArgs e) => await RequestShotAsync(focus: true);

    private async Task RequestShotAsync(bool focus)
    {
        if (_camera is not { HasExited: false } camera || !CaptureButton.IsEnabled) return;
        _shotInProgress = true;
        UpdateCaptureControls();
        _shotAnchor = _liveAnchor;
        TransferText.Text = focus ? Loc.T("正在拍摄用于核焦的临时 RAW…") : Loc.T("已发送拍摄请求");
        try
        {
            await camera.StandardInput.WriteLineAsync(focus ? "capture-focus" : "capture");
            await camera.StandardInput.FlushAsync();
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            _shotInProgress = false;
            _cameraReady = false;
            UpdateCaptureControls();
            ShowImportStatus(Loc.T("相机会话已结束 · ") + ex.Message);
        }
    }

    private async Task OpenRawFocusAsync(Process camera, string filename)
    {
        if (_previewDirectory is not { } directory || string.IsNullOrEmpty(filename) ||
            Path.GetFileName(filename) != filename || !Path.GetExtension(filename).Equals(".rw2", StringComparison.OrdinalIgnoreCase))
        {
            ShowImportStatus(Loc.T("未找到核焦 RW2"));
            UpdateCaptureControls();
            return;
        }

        _processingRaw = true;
        UpdateCaptureControls();
        TransferText.Text = Loc.T("正在解码原始像素…");
        string file = Path.Combine(directory, filename);
        Point anchor = _shotAnchor;
        bool diagnoseSlide = SlideCaptureMode?.Invoke() == true;
        CancellationToken cancellation = _lifetime.Token;
        try
        {
            var preview = await Task.Run(() => LumixFocusPreview.FromRaw(file, anchor.X, anchor.Y, cancellation, diagnoseSlide), cancellation);
            if (_closed || !ReferenceEquals(camera, _camera))
            {
                preview.Image.Dispose();
                return;
            }
            if (!UsingRaw) _liveZoom = ZoomSelect.SelectedIndex;
            CameraImage.Source = null;
            ReleaseFocusPreview();
            _focusPreview = preview;
            RawExposureText.Text = preview.ExposureText;
            _rawAnchor = preview.Regional ? Center : anchor;
            ZoomSelect.SelectedIndex = 1;
            PresentFrame();
            ShowImportStatus(Loc.F($"核焦试拍 · {filename} · 原始像素"));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!_closed && ReferenceEquals(camera, _camera))
                ShowImportStatus(Loc.T("RAW 核焦解码失败 · ") + ex.Message);
        }
        finally
        {
            _processingRaw = false;
            try { File.Delete(file); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            if (!_closed) UpdateCaptureControls();
        }
    }

    private void ReleaseFocusPreview()
    {
        var previous = _focusPreview;
        _focusPreview = null;
        RawExposureText.Text = "";
        if (previous is null) return;
        BackToLiveButton.IsVisible = false;
        previous.Image.Dispose();
    }

    private void OnBackToLive(object? sender, RoutedEventArgs e)
    {
        CameraImage.Source = null;
        ReleaseFocusPreview();
        ZoomSelect.SelectedIndex = _liveZoom;
        PresentFrame();
    }

    private async void OnQualityChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_camera is not null && !_updatingQuality) await ReconnectAsync();
    }

    private async void OnReconnect(object? sender, RoutedEventArgs e) => await ReconnectAsync();

    private async Task ReconnectAsync()
    {
        if (_closed || _reconnecting || _shotInProgress || _processingRaw) return;
        _reconnecting = true;
        ReconnectButton.IsEnabled = QualitySelect.IsEnabled = false;
        UpdateCaptureControls();
        try
        {
            await StopCameraAsync();
            if (!_closed) Connect();
        }
        finally
        {
            _reconnecting = false;
            UpdateCaptureControls();
        }
    }

    private async void OnCopyDiagnostics(object? sender, RoutedEventArgs e)
    {
        if (Clipboard is not null)
            await Clipboard.SetTextAsync(Loc.T("片光相机诊断 · USB / PTP") + Environment.NewLine +
                $"本窗口 · 就绪 {_readyCount} 次 · RW2 文件名 {_receivedNames.Count} 个 · 同名通知 {_repeats} 次 · 核焦 {_focusCount} 张 · 错误 {_timeoutsOrErrors} 次" +
                Environment.NewLine + string.Join(Environment.NewLine, _events));
    }

    private async void CloseCamera()
    {
        _closed = true;
        _lifetime.Cancel();
        await StopCameraAsync();
        CameraImage.Source = null;
        ReleaseFocusPreview();
        _liveImage?.Dispose();
        _previousLiveImage?.Dispose();
        _lifetime.Dispose();
        if (_previewDirectory is null) return;
        try { Directory.Delete(_previewDirectory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private async Task StopCameraAsync()
    {
        _frames.Stop();
        var camera = _camera;
        _camera = null;
        if (camera is null) return;
        using (camera)
        {
            try
            {
                if (camera.HasExited) return;
                await camera.StandardInput.WriteLineAsync("stop");
                camera.StandardInput.Close();
                await camera.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(9));
            }
            catch (TimeoutException)
            {
                try { camera.Kill(); }
                catch (InvalidOperationException) { }
            }
            catch (IOException) { }
            catch (InvalidOperationException) { }
        }
    }
}
