using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using OpenRevelare.Core;
using OpenRevelare.Gui.ViewModels;

namespace OpenRevelare.Gui.Views;

public partial class LibraryPreviewDialog : Window
{
    private MainViewModel _vm => (MainViewModel)DataContext!;
    private readonly DispatcherTimer _delay = new() { Interval = TimeSpan.FromMilliseconds(125) };
    private double _zoom = 1;
    private Vector _pan;
    private Point? _drag;
    private Rect _image;
    private Bitmap? _outgoing;

    public LibraryPreviewDialog() => InitializeComponent();

    public LibraryPreviewDialog(MainViewModel vm, string title) : this()
    {
        Title = title + "  ·  " + Loc.T("图库预览");
        DataContext = vm;
        Prev.Click += (_,_) => Step(-1);
        Next.Click += (_,_) => Step(1);
        Back.Click += (_,_) => Close(false);
        Develop.Click += (_,_) => Close(true);
        Fit.Click += (_,_) => Reset();
        Actual.Click += (_,_) => ActualPixels(Center);
        Larger.Click += (_,_) => Zoom(_zoom * 1.25, Center);
        Smaller.Click += (_,_) => Zoom(_zoom / 1.25, Center);
        AddHandler(KeyDownEvent, Navigate, RoutingStrategies.Tunnel);
        Thumbnails.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (Thumbnails.Scroll is not { } scroll || Math.Abs(e.Delta.X) >= Math.Abs(e.Delta.Y)) return;
            scroll.Offset = scroll.Offset.WithX(Math.Clamp(scroll.Offset.X - e.Delta.Y * 80,
                0, Math.Max(0, scroll.Extent.Width - scroll.Viewport.Width)));
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        Stage.SizeChanged += (_,_) => ArrangePhoto();
        Stage.PointerWheelChanged += (_,e) =>
        {
            Zoom(_zoom * Math.Pow(1.22, e.Delta.Y), e.GetPosition(Stage));
            e.Handled = true;
        };
        Stage.DoubleTapped += (_,e) =>
        {
            if (_zoom > 1.001) Reset(); else ActualPixels(e.GetPosition(Stage));
        };
        Stage.PointerPressed += (_,e) =>
        {
            if (!e.GetCurrentPoint(Stage).Properties.IsLeftButtonPressed) return;
            _drag = e.GetPosition(Stage);
            e.Pointer.Capture(Stage);
        };
        Stage.PointerMoved += (_,e) =>
        {
            if (_drag is not { } before || _zoom <= 1) return;
            Point point = e.GetPosition(Stage);
            _pan += point - before;
            _drag = point;
            ArrangePhoto();
        };
        Stage.PointerReleased += (_,e) => { _drag = null; e.Pointer.Capture(null); };
        Stage.PointerCaptureLost += (_,_) => _drag = null;
        _delay.Tick += (_,_) =>
        {
            _delay.Stop();
            if (_zoom <= 1 || Photo.Source == null || _image.Width <= 0 || _image.Height <= 0) return;
            var rect = _image.Intersect(new Rect(Stage.Bounds.Size));
            if (rect.Width <= 0 || rect.Height <= 0) return;
            _ = vm.RequestSharpPatchAsync(new RegionRender.Roi(
                (rect.X - _image.X) / _image.Width, (rect.Y - _image.Y) / _image.Height,
                rect.Width / _image.Width, rect.Height / _image.Height));
        };
        Opened += (_,_) => { vm.PropertyChanged += Changed; Reset(); };
        Closed += (_,_) =>
        {
            vm.PropertyChanged -= Changed;
            _delay.Stop();
            Photo.Source = Detail.Source = null;
            vm.ClearSharpPatch();
        };
    }

    private void Navigate(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None) return;
        switch (e.Key)
        {
            case Key.Left: Step(-1); break;
            case Key.Right: Step(1); break;
            case Key.Escape: Close(false); break;
            case Key.D: Close(true); break;
            case Key.D0: Reset(); break;
            case Key.D1: ActualPixels(Center); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Step(int delta)
    {
        int index = Thumbnails.SelectedIndex + delta;
        if (index >= 0 && index < _vm.Frames.Count) Thumbnails.SelectedIndex = index;
    }

    private void Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.CurrentFrame))
        {
            _outgoing = _vm.PreviewImage;
            Reset();
        }
        else if (e.PropertyName == nameof(MainViewModel.PreviewImage)) ArrangePhoto();
        else if (e.PropertyName == nameof(MainViewModel.Patch)) PlaceDetail();
        else if (e.PropertyName is nameof(MainViewModel.StatusText) or nameof(MainViewModel.IsBusy)
            && Photo.Source == null) Notice.Text = _vm.StatusText;
    }

    private Point Center => new(Stage.Bounds.Width / 2, Stage.Bounds.Height / 2);
    private double SourceWidth => (_vm.CropFrameSize?.W ?? 0) * (_vm.CurrentCrop?.W ?? 1);

    private void Reset()
    {
        _zoom = 1;
        _pan = default;
        _drag = null;
        _vm.ClearSharpPatch();
        int index = _vm.CurrentFrame is { } f ? _vm.Frames.IndexOf(f) : -1;
        Prev.IsEnabled = index > 0;
        Next.IsEnabled = index >= 0 && index + 1 < _vm.Frames.Count;
        if (index >= 0) Thumbnails.ScrollIntoView(index);
        ArrangePhoto();
    }

    private void ActualPixels(Point anchor)
    {
        if (_image.Width > 0 && SourceWidth > 0)
            Zoom(_zoom * SourceWidth / (_image.Width * RenderScaling), anchor);
    }

    private void Zoom(double zoom, Point anchor)
    {
        if (Photo.Source == null) return;
        zoom = Math.Clamp(zoom, 1, 256);
        Vector offset = anchor - Center;
        _pan = offset + (_pan - offset) * (zoom / _zoom);
        _zoom = zoom;
        ArrangePhoto();
    }

    private void ArrangePhoto()
    {
        _delay.Stop();
        if (_vm.PreviewImage is not { } bitmap || ReferenceEquals(bitmap, _outgoing))
        {
            Photo.Source = Detail.Source = null;
            Notice.Text = _vm.StatusText;
            Ratio.Text = "";
            return;
        }
        _outgoing = null;
        Notice.Text = "";
        Photo.Source = bitmap;
        var size = Stage.Bounds.Size;
        if (size.Width <= 0 || size.Height <= 0) return;
        double scale = Math.Min(size.Width / bitmap.PixelSize.Width, size.Height / bitmap.PixelSize.Height) * _zoom;
        double width = bitmap.PixelSize.Width * scale, height = bitmap.PixelSize.Height * scale;
        double dx = Math.Max(0, (width - size.Width) / 2), dy = Math.Max(0, (height - size.Height) / 2);
        _pan = new Vector(Math.Clamp(_pan.X,-dx,dx), Math.Clamp(_pan.Y,-dy,dy));
        _image = new Rect((size.Width-width)/2 + _pan.X, (size.Height-height)/2 + _pan.Y, width, height);
        Photo.Width = width; Photo.Height = height;
        Canvas.SetLeft(Photo, _image.X); Canvas.SetTop(Photo, _image.Y);
        PlaceDetail();
        if (_zoom > 1) _delay.Start();
    }

    private void PlaceDetail()
    {
        Detail.Source = null;
        if (Photo.Source == null) return;
        Ratio.Text = $"{100 * _image.Width * RenderScaling / Math.Max(1,SourceWidth):F0}%";
        if (_zoom <= 1 || _vm.Patch is not { } patch) return;
        Detail.Source = patch.Image;
        Detail.Width = _image.Width * patch.W;
        Detail.Height = _image.Height * patch.H;
        Canvas.SetLeft(Detail, _image.X + patch.X * _image.Width);
        Canvas.SetTop(Detail, _image.Y + patch.Y * _image.Height);
        Ratio.Text = MainViewModel.DetailCaption(patch.Factor, false, false) + "  " + Ratio.Text;
    }
}
