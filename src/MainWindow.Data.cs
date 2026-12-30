using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using StickerBench.Labels;
using Microsoft.Win32;

namespace StickerBench;

/// <summary>Printing one label per spreadsheet row.</summary>
public partial class MainWindow
{
    private DataSheet? _sheet;
    private string? _sheetPath;
    private DateTime _sheetTime;
    private bool _batch, _stop, _ticking;

    /// <summary>The row shown in the preview.</summary>
    private DataRow? PreviewRow => RowList.SelectedItem as DataRow ?? _sheet?.Rows[0];
    private bool PrintsRows => _sheet?.IsUsedBy(_doc) == true;

    private void OnChooseData(object s, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = $"Spreadsheets|{string.Join(';', DataSheet.Extensions.Select(x => "*" + x))}|All files|*.*",
            Title = "Choose a spreadsheet",
        };
        if (dialog.ShowDialog(this) == true) UseData(dialog.FileName);
    }

    private void UseData(string path)
    {
        if (_doc.DataFile == path) _sheetPath = null; // choosing the same file again reads it again
        _doc.DataFile = path;
        _ = LoadDataAsync();
    }

    private void OnRemoveData(object s, RoutedEventArgs e) { _doc.DataFile = null; _ = LoadDataAsync(); }

    /// <summary>Reads the label's spreadsheet if it's new or has changed. Returns true when the rows were replaced.</summary>
    private async Task<bool> LoadDataAsync()
    {
        var path = _doc.DataFile;
        if (path is null)
        {
            (_sheet, _sheetPath) = (null, null);
            ShowData();
            return false;
        }
        var time = File.GetLastWriteTimeUtc(path); // a missing file gives a fixed old date
        if (path == _sheetPath && time == _sheetTime) return false;
        var same = path == _sheetPath;
        if (!same) _sheet = null; // never print the previous file's rows
        (_sheetPath, _sheetTime) = (path, time);
        DataSheet? sheet = null;
        string? problem = null;
        try { sheet = await Task.Run(() => DataSheet.Load(path)); }
        catch (InvalidDataException e) { problem = e.Message; }
        if (path != _doc.DataFile || path != _sheetPath || time != _sheetTime) return false; // replaced meanwhile
        if (problem is not null) _sheetTime = default; // try again next time
        if (same && _sheet is not null && sheet is not null)
        {
            // Rows that were left out stay left out when the file is edited.
            var skipped = _sheet.Rows.Where(r => !r.Ticked).Select(r => r.Title).ToHashSet();
            foreach (var row in sheet.Rows.Where(r => skipped.Contains(r.Title))) row.Ticked = false;
        }
        _sheet = sheet;
        foreach (var row in sheet?.Rows ?? []) row.PropertyChanged += OnRowTicked;
        ShowData(problem);
        return true;
    }

    private void ShowData(string? problem = null)
    {
        static Visibility If(bool b) => b ? Visibility.Visible : Visibility.Collapsed;
        var path = _doc.DataFile;
        ChooseDataButton.Content = path is null ? "Choose Excel or CSV file" : "Change file";
        DataHint.Visibility = If(path is null);
        RemoveDataButton.Visibility = DataName.Visibility = If(path is not null);
        DataName.Text = Path.GetFileName(path) ?? "";
        DataName.ToolTip = path;
        DataProblem.Text = problem ?? "";
        DataProblem.Visibility = If(problem is not null);
        DataPanel.Visibility = InsertHereButton.Visibility = If(_sheet is not null);
        var at = RowList.SelectedIndex;
        RowList.ItemsSource = _sheet?.Rows;
        if (_sheet is not null) RowList.SelectedIndex = Math.Clamp(at, 0, _sheet.Rows.Count - 1);
        ShowTicks();
        Redraw();
    }

    private void OnRowTicked(object? s, PropertyChangedEventArgs e) { if (!_ticking) ShowTicks(); }

    private void ShowTicks()
    {
        var total = _sheet?.Rows.Count ?? 0;
        var ticked = _sheet?.Rows.Count(r => r.Ticked) ?? 0;
        AllRowsBox.IsChecked = ticked == total ? true : ticked == 0 ? false : null;
        AllRowsBox.Content = $"{ticked} of {total} rows ticked";
        ShowPrintButton();
    }

    private void ShowPrintButton()
    {
        PrintButton.Content = _batch ? (_stop ? "Stopping…" : "Stop") : PrintsRows ? PrintRowsText() : "Print";
        PrintButton.IsEnabled = _batch ? !_stop : !_busy;
        DataUnused.Visibility = _sheet is not null && !PrintsRows ? Visibility.Visible : Visibility.Collapsed;
    }

    private string PrintRowsText()
    {
        var n = _sheet!.Rows.Count(r => r.Ticked);
        return n == 1 ? "Print 1 row" : $"Print {n} rows";
    }

    private void OnAllRows(object s, RoutedEventArgs e)
    {
        if (_sheet is null) return;
        var tick = _sheet.Rows.Any(r => !r.Ticked);
        _ticking = true;
        foreach (var row in _sheet.Rows) row.Ticked = tick;
        _ticking = false;
        ShowTicks();
    }

    private void OnRowPicked(object s, SelectionChangedEventArgs e) => Redraw();

    private void OnRowKey(object s, KeyEventArgs e)
    {
        if (e.Key != Key.Space || RowList.SelectedItem is not DataRow row) return;
        row.Ticked = !row.Ticked;
        e.Handled = true;
    }

    private void OnInsertColumn(object s, RoutedEventArgs e)
    {
        if (_sheet is null) return;
        var menu = new ContextMenu { PlacementTarget = (Button)s, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var column in _sheet.Columns)
        {
            var item = new MenuItem { Header = column.Replace("_", "__") };
            item.Click += (_, _) => InsertColumn(column);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    /// <summary>Puts a column into the selected item, or adds a text item for it.</summary>
    private void InsertColumn(string column)
    {
        var tag = $"{{{column}}}";
        if (Canvas.Selected is not { Kind: not ElementKind.Image })
        {
            OnAddText(this, new());
            Canvas.Selected!.Text = tag;
            return;
        }
        // Without a cursor position the column goes at the end.
        if (ValueBox.SelectionLength == 0 && ValueBox.CaretIndex == 0) ValueBox.CaretIndex = ValueBox.Text.Length;
        ValueBox.SelectedText = tag;
        ValueBox.Select(ValueBox.SelectionStart + tag.Length, 0);
        ValueBox.Focus();
    }

    private void OnPrintButton(object s, RoutedEventArgs e)
    {
        if (!_batch) { OnPrint(s, e); return; }
        _stop = true;
        ShowPrintButton();
    }

    /// <summary>Counts the rows whose label has a problem, and shows the first one.</summary>
    private async Task<bool> CheckRowsAsync(LabelDocument doc, List<DataRow> rows)
    {
        var bad = 0;
        var first = "";
        foreach (var row in rows)
        {
            await Dispatcher.Yield(DispatcherPriority.Background); // keeps the window responsive on long lists
            var problems = LabelRenderer.Render(doc, Model.DotsPerMm, row).Problems;
            if (problems.Count == 0) continue;
            if (bad++ > 0) continue;
            first = problems.Values.First();
            RowList.SelectedItem = row;
            RowList.ScrollIntoView(row);
        }
        return bad == 0 || MessageBox.Show(this, $"{bad} of {rows.Count} rows {(bad == 1 ? "has" : "have")} a problem. The first is row {RowNumber()}:\n\n{first}\n\nPrint anyway?",
            "Sticker Bench", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

        int RowNumber() => (RowList.SelectedItem as DataRow)?.Number ?? 0;
    }

    private async Task PrintRowsAsync(Printer.NiimbotClient printer, int copies)
    {
        var rows = _sheet!.Rows.Where(r => r.Ticked).ToList();
        if (rows.Count == 0) { Say("Tick at least one row to print.", true); return; }
        var doc = LabelDocument.FromJson(_doc.ToJson()); // edits made while printing don't affect this run
        var density = DensityBox.SelectedIndex + 1;
        if (!await CheckRowsAsync(doc, rows)) { Say(""); return; }
        (_batch, _stop) = (true, false);
        ShowPrintButton();
        var done = 0;
        try
        {
            done = await Batch.RunAsync(rows, async (row, n) =>
            {
                RowList.SelectedItem = row;
                RowList.ScrollIntoView(row);
                Say($"Printing row {n + 1} of {rows.Count}…");
                await printer.PrintAsync(LabelRenderer.Render(doc, Model.DotsPerMm, row).Dots, copies, density, upright: doc.Upright);
                ShowPrinter();
            }, () => _stop);
        }
        catch (Exception e)
        {
            var message = e is Printer.PrinterException ? e.Message : $"Couldn't print: {e.Message}";
            var left = _sheet?.Rows.Count(r => r.Ticked) ?? 0;
            Say($"{message} The rows that printed are now unticked; {left} still to go.", true);
            return;
        }
        finally
        {
            (_batch, _stop) = (false, false);
            ShowTicks();
        }
        var labels = done * copies;
        Say(done == rows.Count ? $"Printed {labels} {(labels == 1 ? "label" : "labels")}."
            : $"Stopped after {done} of {rows.Count} rows. The rows that printed are now unticked.");
    }
}
