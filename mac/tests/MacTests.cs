using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using StickerBench.Labels;
using StickerBench.Printer;
using Xunit;

namespace StickerBench.Tests;

/// <summary>The Mac window, used through its own controls with a simulated printer.</summary>
public class WindowTests
{
    private static async Task Until(Func<bool> done, string what)
    {
        for (var i = 0; i < 400 && !done(); i++) { await Task.Delay(25); Dispatcher.UIThread.RunJobs(); }
        Assert.True(done(), what);
    }

    private static T Get<T>(MainWindow w, string name) where T : Control => w.FindControl<T>(name)!;
    private static void Press(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static void Press(MainWindow w, string text) => Press(w.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == text));
    private static string Status(MainWindow w) => Get<TextBlock>(w, "StatusText").Text ?? "";

    /// <summary>Saves a picture of the window when STICKERBENCH_SHOTS names a folder.</summary>
    private static void Shot(TopLevel w, string name)
    {
        Dispatcher.UIThread.RunJobs();
        if (Environment.GetEnvironmentVariable("STICKERBENCH_SHOTS") is { Length: > 0 } folder)
            w.CaptureRenderedFrame()!.Save(Path.Combine(folder, name + ".png"), new PngBitmapEncoderOptions());
    }

    private static MainWindow Open(FakePrinter? printer = null, LabelDocument? doc = null)
    {
        LabelElement.DefaultFont = "Helvetica Neue";
        var w = new MainWindow(new AppSettings { CheckForUpdates = false, LastLabel = doc?.ToJson() })
        {
            Scan = () => Task.FromResult<List<FoundPrinter>>(printer is null ? [] : [new("D11-A123456789", "test")]),
            Open = _ => Task.FromResult<ITransport>(printer!),
        };
        w.Show();
        Dispatcher.UIThread.RunJobs();
        return w;
    }

    [Fact]
    public Task Connects_and_prints_what_the_editor_shows() => Drawing.StaAsync(async () =>
    {
        var f = new FakePrinter();
        var w = Open(f);
        Shot(w, "start");
        Press(Get<Button>(w, "PrintButton"));
        await Until(() => Status(w) == "Printed.", Status(w));
        Assert.Equal("D11-A123456789", Get<TextBlock>(w, "PrinterText").Text);
        Assert.Equal(75, Get<BatteryIcon>(w, "Battery").Percent);
        var shown = Get<LabelCanvas>(w, "Canvas").Rendered!.Dots;
        Assert.Equal(shown.Width, f.Rows.Count);
        for (var x = 0; x < shown.Width; x++)
            for (var y = 0; y < 96; y++)
                Assert.Equal(shown[x, 95 - y], y / 8 < f.Rows[x].Length && (f.Rows[x][y / 8] & 0x80 >> (y % 8)) != 0);
        w.Close();
    });

    [Fact]
    public Task Items_are_added_dragged_edited_and_deleted() => Drawing.StaAsync(async () =>
    {
        var w = Open();
        Press(w, "Add QR code");
        Dispatcher.UIThread.RunJobs();
        var canvas = Get<LabelCanvas>(w, "Canvas");
        var code = canvas.Selected!;
        Assert.Equal(ElementKind.QrCode, code.Kind);
        w.KeyTextInput("https://example.com");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("https://example.com", code.Text);
        Shot(w, "qr");

        var at = canvas.TranslatePoint(new(canvas.Bounds.Width / 2, canvas.Bounds.Height / 2), w)!.Value;
        w.MouseDown(at, MouseButton.Left);
        w.MouseUp(at, MouseButton.Left);
        var text = canvas.Selected!;
        Assert.Equal(ElementKind.Text, text.Kind);
        var x = text.X;
        w.MouseDown(at, MouseButton.Left);
        w.MouseMove(at + new Avalonia.Vector(60, 0));
        w.MouseUp(at + new Avalonia.Vector(60, 0), MouseButton.Left);
        Assert.True(text.X > x + 2, $"{x} to {text.X}");
        x = text.X;
        w.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
        Assert.Equal(x - 0.25, text.X, 2);

        Assert.Equal("Helvetica Neue", Get<ComboBox>(w, "FontBox").SelectedItem);
        Shot(w, "text");
        w.KeyPress(Key.Back, RawInputModifiers.None, PhysicalKey.Backspace, null);
        Assert.Null(canvas.Selected);
        await Task.CompletedTask;
        w.Close();
    });

    [Fact]
    public Task Prints_a_label_for_each_ticked_row() => Drawing.StaAsync(async () =>
    {
        var f = new FakePrinter();
        var doc = new LabelDocument { DataFile = Path.Combine(AppContext.BaseDirectory, "data", "stock.xlsx"), Elements = {
            new() { Kind = ElementKind.QrCode, Text = "{Code}-{Name}", X = 1, Y = 1, Width = 10, Height = 10 },
            new() { Kind = ElementKind.Text, Text = "{Name}\n{Price}", X = 12, Y = 1, Width = 27, Height = 10 } } };
        var w = Open(f, doc);
        var rows = Get<ListBox>(w, "RowList");
        await Until(() => rows.ItemCount == 3, "rows loaded");
        ((DataRow)rows.Items[1]!).Ticked = false;
        Assert.Equal("Print 2 rows", Get<Button>(w, "PrintButton").Content);
        Shot(w, "rows");
        w.RequestedThemeVariant = ThemeVariant.Dark;
        Shot(w, "rows-dark");
        Press(Get<Button>(w, "PrintButton"));
        await Until(() => Status(w) == "Printed 2 labels.", Status(w));
        Assert.Equal(2, f.Commands.Count(c => c == Cmd.PrintStart));
        w.Close();
    });

    [Fact]
    public Task Fonts_from_Windows_are_kept_and_explained() => Drawing.StaAsync(async () =>
    {
        var doc = new LabelDocument { Elements = { new() { Kind = ElementKind.Text, Text = "Hi", Font = "Segoe UI", X = 1, Y = 1, Width = 38, Height = 10 } } };
        doc.Resize(new(74, 12.5, true, 35));
        var w = Open(doc: doc);
        var canvas = Get<LabelCanvas>(w, "Canvas");
        var at = canvas.TranslatePoint(new(canvas.Bounds.Width * 0.2, canvas.Bounds.Height / 2), w)!.Value;
        w.MouseDown(at, MouseButton.Left);
        w.MouseUp(at, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Segoe UI", canvas.Selected!.Font);
        Assert.Equal("Segoe UI", Get<ComboBox>(w, "FontBox").SelectedItem);
        Assert.True(Get<TextBlock>(w, "FontNote").IsVisible);
        Shot(w, "cable");
        await Task.CompletedTask;
        w.Close();
    });

    [Fact]
    public Task Closing_a_saved_label_asks_first() => Drawing.StaAsync(async () =>
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".label");
        File.WriteAllText(path, LabelDocument.Starter().ToJson());
        try
        {
            var w = Open();
            // The working label is only kept, never asked about, so start from a clean one.
            w.OpenFromFinder(path);
            await Until(() => w.Title!.StartsWith(Path.GetFileNameWithoutExtension(path)), w.Title!);
            Press(w, "Add text");
            Dispatcher.UIThread.RunJobs();
            w.Close();
            await Until(() => w.OwnedWindows.Count == 1, "asked");
            Assert.True(w.IsVisible);
            Shot(w.OwnedWindows[0], "save");
            Press(w.OwnedWindows[0].GetVisualDescendants().OfType<Button>().First(b => b.Content as string == "Save"));
            await Until(() => !w.IsVisible, "closed");
            Assert.Equal(2, LabelDocument.FromJson(File.ReadAllText(path)).Elements.Count);
        }
        finally { File.Delete(path); }
    });
}

public class MacTests
{
    [Theory]
    [InlineData("tiff")]
    [InlineData("heic")]
    public void Pictures_only_the_Mac_reads_become_png(string format)
    {
        string png = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".png"), other = Path.ChangeExtension(png, format);
        byte[] black = [];
        Drawing.Sta(() => black = Drawing.BlackPng(64, 32));
        File.WriteAllBytes(png, black);
        try
        {
            using (var p = Process.Start(new ProcessStartInfo("/usr/bin/sips", ["-s", "format", format, png, "--out", other]) { RedirectStandardOutput = true })!) p.WaitForExit();
            var bytes = File.ReadAllBytes(other);
            Drawing.Sta(() =>
            {
                Assert.Equal((64, 32), (LabelRenderer.LoadImage(bytes).PixelSize.Width, LabelRenderer.LoadImage(bytes).PixelSize.Height));
                Assert.Equal(new byte[] { 0x89, 0x50 }, LabelRenderer.Portable(bytes)[..2]);
                Assert.Same(black, LabelRenderer.Portable(black));
                var e = new LabelElement { Kind = ElementKind.Image, Image = bytes, Dither = false, Width = 10, Height = 5 };
                Assert.True(LabelRenderer.Render(new LabelDocument { Elements = { e } }, 8).Dots[40, 20]);
            });
        }
        finally { File.Delete(png); File.Delete(other); }
    }

    [Fact]
    public async Task Bluetooth_outside_the_finished_app_gives_a_message_not_a_crash() =>
        Assert.Contains("mac/build.sh", (await Assert.ThrowsAsync<PrinterException>(() => PrinterFinder.ScanAsync(TimeSpan.FromSeconds(1)))).Message);
}
