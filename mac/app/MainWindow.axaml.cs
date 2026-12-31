using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using StickerBench.Labels;
using StickerBench.Printer;

namespace StickerBench;

public partial class MainWindow : Window
{
    private static readonly FilePickerFileType LabelFiles = new("Labels") { Patterns = ["*.label"], AppleUniformTypeIdentifiers = ["io.github.brotot.stickerbench.label"] };
    private static readonly FilePickerFileType Pictures = new("Pictures") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.gif", "*.tif", "*.tiff", "*.heic", "*.webp"], AppleUniformTypeIdentifiers = ["public.image"] };
    private readonly Updates _updates = new();
    private IReadOnlyList<LabelSize> Sizes = [];

    private readonly AppSettings _settings;
    private readonly bool _testing;
    private readonly ObservableCollection<string> _fonts;
    private readonly DispatcherTimer _undoTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly DispatcherTimer _refreshTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly DispatcherTimer _powerTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly Stack<string> _undo = new(), _redo = new();
    private LabelDocument _doc = new();
    private string _snapshot = "", _savedAs = "";
    private string? _path;
    private NiimbotClient? _printer;
    private string? _seenRoll;
    private LabelSize? _rollSize;
    private bool _busy, _loading, _redrawQueued, _customSize, _closing;
    private int _asking;

    // Tests put a simulated printer here.
    internal Func<Task<List<FoundPrinter>>> Scan = () => PrinterFinder.ScanAsync(TimeSpan.FromSeconds(10));
    internal Func<FoundPrinter, Task<ITransport>> Open = async p => await BleTransport.OpenAsync(p.Id);

    public MainWindow() : this(null) { }

    /// <param name="test">Settings for a test, which are never saved.</param>
    internal MainWindow(AppSettings? test)
    {
        (_settings, _testing) = (test ?? AppSettings.Load(), test is not null);
        InitializeComponent();
        _loading = true;
        FontBox.ItemsSource = _fonts = new(LabelRenderer.Fonts);
        AlignBox.ItemsSource = Enum.GetValues<HorizontalAlign>();
        ShowModel();
        _loading = false;
        VersionButton.Content = $"Version {Changelog.Version}";

        Canvas.SelectionChanged += ShowSelection;
        Canvas.EditRequested += () => { if (ValuePanel.IsEffectivelyVisible) { ValueBox.Focus(); ValueBox.SelectAll(); } };
        FitBox.IsCheckedChanged += (_, _) => FontSizePanel.IsVisible = FitBox.IsChecked != true;
        RowList.AddHandler(KeyDownEvent, OnRowKey, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, OnDeleteKey, RoutingStrategies.Tunnel);
        AddHandler(DragDrop.DropEvent, OnDrop);
        _undoTimer.Tick += (_, _) => CommitUndo();
        _refreshTimer.Tick += async (_, _) => await RefreshPrinterAsync();
        _powerTimer.Tick += async (_, _) => await RefreshPowerAsync();

        LabelDocument doc;
        try { doc = _settings.LastLabel is { } json ? LabelDocument.FromJson(json) : LabelDocument.Starter(); }
        catch (InvalidDataException) { doc = LabelDocument.Starter(); }
        Load(doc, null);

        NativeMenu.SetMenu(this, BuildMenu());
        Activated += async (_, _) => { if (!_busy) await LoadDataAsync(); }; // picks up edits made in Excel
        Opened += async (_, _) =>
        {
            if (_testing) return;
            _ = CheckAppAsync();
            // macOS asks about Bluetooth the first time, which should follow a press of Connect or Print.
            if (Native.sb_permission() == 3) await ConnectAsync(quiet: true);
        };
    }

    private PrinterModel Model => _printer?.State?.Model ?? PrinterModel.Find(_settings.ModelId, _settings.Protocol) ?? PrinterModel.D11;

    /// <summary>The menu bar, which also holds the keyboard shortcuts.</summary>
    private NativeMenu BuildMenu()
    {
        NativeMenuItem Item(string text, string? keys, Action action)
        {
            var item = new NativeMenuItem(text) { Gesture = keys is null ? null : KeyGesture.Parse(keys) };
            item.Click += (_, _) => { if (_asking == 0) action(); }; // the menu bar still works while a question is open
            return item;
        }
        NativeMenuItem Menu(string text, params NativeMenuItemBase[] items)
        {
            var menu = new NativeMenu();
            foreach (var i in items) menu.Add(i);
            return new(text) { Menu = menu };
        }
        return
        [
            Menu("File", Item("New Label", "Cmd+N", () => OnNew(this, new())), Item("Open…", "Cmd+O", () => OnOpen(this, new())), new NativeMenuItemSeparator(),
                Item("Save", "Cmd+S", () => OnSave(this, new())), new NativeMenuItemSeparator(),
                Item("Print", "Cmd+P", () => { if (!_batch) OnPrint(this, new()); })),
            Menu("Edit", Item("Undo", "Cmd+Z", () => { if (Typing is { } t) t.Undo(); else Undo(); }), Item("Redo", "Cmd+Shift+Z", () => { if (Typing is { } t) t.Redo(); else Redo(); }),
                new NativeMenuItemSeparator(), Item("Duplicate Item", "Cmd+D", () => OnDuplicate(this, new())), Item("Delete Item", null, () => OnDelete(this, new()))),
            Menu("Add", Item("Text", null, () => OnAddText(this, new())), Item("QR Code", null, () => OnAddQr(this, new())), Item("Barcode", null, () => OnAddBarcode(this, new())),
                Item("Picture…", null, () => OnAddImage(this, new()))),
            Menu("Align", Item("Left", "Cmd+L", () => Align(HorizontalAlign.Left)), Item("Center", "Cmd+E", () => Align(HorizontalAlign.Center)), Item("Right", "Cmd+R", () => Align(HorizontalAlign.Right)),
                new NativeMenuItemSeparator(), Item("Top", null, () => Align(VerticalAlign.Top)), Item("Middle", null, () => Align(VerticalAlign.Middle)), Item("Bottom", null, () => Align(VerticalAlign.Bottom))),
        ];
    }

    /// <summary>The text box being typed in, which keeps its own undo and delete.</summary>
    private TextBox? Typing => FocusManager?.GetFocusedElement() as TextBox;

    private void OnDeleteKey(object? s, KeyEventArgs e)
    {
        if (Typing is not null || e.Key is not (Key.Delete or Key.Back) || Canvas.Selected is null) return;
        OnDelete(this, new());
        e.Handled = true;
    }

    private async Task<T> Asking<T>(Task<T> question)
    {
        _asking++;
        try { return await question; }
        finally { _asking--; }
    }

    private Task<string?> Ask(string message, params string[] buttons) => Asking(Dialog.Show(this, message, buttons));

    private async Task<string?> PickFileAsync(string title, params FilePickerFileType[] types)
    {
        var files = await Asking(StorageProvider.OpenFilePickerAsync(new() { Title = title, FileTypeFilter = types }));
        return files.Count == 0 ? null : files[0].TryGetLocalPath();
    }

    private void SaveSettings() { if (!_testing) _settings.Save(); }

    // ---- Document

    private void Load(LabelDocument doc, string? path)
    {
        Attach(doc);
        _path = path;
        _undo.Clear();
        _redo.Clear();
        _snapshot = _savedAs = doc.ToJson();
        UpdateTitle();
    }

    private void Attach(LabelDocument doc)
    {
        Canvas.Selected = null;
        _customSize = false;
        _doc.PropertyChanged -= OnDocChanged;
        _doc.Elements.CollectionChanged -= OnElements;
        foreach (var e in _doc.Elements) e.PropertyChanged -= OnElementChanged;
        _doc = doc;
        doc.PropertyChanged += OnDocChanged;
        doc.Elements.CollectionChanged += OnElements;
        foreach (var e in doc.Elements) e.PropertyChanged += OnElementChanged;
        ShowSize();
        Redraw();
        ShowSelection();
        ShowFonts();
        _ = LoadDataAsync();
    }

    private void OnElements(object? s, NotifyCollectionChangedEventArgs e)
    {
        foreach (LabelElement x in e.OldItems ?? Array.Empty<LabelElement>()) x.PropertyChanged -= OnElementChanged;
        foreach (LabelElement x in e.NewItems ?? Array.Empty<LabelElement>()) x.PropertyChanged += OnElementChanged;
        Changed();
    }

    private void OnDocChanged(object? s, PropertyChangedEventArgs e) { ShowSize(); Changed(); }
    private void OnElementChanged(object? s, PropertyChangedEventArgs e) => Changed();

    private void Changed()
    {
        _undoTimer.Stop();
        _undoTimer.Start();
        if (_redrawQueued) return;
        _redrawQueued = true; // one redraw covers a burst of changes
        Dispatcher.UIThread.Post(() => { _redrawQueued = false; Redraw(); }, DispatcherPriority.Render);
    }

    private void Redraw()
    {
        Canvas.Show(_doc, Model, PreviewRow);
        ShowPrintButton();
        ProblemText.Text = Canvas.SelectedProblem ?? "";
        ProblemText.IsVisible = ProblemText.Text.Length > 0;
        ShowFontNote();
        EdgeNote.IsVisible = _doc.Across > Model.HeadMm + 1;
        EdgeNote.Text = $"The printer covers the middle {Model.HeadMm:0} mm. The shaded edges won't print.";
    }

    private void CommitUndo()
    {
        _undoTimer.Stop();
        var now = _doc.ToJson();
        if (now == _snapshot) return;
        _undo.Push(_snapshot);
        _redo.Clear();
        _snapshot = now;
        UpdateTitle();
    }

    private void Undo() { CommitUndo(); Step(_undo, _redo); }
    private void Redo() { CommitUndo(); Step(_redo, _undo); }

    private void Step(Stack<string> from, Stack<string> to)
    {
        if (!from.TryPop(out var json)) return;
        to.Push(_snapshot);
        _snapshot = json;
        Attach(LabelDocument.FromJson(json));
        UpdateTitle();
    }

    private void UpdateTitle() =>
        Title = $"{(_path is null ? "Untitled label" : Path.GetFileNameWithoutExtension(_path))}{(_snapshot != _savedAs ? " (unsaved)" : "")} - Sticker Bench";

    /// <summary>Returns false when the user wants to stay with the current label.</summary>
    private async Task<bool> OfferToSaveAsync()
    {
        CommitUndo();
        if (_snapshot == _savedAs) return true;
        return await Ask("Save changes to this label?", "Save", "Cancel", "Don't Save") switch
        {
            "Save" => await SaveAsync(),
            "Don't Save" => true,
            _ => false,
        };
    }

    private async void OnNew(object? s, RoutedEventArgs e)
    {
        if (!await OfferToSaveAsync()) return;
        var doc = LabelDocument.Starter();
        doc.Resize(_rollSize ?? _doc.Size);
        var t = doc.Elements[0];
        (t.X, t.Y, t.Width, t.Height) = (Math.Round(doc.Place.X, 2), Math.Round(doc.Place.Y, 2), Math.Round(doc.Place.Width, 2), Math.Round(doc.Place.Height, 2));
        Load(doc, null);
        Canvas.Selected = t;
        SelectContents();
    }

    private async void OnOpen(object? s, RoutedEventArgs e)
    {
        if (await OfferToSaveAsync() && await PickFileAsync("Open a label", LabelFiles) is { } path) OpenFile(path);
    }

    internal async void OpenFromFinder(string path)
    {
        if (!path.EndsWith(".label", StringComparison.OrdinalIgnoreCase)) return;
        if (_asking == 0 && await OfferToSaveAsync()) OpenFile(path);
    }

    private void OpenFile(string path)
    {
        try { Load(LabelDocument.FromJson(File.ReadAllText(path)), path); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { Say(e.Message, true); }
    }

    private async void OnSave(object? s, RoutedEventArgs e) => await SaveAsync();

    private async Task<bool> SaveAsync()
    {
        CommitUndo();
        var path = _path;
        if (path is null)
        {
            var file = await Asking(StorageProvider.SaveFilePickerAsync(new() { Title = "Save label", SuggestedFileName = SuggestedName(), DefaultExtension = "label", FileTypeChoices = [LabelFiles] }));
            path = file?.TryGetLocalPath();
            if (path is null) return false;
            CommitUndo();
        }
        try { File.WriteAllText(path, _snapshot); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Say(e.Message, true); return false; }
        _path = path;
        _savedAs = _snapshot;
        UpdateTitle();
        Say($"Saved {Path.GetFileName(path)}.");
        return true;
    }

    private string SuggestedName()
    {
        var text = _doc.Elements.FirstOrDefault(x => x.Kind == ElementKind.Text)?.Text ?? "Label";
        var name = string.Concat(text.Split([.. Path.GetInvalidFileNameChars(), ':', '\r', '\n'])).Trim();
        return name.Length == 0 ? "Label" : name[..Math.Min(40, name.Length)];
    }

    /// <summary>Lists fonts the label uses even if this Mac doesn't have them, so they're kept for Windows.</summary>
    private void ShowFonts()
    {
        foreach (var font in _doc.Elements.Select(e => e.Font).Distinct())
            if (!_fonts.Contains(font)) _fonts.Insert(0, font);
    }

    private void ShowFontNote()
    {
        var font = Canvas.Selected?.Font;
        FontNote.IsVisible = font is not null && LabelRenderer.FontFor(font) != font && !LabelRenderer.Fonts.Contains(font, StringComparer.OrdinalIgnoreCase);
        FontNote.Text = $"This Mac doesn't have {font}, so {LabelRenderer.FontFor(font ?? "")} is used here.";
    }

    // ---- Label size

    private void ShowSize()
    {
        _loading = true;
        var i = Sizes.ToList().IndexOf(_doc.Size);
        SizeBox.SelectedIndex = i < 0 || _customSize ? Sizes.Count : i;
        CustomSize.IsVisible = SizeBox.SelectedIndex == Sizes.Count;
        LengthBox.Text = _doc.Length.ToString(CultureInfo.CurrentCulture);
        WidthBox.Text = _doc.Width.ToString(CultureInfo.CurrentCulture);
        BothSidesBox.IsVisible = _doc.Paired;
        BothSidesBox.Content = _doc.Round ? "Print the same on both circles" : "Print the same on both sides";
        BothSidesBox.IsChecked = _doc.SameOnBothSides;
        MismatchPanel.IsVisible = _rollSize is not null && _rollSize != _doc.Size;
        MismatchText.Text = $"The printer is loaded with a different label: {_rollSize}.";
        _loading = false;
    }

    private void OnSizePicked(object? s, SelectionChangedEventArgs e)
    {
        if (_loading || SizeBox.SelectedIndex < 0) return;
        _customSize = SizeBox.SelectedIndex == Sizes.Count; // stays open even while the numbers match a listed size
        if (!_customSize) _doc.Resize(Sizes[SizeBox.SelectedIndex]);
        else ShowSize();
    }

    private void OnCustomSizeKey(object? s, KeyEventArgs e) { if (e.Key == Key.Enter) OnCustomSize(s, e); }

    private void OnCustomSize(object? s, RoutedEventArgs e)
    {
        if (_loading) return;
        if (double.TryParse(LengthBox.Text, out var l) && double.TryParse(WidthBox.Text, out var w)) _doc.Resize(_doc.Size with { Length = l, Width = w, Upright = RollCatalog.Plain(l, w, Model).Upright });
        ShowSize(); // shows the limits that were applied
    }

    private void OnBothSides(object? s, RoutedEventArgs e)
    {
        Canvas.Selected = null;
        _doc.SetSameOnBothSides(BothSidesBox.IsChecked == true);
    }

    private void OnMatchRoll(object? s, RoutedEventArgs e) { if (_rollSize is { } size) { _customSize = false; _doc.Resize(size); } }

    /// <summary>
    /// Looks up the loaded roll and sets up the label for it the first time it's seen. A saved label keeps its size
    /// and shows a note instead. Returns true when the label was changed.
    /// </summary>
    private async Task<bool> CheckRollAsync()
    {
        var code = _printer?.State?.Roll?.Code;
        if (code is null) { _rollSize = null; ShowSize(); return false; }
        if (code == _seenRoll && _rollSize is not null) return false;
        var size = await RollCatalog.Default.FindAsync(code, Model);
        if (_printer?.State?.Roll?.Code != code) return false; // swapped or disconnected meanwhile
        var isNew = code != _seenRoll;
        (_seenRoll, _rollSize) = (code, size);
        ShowSize();
        if (size is null)
        {
            if (isNew) Say("This roll's label size couldn't be looked up. Choose it under Label size.");
            return false;
        }
        if (_path is not null || _doc.Size == size) return false;
        _customSize = false;
        _doc.Resize(size);
        Say($"Set up for the loaded roll: {size}.");
        return true;
    }

    // ---- Items

    /// <summary>Moves text aside when a code or picture is added on its left.</summary>
    private void MakeRoom(LabelElement added)
    {
        var edge = added.X + added.Width + 1;
        foreach (var t in _doc.Elements.Where(x => x.Kind == ElementKind.Text && x.FitText && x.X < edge && x.Y < added.Y + added.Height && x.Y + x.Height > added.Y))
        {
            var right = t.X + t.Width;
            if (right - edge < 5) continue; // too little left to be readable
            (t.X, t.Width) = (Math.Round(edge, 2), Math.Round(right - edge, 2));
        }
    }

    private void Add(LabelElement e, bool makeRoom = false)
    {
        if (makeRoom) MakeRoom(e);
        _doc.Elements.Add(e);
        Canvas.Selected = e;
        if (e.Kind != ElementKind.Image) SelectContents();
    }

    private void SelectContents() => Dispatcher.UIThread.Post(() => { ValueBox.Focus(); ValueBox.SelectAll(); }, DispatcherPriority.Input);

    private double CodeSide => _doc.Round ? Math.Round(_doc.Place.Height, 2) : Math.Min(_doc.Width - 1, 11);
    private double CodeLeft => Math.Round(_doc.Place.X, 2);

    private void OnAddText(object? s, RoutedEventArgs e)
    {
        if (_doc.Round)
        {
            var p = _doc.Place;
            Add(new() { Kind = ElementKind.Text, Text = "Text", X = CodeLeft, Y = Math.Round(p.Y + p.Height / 4, 2), Width = CodeSide, Height = Math.Round(p.Height / 2, 2) });
            return;
        }
        var w = Math.Round(_doc.DesignLength / 2, 2);
        var h = Math.Round(_doc.Width / 2, 2);
        Add(new() { Kind = ElementKind.Text, Text = "Text", X = w / 2, Y = h / 2, Width = w, Height = h });
    }

    private void OnAddQr(object? s, RoutedEventArgs e) =>
        Add(new() { Kind = ElementKind.QrCode, Text = "https://", X = CodeLeft, Y = (_doc.Width - CodeSide) / 2, Width = CodeSide, Height = CodeSide }, makeRoom: true);

    private void OnAddBarcode(object? s, RoutedEventArgs e) =>
        Add(new() { Kind = ElementKind.Barcode, Text = "12345", X = CodeLeft, Y = (_doc.Width - CodeSide) / 2, Width = Math.Round(_doc.Place.Width, 2), Height = CodeSide });

    private async void OnAddImage(object? s, RoutedEventArgs e) { if (await PickFileAsync("Add a picture", Pictures) is { } path) AddImage(path); }

    private void AddImage(string path)
    {
        try
        {
            var bytes = LabelRenderer.Portable(File.ReadAllBytes(path));
            var image = LabelRenderer.LoadImage(bytes);
            var h = CodeSide;
            var w = Math.Min(_doc.Place.Width, h * image.PixelSize.Width / image.PixelSize.Height);
            Add(new() { Kind = ElementKind.Image, Image = bytes, X = CodeLeft, Y = Math.Round((_doc.Width - h) / 2, 2), Width = Math.Max(2, Math.Round(w, 2)), Height = h }, makeRoom: true);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Say("That file couldn't be opened as a picture.", true); }
    }

    private async void OnDrop(object? s, DragEventArgs e)
    {
        if (e.DataTransfer.TryGetFiles()?.FirstOrDefault()?.TryGetLocalPath() is not { } file) return;
        if (DataSheet.Extensions.Contains(Path.GetExtension(file).ToLowerInvariant())) UseData(file);
        else if (!file.EndsWith(".label", StringComparison.OrdinalIgnoreCase)) AddImage(file);
        else if (await OfferToSaveAsync()) OpenFile(file);
    }

    private void OnAlignLeft(object? s, RoutedEventArgs e) => Align(HorizontalAlign.Left);
    private void OnAlignCenter(object? s, RoutedEventArgs e) => Align(HorizontalAlign.Center);
    private void OnAlignRight(object? s, RoutedEventArgs e) => Align(HorizontalAlign.Right);
    private void OnAlignTop(object? s, RoutedEventArgs e) => Align(VerticalAlign.Top);
    private void OnAlignMiddle(object? s, RoutedEventArgs e) => Align(VerticalAlign.Middle);
    private void OnAlignBottom(object? s, RoutedEventArgs e) => Align(VerticalAlign.Bottom);
    private void Align(HorizontalAlign to) { if (Canvas.Selected is { } x) _doc.AlignAcross(x, to, LabelRenderer.DrawnSize(x).Width, Model.HeadMm); }
    private void Align(VerticalAlign to) { if (Canvas.Selected is { } x) _doc.AlignDown(x, to, LabelRenderer.DrawnSize(x).Height, Model.HeadMm); }

    private void OnDuplicate(object? s, RoutedEventArgs e)
    {
        if (Canvas.Selected is not { } x) return;
        var copy = x.Copy();
        (copy.X, copy.Y) = (x.X + 1, x.Y + 1);
        Add(copy);
    }

    private void OnDelete(object? s, RoutedEventArgs e)
    {
        if (Canvas.Selected is not { } x) return;
        Canvas.Selected = null;
        _doc.Elements.Remove(x);
    }

    private void ShowSelection()
    {
        var x = Canvas.Selected;
        NothingSelected.IsVisible = x is null;
        Properties.IsVisible = x is not null;
        Properties.DataContext = x;
        ShowFontNote();
        if (x is null) return;
        KindText.Text = x.Kind switch { ElementKind.Text => "Text", ElementKind.QrCode => "QR code", ElementKind.Barcode => "Barcode", _ => "Picture" };
        ValuePanel.IsVisible = x.Kind != ElementKind.Image;
        ValueBox.AcceptsReturn = x.Kind != ElementKind.Barcode;
        FontPanel.IsVisible = x.Kind == ElementKind.Text;
        FontSizePanel.IsVisible = !x.FitText;
        ShowTextBox.IsVisible = x.Kind == ElementKind.Barcode;
        DitherBox.IsVisible = x.Kind == ElementKind.Image;
        ProblemText.Text = Canvas.SelectedProblem ?? "";
        ProblemText.IsVisible = ProblemText.Text.Length > 0;
    }

    // ---- Printer

    private void Say(string message, bool problem = false)
    {
        StatusText.Text = message;
        StatusText.Classes.Set("problem", problem);
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        ConnectButton.IsEnabled = !busy;
        ShowPrintButton();
    }

    private async void OnConnect(object? s, RoutedEventArgs e)
    {
        if (_busy) return;
        if (_printer is null) { await ConnectAsync(quiet: false); return; }
        await DropPrinterAsync();
        Say("Disconnected.");
    }

    /// <param name="quiet">At startup, a printer that's switched off isn't worth a warning.</param>
    private async Task<bool> ConnectAsync(bool quiet)
    {
        if (_busy) return false;
        SetBusy(true);
        PrinterText.Text = "Looking for a printer…";
        Say("");
        try
        {
            var found = await Scan();
            if (found.Count == 0)
                throw new PrinterException("No printer found. Turn it on, keep it nearby, and close the NIIMBOT app on your phone.");
            var pick = found.FirstOrDefault(p => p.Name == _settings.PrinterName) ?? (found.Count == 1 ? found[0] : await ChooseAsync(found));
            if (pick is null) { ShowPrinter(); return false; }

            PrinterText.Text = $"Connecting to {pick.Name}…";
            var levels = Model.MaxDensity;
            var client = new NiimbotClient(await Open(pick));
            try { await client.InitializeAsync(); }
            catch { await client.DisposeAsync(); throw; }
            _printer = client;
            client.Closed += () => Dispatcher.UIThread.Post(async () => { if (_printer == client) await DropPrinterAsync(); });
            if (!client.IsOpen) { await DropPrinterAsync(); throw new PrinterException("The printer disconnected. Try again."); }
            _settings.PrinterName = pick.Name; // its serial number is in it
            if (client.State!.Model.MaxDensity is var max && max != levels) _settings.Density = max == 3 ? 2 : 3; // Normal, as the levels differ
            (_settings.ModelId, _settings.Protocol) = (client.State.Model.Id, client.State.Model.Protocol);
            SaveSettings();
            ShowModel();
            ShowSize();
            ShowPrinter();
            _ = CheckFirmwareAsync(client);
            Redraw();
            _refreshTimer.Start();
            _powerTimer.Start();
            await CheckRollAsync();
            return true;
        }
        catch (Exception e)
        {
            ShowPrinter();
            if (!quiet) Say(e is PrinterException ? e.Message : $"Couldn't connect: {e.Message}", true);
            return false;
        }
        finally { SetBusy(false); }
    }

    private Task<FoundPrinter?> ChooseAsync(List<FoundPrinter> found)
    {
        var done = new TaskCompletionSource<FoundPrinter?>();
        var menu = new MenuFlyout();
        foreach (var p in found)
        {
            var item = new MenuItem { Header = p.Name.Replace("_", "__") };
            item.Click += (_, _) => done.TrySetResult(p);
            menu.Items.Add(item);
        }
        menu.Closed += (_, _) => Dispatcher.UIThread.Post(() => done.TrySetResult(null), DispatcherPriority.Background);
        menu.ShowAt(ConnectButton);
        return done.Task;
    }

    private async Task DropPrinterAsync()
    {
        _refreshTimer.Stop();
        _powerTimer.Stop();
        var old = _printer;
        _printer = null;
        ShowPrinter();
        if (old is not null) await old.DisposeAsync();
    }

    private async Task RefreshPrinterAsync()
    {
        if (_printer is not { } p || _busy) return;
        try { await p.RefreshAsync(); } catch (PrinterException) { return; }
        ShowPrinter();
        await CheckRollAsync();
    }

    private async Task RefreshPowerAsync()
    {
        if (_printer is not { } p || _busy) return;
        var was = p.State?.PluggedIn;
        try { await p.RefreshPowerAsync(); } catch (PrinterException) { return; }
        if (p.State?.PluggedIn == was) return;
        try { await p.RefreshAsync(); } catch (PrinterException) { return; }
        ShowPrinter();
    }

    private void ShowPrinter()
    {
        ConnectButton.Content = _printer is null ? "Connect" : "Disconnect";
        var state = _printer?.State;
        PrinterText.Text = state is null ? "No printer connected" : _settings.PrinterName;
        ToolTip.SetTip(PrinterText, state is null ? null : $"NIIMBOT {state.Model.Name}{(state.Firmware is { } f ? $", firmware {Firmware.Show(f)}" : "")}");
        if (state is null) FirmwarePanel.IsVisible = false;
        UntestedPanel.IsVisible = state is { Model.Tested: false };
        UntestedText.Text = $"The {state?.Model.Name} hasn't been tested with Sticker Bench yet. Try one label first.";
        Battery.IsVisible = state?.BatteryPercent is not null;
        Battery.Percent = state?.BatteryPercent ?? 0;
        Battery.PluggedIn = state?.PluggedIn == true;
        var power = $"Battery {Battery.Percent}%{(Battery.PluggedIn ? ", plugged in" : "")}";
        ToolTip.SetTip(Battery, power);
        AutomationProperties.SetName(Battery, power);
        RollText.Text = state?.Roll is { Total: > 0 } r ? $"{r.Left} of {r.Total} labels left" : "";
        RollText.IsVisible = RollText.Text.Length > 0;
    }

    /// <summary>Offers the label sizes and darkness levels of the connected or last used printer.</summary>
    private void ShowModel()
    {
        var was = _loading;
        _loading = true;
        Sizes = RollCatalog.SizesFor(Model);
        SizeBox.Items.Clear();
        foreach (var size in Sizes) SizeBox.Items.Add(size.ToString());
        SizeBox.Items.Add("Custom size");
        _loading = was;
        ShowDensities(Model);
    }

    private async Task CheckFirmwareAsync(NiimbotClient client)
    {
        if (client.State is not { } state) return;
        void Show(string? text)
        {
            FirmwareText.Text = text ?? "";
            FirmwarePanel.IsVisible = text is not null;
        }
        var risky = Firmware.Risky(state.Model, state.Firmware);
        Show(risky ? RiskyFirmware : null);
        if (risky || state.Firmware is not { } now || !_settings.CheckForUpdates) return;
        if (await _updates.NewerFirmwareAsync(state.Model, now) is { } newer && _printer == client)
            Show($"Your printer has firmware {Firmware.Show(now)}, and {Firmware.Show(newer)} is out. You can update it in NIIMBOT's phone app.");
    }

    private const string RiskyFirmware = "Some D110_M printers with old firmware have stopped working for good after printing from other apps. Update the printer to 4.23 or later in NIIMBOT's phone app first.";

    private async Task CheckAppAsync()
    {
        if (!_settings.CheckForUpdates || await _updates.NewerAppAsync(Version.Parse(Changelog.Version)) is not { } newer) return;
        UpdateButton.Content = $"Get version {newer}";
        UpdateButton.IsVisible = true;
    }

    private void OnUpdate(object? s, RoutedEventArgs e) => Browse($"{Updates.Repo}/releases/latest");
    private void OnReport(object? s, RoutedEventArgs e) => Browse($"{Updates.Repo}/issues/new?template=printer-report.yml");

    private async void Browse(string url)
    {
        if (!await Launcher.LaunchUriAsync(new(url))) Say($"Open {url} in your browser.", true);
    }

    private void ShowDensities(PrinterModel model)
    {
        var was = _loading;
        _loading = true;
        DensityBox.ItemsSource = model.MaxDensity == 3 ? new[] { "Light", "Normal", "Dark" } : ["Lightest", "Light", "Normal", "Dark", "Darkest"];
        DensityBox.SelectedIndex = Math.Clamp(_settings.Density, 1, model.MaxDensity) - 1;
        _loading = was;
    }

    private void OnDensity(object? s, SelectionChangedEventArgs e)
    {
        if (!_loading && DensityBox.SelectedIndex >= 0) _settings.Density = DensityBox.SelectedIndex + 1;
    }

    private async void OnPrint(object? s, RoutedEventArgs e)
    {
        if (_busy) return;
        if (!int.TryParse(CopiesBox.Text, out var copies) || copies is < 1 or > 999) { Say("Copies must be a number from 1 to 999.", true); return; }
        if (_printer is null && !await ConnectAsync(quiet: false)) return;
        if (_printer is not { } printer) return;

        SetBusy(true);
        try
        {
            if (printer.State is { } state && Firmware.Risky(state.Model, state.Firmware) && await Ask($"{RiskyFirmware}\n\nPrint anyway?", "Cancel", "Print Anyway") != "Print Anyway") return;
            await printer.RefreshAsync();
            if (await CheckRollAsync())
            {
                Say("Different labels are loaded, so the label was resized. Check it, then print again.");
                return;
            }
            if (await LoadDataAsync() && PrintsRows)
            {
                Say("The spreadsheet changed, so its rows were read again. Check them, then print.");
                return;
            }
            if (_sheet is null && _doc.DataFile is not null) { Say(DataProblem.Text is { Length: > 0 } why ? why : "The spreadsheet is still being read. Try again in a moment.", true); return; }
            if (PrintsRows) { await PrintRowsAsync(printer, copies); return; }
            var label = LabelRenderer.Render(_doc, Model.DotsPerMm).Dots;
            await printer.PrintAsync(label, copies, DensityBox.SelectedIndex + 1, new Progress<string>(m => { if (_busy) Say(m); }), _doc.Upright);
            SetBusy(false);
            Say(copies == 1 ? "Printed." : $"Printed {copies} labels.");
        }
        catch (Exception ex) { Say(ex is PrinterException ? ex.Message : $"Couldn't print: {ex.Message}", true); }
        finally { SetBusy(false); ShowPrinter(); }
    }

    private void OnVersion(object? s, RoutedEventArgs e) => ShowChangelog();
    internal async void ShowChangelog() { if (_asking == 0) await Asking(new ChangelogWindow(_settings, SaveSettings).ShowDialog<object?>(this)); }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel) return;
        CommitUndo();
        // The working label is kept for next time; only edits to a saved file need a decision.
        if (!_closing && _path is not null && _snapshot != _savedAs)
        {
            e.Cancel = true;
            if (_asking == 0) _ = CloseAfterAskingAsync();
            return;
        }
        _settings.LastLabel = _snapshot;
        SaveSettings();
    }

    private async Task CloseAfterAskingAsync()
    {
        if (!await OfferToSaveAsync()) return;
        _closing = true;
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        _ = _printer?.DisposeAsync();
        base.OnClosed(e);
    }
}
