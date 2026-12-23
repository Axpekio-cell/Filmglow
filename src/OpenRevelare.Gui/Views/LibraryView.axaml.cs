using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Media;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using OpenRevelare.Gui.Services;
using OpenRevelare.Gui.Controls;
using OpenRevelare.Gui.ViewModels;

namespace OpenRevelare.Gui.Views;

/// <summary>
/// The roll wall. Card interactions only — every consequence (opening a roll, switching back to
/// 修片) is raised as <see cref="OpenRequested"/> and carried out by the window, which is the one
/// that owns both modules.
/// </summary>
public partial class LibraryView : UserControl
{
    public static readonly StyledProperty<double> RollCardWidthProperty =
        AvaloniaProperty.Register<LibraryView, double>(nameof(RollCardWidth), 268);

    public double RollCardWidth
    {
        get => GetValue(RollCardWidthProperty);
        set => SetValue(RollCardWidthProperty, value);
    }

    public LibraryView()
    {
        InitializeComponent();
        RollWallScroll.ScrollChanged += (_, e) => { if (e.OffsetDelta != default) HideSheet(); };
        Proof.DataContextChanged += (_, _) => UpdateProofLayout();
        BrowseToggle.IsCheckedChanged += (_, _) => UpdateProofLayout();
        AttachedToVisualTree += (_, _) => { Loc.Changed += OnLanguageChanged; UpdateProofLayout(); };
        DetachedFromVisualTree += (_, _) => { Loc.Changed -= OnLanguageChanged; HideSheet(); SetProof(null); };
        PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty) { HideSheet(); UpdateProofLayout(); } };
        SizeChanged += (_, _) => { HideSheet(); UpdateProofLayout(); };
        RollWallScroll.SizeChanged += (_, _) => UpdateCardWidth();
    }

    private void UpdateCardWidth()
    {
        // Reserve the scrollbar and padding so the last card never spills out of its row.
        double available = Math.Max(0, RollWallScroll.Bounds.Width - 32);
        int columns = Math.Max(1, (int)(available / 238));
        RollCardWidth = ProofPane.IsVisible ? 304 : Math.Clamp(Math.Floor(available / columns) - 10, 228, 268);
    }

    private void UpdateProofLayout()
    {
        bool wide = Bounds.Width >= 990;
        BrowseToggle.IsVisible = wide;
        bool browse = IsVisible && wide && BrowseToggle.IsChecked == true && Proof.DataContext is RollCard;
        Browser.Classes.Set("browse", browse);
        Sidebar.Width = browse ? 346 : 258;
        RollWallScroll.Width = browse ? Sidebar.Width : double.NaN;
        Grid.SetRowSpan(Sidebar, browse ? 1 : 2);
        Facets.IsVisible = !browse;
        Grid.SetColumn(RollWallScroll, browse ? 0 : 1);
        Grid.SetRow(RollWallScroll, browse ? 1 : 0);
        Grid.SetRowSpan(RollWallScroll, browse ? 1 : 2);

        ProofPane.IsVisible = browse;
        UpdateCardWidth();
        SetProof(browse ? Proof.DataContext as RollCard : null);
    }

    private RollCard? _selectedCard;
    private int _proofGeneration;

    private void SetProof(RollCard? card)
    {
        if (_selectedCard == card) return;
        if (_selectedCard != null) _selectedCard.PropertyChanged -= CoverChanged;
        _selectedCard = card;
        if (card != null) card.PropertyChanged += CoverChanged;
        RefreshProof();
    }

    private void CoverChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RollCard.Cover)) RefreshProof();
    }

    // Read only the selected sheet. A late decode cannot replace a newer selection.
    private async void RefreshProof()
    {
        int generation = ++_proofGeneration;
        var old = ProofSheet.Source;
        FramesGrid.Update(null, [], []);
        ToggleProof(null, null);
        ProofSheet.Source = null;
        old?.Dispose();
        if (_selectedCard is not { Roll: { } roll, Cover: not null }) return;
        try
        {
            await Task.Delay(85);
            if (generation != _proofGeneration) return;
            string path = SheetStore.PathFor(roll.Id);
            var (image, rects, labels) = await Task.Run(() =>
            {
                using var stream = File.OpenRead(path);
                var bitmap = new Bitmap(stream);
                Rect[] cells = [];
                string[] files = [];
                try
                {
                    cells = IndexFrames.Read(bitmap, roll.FrameCount);
                    if (cells.Length != 0 && File.Exists(roll.ProjectPath))
                        files = Core.Project.Load(roll.ProjectPath).Frames
                            .Select(f => Path.GetFileName(f.SourcePath)).ToArray();
                }
                catch (Exception ex) { Debug.WriteLine($"Using original index: {ex.Message}"); }
                return (bitmap, cells, files);
            });
            if (generation == _proofGeneration)
            {
                ProofSheet.Source = image;
                FramesGrid.Update(image, rects, labels);
                FrameScroll.ScrollToHome();
                ToggleProof(null, null);
            }
            else image.Dispose();
        }
        catch (Exception ex) { Debug.WriteLine($"Sheet preview unavailable: {ex.Message}"); }
    }

    private void ToggleProof(object? sender, RoutedEventArgs? e)
    {
        ShowPaper.IsVisible = FramesGrid.HasFrames;
        FrameScroll.IsVisible = FramesGrid.HasFrames && ShowPaper.IsChecked != true;
        ProofSheet.IsVisible = !FrameScroll.IsVisible;
    }

    /// <summary>The user picked a roll to edit.</summary>
    public event Func<RollCard, int, Task>? OpenRequested;
    public event Func<RollCard, Task>? PreviewRequested;

    /// <summary>The user clicked the leading 「+ 新建卷」 tile.</summary>
    public event Func<Task>? NewRollRequested;

    private LibraryViewModel? Vm => DataContext as LibraryViewModel;

    private void OnClearFiltersClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        => Vm?.ClearFilters();

    private void OnSortDirectionClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        => Vm?.ToggleSortDirection();

    /// <summary>The card a menu item or gesture came from — every handler needs it, and the
    /// context menu's DataContext is the card itself.</summary>
    private static RollCard? CardOf(object? sender) => sender switch
    {
        Control c when c.DataContext is RollCard card => card,
        _ => null,
    };

    private async void OnNewTileTapped(object? sender, TappedEventArgs e)
    {
        if (NewRollRequested is { } handler) await handler();
    }

    private async void OnNewRollClick(object? sender, RoutedEventArgs e)
    {
        if (NewRollRequested is { } handler) await handler();
    }

    private Border? _hoverCard;
    private CancellationTokenSource? _hoverDelay;

    private int _animation;
    private readonly Stopwatch _elapsed = new();
    private readonly MatrixTransform _lift = new();
    private Vector _origin;
    private double _startScale;
    private double _progress;
    private double _from;
    private bool _closing;

    private void ShowSheet(Border card, Bitmap bitmap)
    {
        var size = Bounds.Size;
        const double frame = 36, caption = 54;
        var px = bitmap.PixelSize;
        double scale = Math.Min(Math.Min(size.Width * .72, 980) / px.Width,
            Math.Min(size.Height * .78 - caption, 730) / px.Height);
        SheetLoupe.Width = Math.Max(260, px.Width * scale + frame);
        SheetLoupe.Height = Math.Max(150, px.Height * scale + frame + caption);
        var center = new Point(size.Width / 2, size.Height / 2);
        _origin = (card.TranslatePoint(new Rect(card.Bounds.Size).Center, this) ?? center) - center;
        _startScale = Math.Clamp(card.Bounds.Width / SheetLoupe.Width, .28, .68);
        SheetLoupe.RenderTransform = _lift;
        _from = _progress = 0;
        _closing = false;
        SheetLoupe.IsVisible = true;
        _ = AnimateSheetAsync();
    }

    // A new transition or a detached card invalidates any outstanding continuation.
    private async Task AnimateSheetAsync()
    {
        int id = ++_animation;
        _elapsed.Restart();
        while (id == _animation)
        {
            double t = Math.Min(1, _elapsed.Elapsed.TotalMilliseconds / (_closing ? 185 : 340));
            _progress = _closing ? _from * (1 - t * t * (3 - 2 * t)) : 1 - Math.Pow(1 - t, 3);
            double zoom = _startScale + (1 - _startScale) * _progress;
            var offset = _origin * (1 - _progress);
            _lift.Matrix = Matrix.CreateScale(zoom, zoom) * Matrix.CreateTranslation(offset.X, offset.Y);
            SheetLoupe.Opacity = _progress;
            SheetShade.Opacity = .42 * _progress;
            if (t >= 1)
            {
                if (_closing) ReleaseSheet();
                return;
            }
            await Task.Delay(16);
        }
    }

    private void ReleaseSheet()
    {
        _animation++;
        _closing = false;
        SheetShade.Opacity = 0;
        SheetLoupe.IsVisible = false;
        var old = LargeSheet.Source;
        LargeSheet.Source = null;
        LargeSheet.Notes = null;
        old?.Dispose();
    }

    internal bool HideSheet(bool fade = false)
    {
        bool shown = SheetLoupe.IsVisible;
        _hoverCard = null;
        _hoverDelay?.Cancel();
        _hoverDelay = null;
        if (fade && shown)
        {
            if (!_closing)
            {
                _closing = true;
                _from = _progress;
                _ = AnimateSheetAsync();
            }
            return true;
        }
        ReleaseSheet();
        return shown;
    }

    private void OnCardExited(object? sender, PointerEventArgs e)
    {
        if (ReferenceEquals(sender, _hoverCard)) HideSheet(fade: true);
    }

    private void OnLanguageChanged()
    {
        ProofSheet.InvalidateVisual();
        if (_hoverCard?.DataContext is not RollCard { Roll: { } roll }) return;
        SheetCount.Text = Loc.F($"{roll.FrameCount} 帧");
        LargeSheet.InvalidateVisual();
    }

    private async void OnCardEntered(object? sender, PointerEventArgs e)
    {
        HideSheet(fade: true);
        if (sender is not Border { DataContext: RollCard { Roll: { } roll } card } tile ||
            e.Pointer.Type != PointerType.Mouse || e.GetCurrentPoint(tile).Properties.IsLeftButtonPressed)
            return;
        _hoverCard = tile;
        using var delay = new CancellationTokenSource();
        _hoverDelay = delay;
        Bitmap? image = null;
        try
        {
            await Task.Delay(1000, delay.Token);
            // One stored JPEG, not the card thumbnail and never the raw negatives.
            string path = SheetStore.PathFor(roll.Id);
            image = await Task.Run(() =>
            {
                using var stream = File.OpenRead(path);
                return new Bitmap(stream);
            }, delay.Token);
            if (delay.IsCancellationRequested || !tile.IsEffectivelyVisible ||
                !tile.IsPointerOver || tile.DataContext != card || tile.ContextMenu?.IsOpen == true) return;
            SheetTitle.Text = string.Join("   ·   ", new[] { card.Title, card.Subtitle }
                .Where(s => !string.IsNullOrWhiteSpace(s)));
            SheetCount.Text = Loc.F($"{roll.FrameCount} 帧");
            LargeSheet.Notes = card.SheetNotes;
            LargeSheet.Source = image;
            ShowSheet(tile, image);
            image = null;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Debug.WriteLine($"Gallery sheet unavailable: {ex.Message}"); }
        finally
        {
            image?.Dispose();
            if (_hoverDelay == delay) _hoverDelay = null;
        }
    }

    private void OnCardPressed(object? sender, PointerPressedEventArgs e)
    {
        HideSheet();
        if (CardOf(sender) is { } card && Vm is { } vm) vm.Selected = card;
    }

    private async void OnCardDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (CardOf(sender) is not { } card) return;
        int index = -1;
        if (FrameScroll.IsVisible && sender is Panel)
        {
            index = FramesGrid.FrameAt(e.GetPosition(FramesGrid));
            if (index < 0) return;
        }
        await Open(card, index: index);
    }

    private async void OnPreviewClick(object? sender, RoutedEventArgs e)
    {
        if (CardOf(sender) is { } card) await Open(card, preview: true);
    }

    private async void OnOpenClick(object? sender, RoutedEventArgs e)
    {
        if (CardOf(sender) is { } card) await Open(card);
    }

    private async Task Open(RollCard card, bool preview = false, int index = -1)
    {
        if (card.Roll is not { } roll) return;
        if (card.Missing)
        {
            await new InfoDialog(Loc.T("卷不可用"),
                    Loc.F($"找不到工程文件：\n{roll.ProjectPath}\n\n如果只是移动了位置，可以用「文件 → 打开工程…」重新指向它。"))
                .ShowDialog(Root());
            return;
        }
        if (preview)
        {
            if (PreviewRequested is { } handler) await handler(card);
        }
        else if (OpenRequested is { } open) await open(card, index);
    }

    private async void OnRenameClick(object? sender, RoutedEventArgs e)
    {
        if (CardOf(sender) is not { } card || Vm is not { } vm) return;
        string? name = await new PromptDialog(Loc.T("重命名卷"), Loc.T("卷名"), card.Title).ShowDialog<string?>(Root());
        if (name is null) return;
        if (vm.Rename(card, name) is { } error)
            await new InfoDialog(Loc.T("重命名失败"), error).ShowDialog(Root());
    }

    private async void OnInfoClick(object? sender, RoutedEventArgs e)
    {
        if (CardOf(sender) is not { } card || Vm is not { } vm) return;
        if (vm.LoadNotes(card) is not { } current)
        {
            await new InfoDialog(Loc.T("读不到卷信息"), Loc.T("无法读取该卷的工程文件。")).ShowDialog(Root());
            return;
        }
        var edited = await new RollInfoDialog(card.Title, current)
            .ShowDialog<OpenRevelare.Gui.Models.RollNotes?>(Root());
        if (edited is null) return;
        if (vm.SaveNotes(card, edited) is { } error)
            await new InfoDialog(Loc.T("保存失败"), error).ShowDialog(Root());
    }

    /// <summary>
    /// Save this roll's stored cover sheet somewhere. Deliberately a COPY of the cover rather than
    /// a fresh render: the cover is already the full 2048-px sheet with its info bar, and
    /// re-rendering from the wall would mean decoding the entire roll for a menu click. Use
    /// 文件 → 导出印样 with the roll open when a from-scratch export is wanted.
    /// </summary>
    private async void OnExportSheetClick(object? sender, RoutedEventArgs e)
    {
        if (CardOf(sender) is not { } card || card.Roll is not { } roll) return;
        string source = SheetStore.PathFor(roll.Id);
        if (!File.Exists(source))
        {
            await new InfoDialog(Loc.T("还没有印样"),
                    Loc.T("这一卷还没有生成过印样封面。打开它一次，封面会自动生成。")).ShowDialog(Root());
            return;
        }
        var file = await Root().StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Loc.T("保存封面印样副本"),
            DefaultExtension = "jpg",
            SuggestedFileName = card.Title,
            FileTypeChoices = new[] { new FilePickerFileType("JPEG") { Patterns = new[] { "*.jpg", "*.jpeg" } } },
        });
        if (file?.TryGetLocalPath() is not { } target) return;
        try
        {
            var notes = card.SheetNotes ?? Vm?.LoadNotes(card);
            using var cached = new Bitmap(source);
            using var localized = SheetInfoBar.LocalizedCover(cached, notes, SheetTheme.For(Settings.Current.SheetStyle));
            var pixels = SheetComposer.ToBuffer(localized);
            await Task.Run(() => OpenRevelare.Core.JpegIO.ExportJpeg(pixels, target, 95));
        }
        catch (Exception ex) { await new InfoDialog(Loc.T("导出失败"), ex.Message).ShowDialog(Root()); }
    }

    /// <summary>Point a moved roll at its project file's new location. Keeps the entry (and so
    /// its cover and its place in the wall) — this is a correction, not a re-import.</summary>
    private async void OnRelocateClick(object? sender, RoutedEventArgs e)
    {
        if (CardOf(sender) is not { } card || card.Roll is not { } roll || Vm is not { } vm) return;
        var files = await Root().StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Loc.F($"「{roll.Title}」的工程文件现在在哪"),
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType(Loc.T("OpenRevelare 工程 (.ncproj)")) { Patterns = new[] { "*.ncproj" } },
            },
        });
        if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;

        Catalog.Relocate(roll, path);
        card.RefreshText();
        await vm.RefreshCoverAsync(card);
    }

    /// <summary>
    /// Show the roll's project file in the system file manager.
    ///
    /// Arguments go through <see cref="ProcessStartInfo.ArgumentList"/> rather than the single
    /// <c>Arguments</c> string on the two Unix platforms, so the path is handed over as one argv
    /// entry and is never re-parsed.
    ///
    /// Quoting it into a string works for ordinary paths — .NET's splitter does strip the outer
    /// quotes, spaces and CJK included — but it is the Windows command-line grammar, and two
    /// characters that are perfectly legal in a macOS or Linux filename do not survive it
    /// (measured, not assumed): a <c>"</c> in the path is eaten outright, and a trailing
    /// <c>\</c> escapes the closing quote and turns into one. Either way the file manager is
    /// asked to reveal a path that does not exist, and the failure is silent.
    ///
    /// Windows is the exception and keeps the raw string: explorer.exe does not take a normal
    /// argv, it wants the literal <c>/select,"C:\path"</c> with the comma and quotes intact.
    /// </summary>
    private void OnRevealClick(object? sender, RoutedEventArgs e)
    {
        if (CardOf(sender) is not { } card || card.Roll is not { } roll) return;
        try
        {
            // /select, puts the project file itself in view rather than just opening the folder.
            if (OperatingSystem.IsWindows())
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{roll.ProjectPath}\""));
            else if (OperatingSystem.IsMacOS())
                Process.Start(new ProcessStartInfo("open")
                { ArgumentList = { "-R", roll.ProjectPath } });
            else if (System.IO.Path.GetDirectoryName(roll.ProjectPath) is { } dir)
                Process.Start(new ProcessStartInfo("xdg-open") { ArgumentList = { dir } });
        }
        // Still no dialog — a machine without a file manager is not an error worth interrupting
        // anyone for. But swallowing it without a trace is how this stayed "clicking does
        // nothing" for whoever had to report it, so leave something a log can show.
        catch (Exception ex)
        {
            Debug.WriteLine($"[reveal] {roll.ProjectPath}: {ex.Message}");
        }
    }

    private async void OnForgetClick(object? sender, RoutedEventArgs e)
    {
        if (CardOf(sender) is not { } card || Vm is not { } vm) return;
        if (!await Confirm(Loc.T("从目录移除"),
                Loc.F($"「{card.Title}」将从目录中移除。\n\n工程文件与照片都不会被删除——重新用「打开工程…」指向它即可回到目录。")))
            return;
        vm.Remove(card, deleteProject: false);
    }

    private async void OnDeleteClick(object? sender, RoutedEventArgs e)
    {
        if (CardOf(sender) is not { } card || card.Roll is not { } roll || Vm is not { } vm) return;
        if (!await Confirm(Loc.T("删除工程文件"),
                Loc.F($"将删除「{card.Title}」的工程文件：\n{roll.ProjectPath}\n\n这一卷的全部调整都会丢失，且无法撤销。照片本身不会被删除。")))
            return;
        vm.Remove(card, deleteProject: true);
    }

    /// <summary>Two-button confirmation. Destructive actions here delete an edit, so neither is
    /// allowed to happen on a single click.</summary>
    private async Task<bool> Confirm(string title, string body)
    {
        bool ok = false;
        await new InfoDialog(title, body).WithAction(Loc.T("继续"), Loc.T("取消"), () => ok = true).ShowDialog(Root());
        return ok;
    }

    private Window Root() => (Window)TopLevel.GetTopLevel(this)!;
}
