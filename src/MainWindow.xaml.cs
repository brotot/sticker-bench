using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using StickerBench.Labels;
using StickerBench.Printer;
using Microsoft.Win32;

namespace StickerBench;

public partial class MainWindow : Window
{
    private const string FileFilter = "Labels (*.label)|*.label";
    private readonly Updates _updates = new();
    private IReadOnlyList<LabelSize> Sizes = [];

    private readonly AppSettings _settings = AppSettings.Load();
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
    private bool _busy, _loading, _redrawQueued, _customSize;

    public MainWindow()
    {
        InitializeComponent();
        _loading = true;
        FontBox.ItemsSource = Fonts.SystemFontFamilies.Select(f => f.Source).OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase).ToList();
        AlignBox.ItemsSource = Enum.GetValues<HorizontalAlign>();
        ShowModel();
        _loading = false;
        VersionButton.Content = $"Version {Changelog.Version}";

        Canvas.SelectionChanged += ShowSelection;
        Canvas.EditRequested += () => { if (ValuePanel.IsVisible) { ValueBox.Focus(); ValueBox.SelectAll(); } };
        FitBox.Checked += (_, _) => FontSizePanel.Visibility = Visibility.Collapsed;
        FitBox.Unchecked += (_, _) => FontSizePanel.Visibility = Visibility.Visible;
        _undoTimer.Tick += (_, _) => CommitUndo();
        _refreshTimer.Tick += async (_, _) => await RefreshPrinterAsync();
        _powerTimer.Tick += async (_, _) => await RefreshPowerAsync();

        LabelDocument doc;
        try { doc = _settings.LastLabel is { } json ? LabelDocument.FromJson(json) : LabelDocument.Starter(); }
        catch (InvalidDataException) { doc = LabelDocument.Starter(); }
        Load(doc, null);

        Shortcut(Key.N, ModifierKeys.Control, () => OnNew(this, new()));
        Shortcut(Key.O, ModifierKeys.Control, () => OnOpen(this, new()));
        Shortcut(Key.S, ModifierKeys.Control, () => OnSave(this, new()));
        Shortcut(Key.P, ModifierKeys.Control, () => OnPrint(this, new()));
        Shortcut(Key.D, ModifierKeys.Control, () => OnDuplicate(this, new()));
        Shortcut(Key.L, ModifierKeys.Control, () => Align(HorizontalAlign.Left));
        Shortcut(Key.E, ModifierKeys.Control, () => Align(HorizontalAlign.Center));
        Shortcut(Key.R, ModifierKeys.Control, () => Align(HorizontalAlign.Right));
        Activated += async (_, _) => { if (!_busy) await LoadDataAsync(); }; // picks up edits made in Excel
        Loaded += async (_, _) => { _ = CheckAppAsync(); await ConnectAsync(quiet: true); };
    }

    private PrinterModel Model => _printer?.State?.Model ?? PrinterModel.Find(_settings.ModelId, _settings.Protocol) ?? PrinterModel.D11;

    private void Shortcut(Key key, ModifierKeys mods, Action action)
    {
        var command = new RoutedCommand();
        CommandBindings.Add(new CommandBinding(command, (_, _) => action()));
        InputBindings.Add(new KeyBinding(command, key, mods));
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        // Text boxes keep their own undo and delete.
        if (Keyboard.FocusedElement is not TextBox)
        {
            var ctrl = Keyboard.Modifiers == ModifierKeys.Control;
            if (ctrl && e.Key == Key.Z) { Undo(); e.Handled = true; }
            else if (ctrl && e.Key == Key.Y) { Redo(); e.Handled = true; }
            else if (e.Key == Key.Delete && Canvas.Selected is not null) { OnDelete(this, new()); e.Handled = true; }
        }
        base.OnPreviewKeyDown(e);
    }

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
        Dispatcher.BeginInvoke(DispatcherPriority.Render, () => { _redrawQueued = false; Redraw(); });
    }

    private void Redraw()
    {
        Canvas.Show(_doc, Model, PreviewRow);
        ShowPrintButton();
        ProblemText.Text = Canvas.SelectedProblem ?? "";
        ProblemText.Visibility = ProblemText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        EdgeNote.Visibility = _doc.Across > Model.HeadMm + 1 ? Visibility.Visible : Visibility.Collapsed;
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
    private bool OfferToSave()
    {
        CommitUndo();
        if (_snapshot == _savedAs) return true;
        return MessageBox.Show(this, "Save changes to this label?", "Sticker Bench", MessageBoxButton.YesNoCancel) switch
        {
            MessageBoxResult.Yes => Save(),
            MessageBoxResult.No => true,
            _ => false,
        };
    }

    private void OnNew(object s, RoutedEventArgs e)
    {
        if (!OfferToSave()) return;
        var doc = LabelDocument.Starter();
        doc.Resize(_rollSize ?? _doc.Size);
        var t = doc.Elements[0];
        (t.X, t.Y, t.Width, t.Height) = (Math.Round(doc.Place.X, 2), Math.Round(doc.Place.Y, 2), Math.Round(doc.Place.Width, 2), Math.Round(doc.Place.Height, 2));
        Load(doc, null);
        Canvas.Selected = t;
        SelectContents();
    }

    private void OnOpen(object s, RoutedEventArgs e)
    {
        if (!OfferToSave()) return;
        var dialog = new OpenFileDialog { Filter = FileFilter };
        if (dialog.ShowDialog(this) == true) OpenFile(dialog.FileName);
    }

    private void OpenFile(string path)
    {
        try { Load(LabelDocument.FromJson(File.ReadAllText(path)), path); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { Say(e.Message, true); }
    }

    private void OnSave(object s, RoutedEventArgs e) => Save();

    private bool Save()
    {
        CommitUndo();
        var path = _path;
        if (path is null)
        {
            var dialog = new SaveFileDialog { Filter = FileFilter, FileName = SuggestedName() };
            if (dialog.ShowDialog(this) != true) return false;
            path = dialog.FileName;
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
        var name = string.Concat(text.Split(Path.GetInvalidFileNameChars())).Trim();
        return name.Length == 0 ? "Label" : name[..Math.Min(40, name.Length)];
    }

    // ---- Label size

    private void ShowSize()
    {
        _loading = true;
        var i = Sizes.ToList().IndexOf(_doc.Size);
        SizeBox.SelectedIndex = i < 0 || _customSize ? Sizes.Count : i;
        CustomSize.Visibility = SizeBox.SelectedIndex == Sizes.Count ? Visibility.Visible : Visibility.Collapsed;
        LengthBox.Text = _doc.Length.ToString(CultureInfo.CurrentCulture);
        WidthBox.Text = _doc.Width.ToString(CultureInfo.CurrentCulture);
        BothSidesBox.Visibility = _doc.Paired ? Visibility.Visible : Visibility.Collapsed;
        BothSidesBox.Content = _doc.Round ? "Print the same on both circles" : "Print the same on both sides";
        BothSidesBox.IsChecked = _doc.SameOnBothSides;
        MismatchPanel.Visibility = _rollSize is not null && _rollSize != _doc.Size ? Visibility.Visible : Visibility.Collapsed;
        MismatchText.Text = $"The printer is loaded with a different label: {_rollSize}.";
        _loading = false;
    }

    private void OnSizePicked(object s, SelectionChangedEventArgs e)
    {
        if (_loading || SizeBox.SelectedIndex < 0) return;
        _customSize = SizeBox.SelectedIndex == Sizes.Count; // stays open even while the numbers match a listed size
        if (!_customSize) _doc.Resize(Sizes[SizeBox.SelectedIndex]);
        else ShowSize();
    }

    private void OnCustomSizeKey(object s, KeyEventArgs e) { if (e.Key == Key.Enter) OnCustomSize(s, e); }

    private void OnCustomSize(object s, RoutedEventArgs e)
    {
        if (_loading) return;
        if (double.TryParse(LengthBox.Text, out var l) && double.TryParse(WidthBox.Text, out var w)) _doc.Resize(_doc.Size with { Length = l, Width = w, Upright = RollCatalog.Plain(l, w, Model).Upright });
        ShowSize(); // shows the limits that were applied
    }

    private void OnBothSides(object s, RoutedEventArgs e)
    {
        Canvas.Selected = null;
        _doc.SetSameOnBothSides(BothSidesBox.IsChecked == true);
    }

    private void OnMatchRoll(object s, RoutedEventArgs e) { if (_rollSize is { } size) { _customSize = false; _doc.Resize(size); } }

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

    private void SelectContents() => Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { ValueBox.Focus(); ValueBox.SelectAll(); });

    private double CodeSide => _doc.Round ? Math.Round(_doc.Place.Height, 2) : Math.Min(_doc.Width - 1, 11);
    private double CodeLeft => Math.Round(_doc.Place.X, 2);

    private void OnAddText(object s, RoutedEventArgs e)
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

    private void OnAddQr(object s, RoutedEventArgs e) =>
        Add(new() { Kind = ElementKind.QrCode, Text = "https://", X = CodeLeft, Y = (_doc.Width - CodeSide) / 2, Width = CodeSide, Height = CodeSide }, makeRoom: true);

    private void OnAddBarcode(object s, RoutedEventArgs e) =>
        Add(new() { Kind = ElementKind.Barcode, Text = "12345", X = CodeLeft, Y = (_doc.Width - CodeSide) / 2, Width = Math.Round(_doc.Place.Width, 2), Height = CodeSide });

    private void OnAddImage(object s, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|All files|*.*" };
        if (dialog.ShowDialog(this) == true) AddImage(dialog.FileName);
    }

    private void AddImage(string path)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            var image = LabelRenderer.LoadImage(bytes);
            var h = CodeSide;
            var w = Math.Min(_doc.Place.Width, h * image.PixelWidth / image.PixelHeight);
            Add(new() { Kind = ElementKind.Image, Image = bytes, X = CodeLeft, Y = Math.Round((_doc.Width - h) / 2, 2), Width = Math.Max(2, Math.Round(w, 2)), Height = h }, makeRoom: true);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Say("That file couldn't be opened as a picture.", true); }
    }

    private void OnDrop(object s, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } files) return;
        if (DataSheet.Extensions.Contains(Path.GetExtension(files[0]).ToLowerInvariant())) UseData(files[0]);
        else if (!files[0].EndsWith(".label", StringComparison.OrdinalIgnoreCase)) AddImage(files[0]);
        else if (OfferToSave()) OpenFile(files[0]);
    }

    private void OnAlignLeft(object s, RoutedEventArgs e) => Align(HorizontalAlign.Left);
    private void OnAlignCenter(object s, RoutedEventArgs e) => Align(HorizontalAlign.Center);
    private void OnAlignRight(object s, RoutedEventArgs e) => Align(HorizontalAlign.Right);
    private void OnAlignTop(object s, RoutedEventArgs e) => Align(VerticalAlign.Top);
    private void OnAlignMiddle(object s, RoutedEventArgs e) => Align(VerticalAlign.Middle);
    private void OnAlignBottom(object s, RoutedEventArgs e) => Align(VerticalAlign.Bottom);
    private void Align(HorizontalAlign to) { if (Canvas.Selected is { } x) _doc.AlignAcross(x, to, LabelRenderer.DrawnSize(x).Width, Model.HeadMm); }
    private void Align(VerticalAlign to) { if (Canvas.Selected is { } x) _doc.AlignDown(x, to, LabelRenderer.DrawnSize(x).Height, Model.HeadMm); }

    private void OnDuplicate(object s, RoutedEventArgs e)
    {
        if (Canvas.Selected is not { } x) return;
        var copy = x.Copy();
        (copy.X, copy.Y) = (x.X + 1, x.Y + 1);
        Add(copy);
    }

    private void OnDelete(object s, RoutedEventArgs e)
    {
        if (Canvas.Selected is not { } x) return;
        Canvas.Selected = null;
        _doc.Elements.Remove(x);
    }

    private void ShowSelection()
    {
        var x = Canvas.Selected;
        static Visibility If(bool b) => b ? Visibility.Visible : Visibility.Collapsed;
        NothingSelected.Visibility = If(x is null);
        Properties.Visibility = If(x is not null);
        Properties.DataContext = x;
        if (x is null) return;
        KindText.Text = x.Kind switch { ElementKind.Text => "Text", ElementKind.QrCode => "QR code", ElementKind.Barcode => "Barcode", _ => "Picture" };
        ValuePanel.Visibility = If(x.Kind != ElementKind.Image);
        ValueBox.AcceptsReturn = x.Kind != ElementKind.Barcode;
        FontPanel.Visibility = If(x.Kind == ElementKind.Text);
        FontSizePanel.Visibility = If(!x.FitText);
        ShowTextBox.Visibility = If(x.Kind == ElementKind.Barcode);
        DitherBox.Visibility = If(x.Kind == ElementKind.Image);
        ProblemText.Text = Canvas.SelectedProblem ?? "";
        ProblemText.Visibility = If(ProblemText.Text.Length > 0);
    }

    // ---- Printer

    private void Say(string message, bool problem = false)
    {
        StatusText.Text = message;
        if (problem) StatusText.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");
        else StatusText.ClearValue(TextBlock.ForegroundProperty);
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        ConnectButton.IsEnabled = !busy;
        ShowPrintButton();
    }

    private async void OnConnect(object s, RoutedEventArgs e)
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
            var found = await PrinterFinder.ScanAsync(TimeSpan.FromSeconds(10));
            if (found.Count == 0)
                throw new PrinterException("No printer found. Turn it on, keep it nearby, and close the NIIMBOT app on your phone.");
            var pick = found.FirstOrDefault(p => p.Address == _settings.PrinterAddress) ?? (found.Count == 1 ? found[0] : await ChooseAsync(found));
            if (pick is null) { ShowPrinter(); return false; }

            PrinterText.Text = $"Connecting to {pick.Name}…";
            var levels = Model.MaxDensity;
            var client = new NiimbotClient(await BleTransport.OpenAsync(pick.Address));
            try { await client.InitializeAsync(); }
            catch { await client.DisposeAsync(); throw; }
            _printer = client;
            client.Closed += () => Dispatcher.BeginInvoke(async () => { if (_printer == client) await DropPrinterAsync(); });
            if (!client.IsOpen) { await DropPrinterAsync(); throw new PrinterException("The printer disconnected. Try again."); }
            (_settings.PrinterName, _settings.PrinterAddress) = (pick.Name, pick.Address);
            if (client.State!.Model.MaxDensity is var max && max != levels) _settings.Density = max == 3 ? 2 : 3; // Normal, as the levels differ
            (_settings.ModelId, _settings.Protocol) = (client.State.Model.Id, client.State.Model.Protocol);
            _settings.Save();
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
        var menu = new ContextMenu { PlacementTarget = ConnectButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var p in found)
        {
            var item = new MenuItem { Header = p.Name.Replace("_", "__") };
            item.Click += (_, _) => done.TrySetResult(p);
            menu.Items.Add(item);
        }
        menu.Closed += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, () => done.TrySetResult(null));
        menu.IsOpen = true;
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
        PrinterText.ToolTip = state is null ? null : $"NIIMBOT {state.Model.Name}{(state.Firmware is { } f ? $", firmware {Firmware.Show(f)}" : "")}";
        if (state is null) FirmwarePanel.Visibility = Visibility.Collapsed;
        UntestedPanel.Visibility = state is { Model.Tested: false } ? Visibility.Visible : Visibility.Collapsed;
        UntestedText.Text = $"The {state?.Model.Name} hasn't been tested with Sticker Bench yet. Try one label first.";
        Battery.Visibility = state?.BatteryPercent is null ? Visibility.Collapsed : Visibility.Visible;
        Battery.Percent = state?.BatteryPercent ?? 0;
        Battery.PluggedIn = state?.PluggedIn == true;
        var power = $"Battery {Battery.Percent}%{(Battery.PluggedIn ? ", plugged in" : "")}";
        Battery.ToolTip = power;
        System.Windows.Automation.AutomationProperties.SetName(Battery, power);
        RollText.Text = state?.Roll is { Total: > 0 } r ? $"{r.Left} of {r.Total} labels left" : "";
        RollText.Visibility = RollText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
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
            FirmwarePanel.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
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
        UpdateButton.Visibility = Visibility.Visible;
    }

    private void OnUpdate(object s, RoutedEventArgs e) => Browse($"{Updates.Repo}/releases/latest");
    private void OnReport(object s, RoutedEventArgs e) => Browse($"{Updates.Repo}/issues/new?template=printer-report.yml");

    private void Browse(string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Win32Exception) { Say($"Open {url} in your browser.", true); }
    }

    private void ShowDensities(PrinterModel model)
    {
        var was = _loading;
        _loading = true;
        DensityBox.ItemsSource = model.MaxDensity == 3 ? new[] { "Light", "Normal", "Dark" } : ["Lightest", "Light", "Normal", "Dark", "Darkest"];
        DensityBox.SelectedIndex = Math.Clamp(_settings.Density, 1, model.MaxDensity) - 1;
        _loading = was;
    }

    private void OnDensity(object s, SelectionChangedEventArgs e)
    {
        if (!_loading && DensityBox.SelectedIndex >= 0) _settings.Density = DensityBox.SelectedIndex + 1;
    }

    private async void OnPrint(object s, RoutedEventArgs e)
    {
        if (_busy) return;
        if (!int.TryParse(CopiesBox.Text, out var copies) || copies is < 1 or > 999) { Say("Copies must be a number from 1 to 999.", true); return; }
        if (_printer is null && !await ConnectAsync(quiet: false)) return;
        if (_printer is not { } printer) return;

        SetBusy(true);
        try
        {
            if (printer.State is { } state && Firmware.Risky(state.Model, state.Firmware) && MessageBox.Show(this, $"{RiskyFirmware}\n\nPrint anyway?",
                "Sticker Bench", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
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
            if (_sheet is null && _doc.DataFile is not null) { Say(DataProblem.Text.Length > 0 ? DataProblem.Text : "The spreadsheet is still being read. Try again in a moment.", true); return; }
            if (PrintsRows) { await PrintRowsAsync(printer, copies); return; }
            var label = LabelRenderer.Render(_doc, Model.DotsPerMm).Dots;
            await printer.PrintAsync(label, copies, DensityBox.SelectedIndex + 1, new Progress<string>(m => { if (_busy) Say(m); }), _doc.Upright);
            SetBusy(false);
            Say(copies == 1 ? "Printed." : $"Printed {copies} labels.");
        }
        catch (Exception ex) { Say(ex is PrinterException ? ex.Message : $"Couldn't print: {ex.Message}", true); }
        finally { SetBusy(false); ShowPrinter(); }
    }

    private void OnVersion(object s, RoutedEventArgs e) => new ChangelogWindow(_settings) { Owner = this }.ShowDialog();

    protected override void OnClosing(CancelEventArgs e)
    {
        CommitUndo();
        // The working label is kept for next time; only edits to a saved file need a decision.
        if (_path is not null && !OfferToSave()) { e.Cancel = true; return; }
        _settings.LastLabel = _snapshot;
        _settings.Save();
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _ = _printer?.DisposeAsync();
        base.OnClosed(e);
    }
}
