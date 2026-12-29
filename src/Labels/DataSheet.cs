using System.Collections.Frozen;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using ExcelDataReader;
using ExcelDataReader.Exceptions;
using ExcelNumberFormat;

namespace StickerBench.Labels;

/// <summary>One spreadsheet row, which becomes one label.</summary>
public sealed class DataRow(int number, IReadOnlyDictionary<string, string> values, string title) : Observable
{
    private bool _ticked = true;

    /// <summary>The row's number in the spreadsheet, as Excel shows it.</summary>
    public int Number { get; } = number;
    public IReadOnlyDictionary<string, string> Values { get; } = values;
    public string Title { get; } = title;
    /// <summary>Whether to print it.</summary>
    public bool Ticked { get => _ticked; set => Set(ref _ticked, value); }
}

/// <summary>Rows from an Excel or CSV file. The first row with anything in it holds the column names.</summary>
public sealed partial class DataSheet
{
    public const int MaxRows = 5000;
    public static readonly string[] Extensions = [".xlsx", ".xlsm", ".xlsb", ".xls", ".csv", ".txt"];

    public required IReadOnlyList<string> Columns { get; init; }
    public required IReadOnlyList<DataRow> Rows { get; init; }

    static DataSheet() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); // older Excel and CSV files

    [GeneratedRegex(@"\{([^{}\r\n]+)\}")]
    private static partial Regex Placeholder();

    /// <summary>Replaces each {Column} with the row's value. Names that aren't columns are left as they are.</summary>
    public static string Fill(string text, DataRow row) =>
        Placeholder().Replace(text, m => row.Values.TryGetValue(m.Groups[1].Value.Trim(), out var v) ? v : m.Value);

    /// <summary>True when any item on the label shows one of these columns.</summary>
    public bool IsUsedBy(LabelDocument doc) => doc.Elements.Any(e => e.Kind != ElementKind.Image
        && Placeholder().Matches(e.Text).Any(m => Columns.Contains(m.Groups[1].Value.Trim(), StringComparer.CurrentCultureIgnoreCase)));

    /// <exception cref="InvalidDataException">The file can't be used; the message says why.</exception>
    public static DataSheet Load(string path)
    {
        try
        {
            // Excel keeps its open files locked against writing, but they can be read alongside it.
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var isText = Path.GetExtension(path).ToLowerInvariant() is ".csv" or ".txt";
            using var reader = isText
                ? ExcelReaderFactory.CreateCsvReader(file, new() { FallbackEncoding = Encoding.GetEncoding(1252), AutodetectSeparators = [',', ';', '\t', '|'] })
                : ExcelReaderFactory.CreateReader(file);
            do
            {
                if (reader.VisibleState is null or "visible" && Read(reader) is { } sheet) return sheet;
            }
            while (reader.NextResult());
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { throw new InvalidDataException("This file can't be found. It may have been moved or renamed.", e); }
        catch (InvalidPasswordException e) { throw new InvalidDataException("This spreadsheet is password protected.", e); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException && e is not InvalidDataException) { throw new InvalidDataException("This file can't be opened right now. Another program may be using it.", e); }
        catch (Exception e) when (e is not (InvalidDataException or OutOfMemoryException)) { throw new InvalidDataException("This file can't be read as a spreadsheet.", e); }
        throw new InvalidDataException("This file has no rows to print. The first row should hold the column names, with one label per row below it.");
    }

    private static DataSheet? Read(IExcelDataReader reader)
    {
        List<string>? columns = null;
        var from = Array.Empty<int>();
        var rows = new List<DataRow>();
        for (var number = 1; reader.Read(); number++)
        {
            var cells = Enumerable.Range(0, reader.FieldCount).Select(i => Cell(reader, i)).ToArray();
            if (cells.All(c => c.Length == 0)) continue;
            if (columns is null)
            {
                columns = [];
                // Columns without a name are left out.
                from = [.. Enumerable.Range(0, cells.Length).Where(i => cells[i].Length > 0)];
                foreach (var i in from)
                {
                    var name = string.Join(' ', cells[i].Split(['{', '}', '\r', '\n', ' '], StringSplitOptions.RemoveEmptyEntries));
                    if (name.Length == 0) name = "Column";
                    var unique = name;
                    for (var n = 2; columns.Contains(unique, StringComparer.CurrentCultureIgnoreCase); n++) unique = $"{name} {n}";
                    columns.Add(unique);
                }
                continue;
            }
            var values = columns.Select((name, i) => KeyValuePair.Create(name, from[i] < cells.Length ? cells[from[i]] : "")).ToArray();
            if (values.All(v => v.Value.Length == 0)) continue;
            if (rows.Count == MaxRows) throw new InvalidDataException($"This file has more than {MaxRows} rows. Split it into smaller files.");
            rows.Add(new(number, values.ToFrozenDictionary(StringComparer.CurrentCultureIgnoreCase),
                string.Join(" · ", values.Where(v => v.Value.Length > 0).Select(v => v.Value.ReplaceLineEndings(" ")))));
        }
        return rows.Count == 0 ? null : new() { Columns = columns!, Rows = rows };
    }

    /// <summary>The cell as Excel shows it, so prices, dates and long codes look right.</summary>
    private static string Cell(IExcelDataReader reader, int i)
    {
        if (reader.GetCellError(i) is not null) return "";
        var value = reader.GetValue(i);
        if (value is null) return "";
        if (value is string s) return s.Trim();
        if (value is bool b) return b ? "TRUE" : "FALSE";
        var culture = CultureInfo.CurrentCulture;
        var format = reader.GetNumberFormatString(i);
        if (!string.IsNullOrEmpty(format) && !format.Equals("General", StringComparison.OrdinalIgnoreCase))
        {
            var number = new NumberFormat(format);
            if (number.IsValid) return number.Format(value, culture).Trim();
        }
        // Barcodes typed as plain numbers must not turn into 6.9715E+12.
        if (value is double d) return Math.Abs(d) < 1e15 ? Math.Round(d, 10).ToString("0.##########", culture) : d.ToString("R", culture);
        return Convert.ToString(value, culture)?.Trim() ?? "";
    }
}
