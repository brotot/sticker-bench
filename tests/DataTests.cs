using System.Globalization;
using System.IO;
using System.Text;
using StickerBench.Labels;
using StickerBench.Printer;
using Xunit;

namespace StickerBench.Tests;

public class DataTests
{
    private static string Sample => Path.Combine(AppContext.BaseDirectory, "data", "stock.xlsx");

    private static T With<T>(string name, byte[] contents, Func<string, T> use)
    {
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + name);
        File.WriteAllBytes(file, contents);
        try { return use(file); } finally { File.Delete(file); }
    }

    private static DataSheet Csv(string text, Encoding? encoding = null) => With(".csv", (encoding ?? new UTF8Encoding(false)).GetBytes(text), DataSheet.Load);

    [Fact]
    public void Excel_values_look_as_they_do_in_Excel()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        var s = DataSheet.Load(Sample);
        Assert.Equal(["Name", "Flavor", "Price", "Barcode", "Best by", "Name 2", "Pct", "Code"], s.Columns);
        Assert.Equal([3, 4, 6], s.Rows.Select(r => r.Number));
        Assert.Equal(["Cookie", "Chocolate", "$3.42", "6971501227200", "3/9/2027", "A", "12.5%", "00123"], s.Columns.Select(c => s.Rows[0].Values[c]));
        Assert.Equal(["Café bread", "Original", "$12.00", "1234567890123", "12/25/2027", "", "100.0%", "00045"], s.Columns.Select(c => s.Rows[1].Values[c]));
        Assert.Equal("", s.Rows[2].Values["Best by"]);
    }

    [Fact]
    public void Reads_a_file_that_is_open_in_another_program() => With(".xlsx", File.ReadAllBytes(Sample), f =>
    {
        using var open = new FileStream(f, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        return Assert.IsType<DataSheet>(DataSheet.Load(f));
    });

    [Fact]
    public void Csv_keeps_zeros_quotes_and_accents()
    {
        var s = Csv("SKU,Name\r\n00123,\"Bolts, 5 mm \"\"A\"\"\"\r\n\r\n0007,Café\r\n");
        Assert.Equal(["00123", "0007"], s.Rows.Select(r => r.Values["sku"]));
        Assert.Equal(["Bolts, 5 mm \"A\"", "Café"], s.Rows.Select(r => r.Values["Name"]));
        Assert.Equal("Café", Csv("Name;Qty\nCafé;2\n", Encoding.Latin1).Rows[0].Values["Name"]);
        Assert.Equal("2", Csv("Name\tQty\nx\t2\n").Rows[0].Values["Qty"]);
        Assert.Equal(["a", "b"], Csv("Name\na\nb\n").Rows.Select(r => r.Values["Name"]));
        Assert.Equal("", Csv("Name,Qty\nx\ny,2\n").Rows[0].Values["Qty"]);
    }

    [Fact]
    public void Unusable_files_say_why()
    {
        string Why(string name, string text) => With(name, Encoding.UTF8.GetBytes(text), f => Assert.Throws<InvalidDataException>(() => DataSheet.Load(f)).Message);
        Assert.Contains("no rows", Why(".csv", ""));
        Assert.Contains("no rows", Why(".csv", "Name,Price\n"));
        Assert.Contains("can't be read", Why(".xlsx", "not a spreadsheet"));
        Assert.Contains("more than", Why(".csv", "N\n" + string.Join('\n', Enumerable.Range(1, DataSheet.MaxRows + 1))));
        Assert.Contains("can't be found", Assert.Throws<InvalidDataException>(() => DataSheet.Load(@"C:\nowhere\x.csv")).Message);
    }

    [Fact]
    public void Columns_fill_in_and_other_braces_stay()
    {
        var s = Csv("Name,Unit price\nTea {x},$3 & up\n");
        Assert.Equal("Tea {x}: $3 & up {Size} {}", DataSheet.Fill("{name}: {Unit price} {Size} {}", s.Rows[0]));
        LabelDocument Doc(ElementKind kind, string text) => new() { Elements = { new() { Kind = kind, Text = text } } };
        Assert.True(s.IsUsedBy(Doc(ElementKind.Barcode, "{NAME}")));
        Assert.False(s.IsUsedBy(Doc(ElementKind.Text, "Name {Size}")));
    }

    [Fact]
    public void Each_row_draws_its_own_label() => Sta(() =>
    {
        var s = Csv("Code\nBIN-1\nBIN-2\n\"\"\n,\nBIN-3");
        var doc = new LabelDocument { DataFile = @"C:\x.csv", Elements = { new() { Kind = ElementKind.Barcode, Text = "{Code}", X = 1, Y = 1, Width = 38, Height = 10, ShowText = false } } };
        var seen = s.Rows.Select(r => TestScan.Read(LabelRenderer.Render(doc, 8, r).Dots)).ToList();
        Assert.Equal(["BIN-1", "BIN-2", "BIN-3"], seen);
        Assert.Equal("{Code}", doc.Elements[0].Text);
        Assert.Equal(@"C:\x.csv", LabelDocument.FromJson(doc.ToJson()).DataFile);

        var bad = Csv("Code,Name\n,x\n").Rows[0];
        Assert.Same(doc.Elements[0], Assert.Single(LabelRenderer.Render(doc, 8, bad).Problems).Key);
    });

    [Fact]
    public async Task Stopping_or_failing_leaves_only_unprinted_rows_ticked()
    {
        var rows = Csv("N\n1\n2\n3\n4\n").Rows;
        var printed = new List<string>();
        Task Print(DataRow r, int n) { printed.Add(r.Values["N"]); return Task.CompletedTask; }
        Assert.Equal(2, await Batch.RunAsync(rows, Print, () => printed.Count == 2));
        Assert.Equal([false, false, true, true], rows.Select(r => r.Ticked));

        var rest = rows.Where(r => r.Ticked).ToList();
        await Assert.ThrowsAsync<PrinterException>(() => Batch.RunAsync(rest, (r, n) => n == 1 ? throw new PrinterException("out") : Print(r, n), () => false));
        Assert.Equal([false, false, false, true], rows.Select(r => r.Ticked));

        Assert.Equal(1, await Batch.RunAsync(rows.Where(r => r.Ticked).ToList(), Print, () => false));
        Assert.Equal(["1", "2", "3", "4"], printed);
        Assert.True(rows[3].Ticked); // a finished run keeps its ticks, so it can be repeated
    }

    [Fact]
    public async Task A_run_prints_every_row_on_the_printer()
    {
        var f = new FakePrinter();
        await using var c = new NiimbotClient(f);
        await c.InitializeAsync();
        var rows = Csv("N\n0\n1\n2\n").Rows;
        var paper = new List<int>();
        await Batch.RunAsync(rows, async (r, n) =>
        {
            f.Rows.Clear();
            await c.PrintAsync(new Bitmap1(80, 96) { [int.Parse(r.Values["N"]), 95] = true }, 1, 2);
            paper.Add(f.Rows.Single(x => x.Value.Any(b => b != 0)).Key);
        }, () => false);
        Assert.Equal([0, 1, 2], paper);
        Assert.Equal(3, f.Commands.Count(x => x == Cmd.PrintStart));
    }

    private static void Sta(Action test)
    {
        Exception? error = null;
        var t = new Thread(() => { try { test(); } catch (Exception e) { error = e; } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error is not null) throw new Xunit.Sdk.XunitException(error.ToString());
    }
}
