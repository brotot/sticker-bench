using System.Net;
using System.Net.Http;
using StickerBench.Labels;
using StickerBench.Printer;
using Xunit;

namespace StickerBench.Tests;

public class ModelTests
{
    private static async Task<NiimbotClient> Open(FakePrinter f)
    {
        var c = new NiimbotClient(f) { RowDelay = TimeSpan.Zero, StallTimeout = TimeSpan.FromSeconds(1), ReplyTimeout = TimeSpan.FromMilliseconds(500) };
        await c.InitializeAsync();
        return c;
    }

    // What the open-source library sends, between setting the label type and the picture.
    [Theory]
    [InlineData(2560, PrintSequence.B1, new byte[] { 1, 3, 0x13 }, 6)]
    [InlineData(3586, PrintSequence.B1, new byte[] { 1, 3, 0x13 }, 6)]
    [InlineData(4352, PrintSequence.H1S, new byte[] { 1, 3, 0x13 }, 9)]
    [InlineData(4096, PrintSequence.B1, new byte[] { 1, 3, 0x13 }, 6)]
    [InlineData(4097, PrintSequence.V4, new byte[] { 1, 0x13 }, 13)]
    [InlineData(785, PrintSequence.V4, new byte[] { 1, 0x13 }, 13)]
    [InlineData(775, PrintSequence.B1, new byte[] { 1, 3, 0x13 }, 6)]
    [InlineData(771, PrintSequence.B21V1, new byte[] { 1, 3, 0x13 }, 4)]
    [InlineData(768, PrintSequence.B21V1, new byte[] { 1, 3, 0x13 }, 4)]
    [InlineData(769, PrintSequence.B21L2B, new byte[] { 1, 3, 0x13 }, 4)]
    [InlineData(777, PrintSequence.D110, new byte[] { 1, 0x20, 3, 0x13, 0x15 }, 4)]
    [InlineData(4608, PrintSequence.B1, new byte[] { 1, 3, 0x13 }, 6)]
    [InlineData(6656, PrintSequence.B1, new byte[] { 1, 3, 0x13 }, 6)]
    [InlineData(272, PrintSequence.B1, new byte[] { 1, 3, 0x13 }, 6)]
    public async Task Each_model_prints_the_label_it_was_given(int id, PrintSequence sequence, byte[] start, int sizeBytes)
    {
        var f = new FakePrinter { ModelId = id };
        var c = await Open(f);
        var model = c.State!.Model;
        Assert.Equal((sequence, false), (model.Sequence, model.Tested));
        f.Commands.Clear();

        // A 30 mm label with a diagonal, one mark near its top left, and 26 mm the other way.
        int w = (int)(30 * model.DotsPerMm), h = (int)((model.Lengthwise ? Math.Min(26, model.HeadMm) : 26) * model.DotsPerMm);
        var label = new Bitmap1(w, h);
        for (var i = 0; i < Math.Min(w, h); i++) label[i, i] = true;
        label[20, 3] = true;
        await c.PrintAsync(label, 1, 2, upright: !model.Lengthwise);

        Assert.Equal(start, f.Commands.Skip(2).Take(start.Length));
        Assert.Contains(Cmd.PrintEnd, f.Commands);
        var size = f.Sizes.Single();
        int rows = size[0] << 8 | size[1], cols = size[2] << 8 | size[3];
        Assert.Equal((sizeBytes, model.Lengthwise ? w : h, 0), (size.Length, rows, cols % 8));
        Assert.Equal(rows, f.Rows.Count);
        bool At(int r, int x) => x / 8 < f.Rows[r].Length && (f.Rows[r][x / 8] & 0x80 >> (x % 8)) != 0;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                Assert.True(label[x, y] == (model.Lengthwise ? At(x, h - 1 - y) : At(y, x)), $"{x},{y}");
    }

    [Theory]
    [InlineData(768)]
    [InlineData(769)]
    public async Task Older_B21s_print_copies_one_page_at_a_time_and_wait_when_busy(int id)
    {
        var f = new FakePrinter { ModelId = id, Busy = 2 };
        await (await Open(f)).PrintAsync(new Bitmap1(384, 450) { [3, 3] = true }, 3, 2, upright: true);
        Assert.Equal(3, f.Sizes.Count);
        Assert.Equal(5, f.Commands.Count(x => x == Cmd.PageStart));
        Assert.Equal([199, 399, 199, 399, 199, 399], f.Checks);
        Assert.Equal(450, f.Rows.Count);
    }

    [Fact]
    public async Task A_printer_that_stays_busy_is_reported()
    {
        var f = new FakePrinter { ModelId = 768, Busy = 1000 };
        await Assert.ThrowsAsync<PrinterException>(async () => await (await Open(f)).PrintAsync(new Bitmap1(384, 80), 1, 2, upright: true));
    }

    [Fact]
    public void Labels_wider_than_the_head_lose_both_edges_evenly()
    {
        var label = new Bitmap1(400, 1) { [8, 0] = true, [391, 0] = true, [7, 0] = true };
        var row = RasterEncoder.Encode(label, 384, upright: true).Single().Data;
        Assert.Equal((6 + 48, 0x80, 0x01), (row.Length, row[6], row[^1]));
    }

    private static PrinterModel M(int id) => PrinterModel.Find(id, 1)!;

    private static string Roll(int width, int height, int? rotate) =>
        System.Text.Json.JsonSerializer.Serialize(new { data = new { width, height, rotate, isCable = false, inputAreas = new[] { new { x = 1.0, y = 1.0 } } } });

    [Fact]
    public void Rolls_are_turned_the_way_the_printer_feeds_them()
    {
        Assert.Equal(new LabelSize(50, 30, Upright: true), RollCatalog.Parse(Roll(50, 30, 0), M(4096)));
        Assert.Equal(new LabelSize(60, 40), RollCatalog.Parse(Roll(60, 40, 90), M(4096)));
        Assert.Equal(new LabelSize(60, 40), RollCatalog.Parse(Roll(60, 40, null), M(4096)));
        Assert.Equal(new LabelSize(100, 150, Upright: true), RollCatalog.Parse(Roll(100, 150, 0), M(6656)));
        Assert.Null(RollCatalog.Parse(Roll(100, 150, 0), M(4096))); // doesn't go in
        Assert.Equal(new LabelSize(50, 25), RollCatalog.Parse(Roll(25, 50, 0), M(2560)));
        Assert.Equal(new LabelSize(40, 20), RollCatalog.Parse(Roll(40, 20, 90), M(2560)));
        Assert.Equal(new LabelSize(30, 14), RollCatalog.Parse(Roll(14, 30, 0), M(512)));
        Assert.Equal(new LabelSize(40, 12), RollCatalog.Parse(Roll(40, 12, 90), M(512)));
    }

    [Fact]
    public void Every_offered_size_fits_its_printer()
    {
        foreach (var id in new[] { 512, 528, 2560, 3586, 4096, 785, 272, 6656 })
        {
            var sizes = RollCatalog.SizesFor(M(id));
            Assert.Equal(sizes.Count, sizes.Distinct().Count());
            foreach (var s in sizes)
            {
                Assert.True((s.Upright ? s.Length : s.Width) <= M(id).MaxAcross, $"{M(id).Name} {s}");
                Assert.False(s.Upright && M(id).Lengthwise);
                var doc = new LabelDocument();
                doc.Resize(s);
                Assert.Equal(s, doc.Size);
                Assert.Equal(s, LabelDocument.FromJson(doc.ToJson()).Size);
            }
        }
        Assert.False(RollCatalog.Plain(60, 40, M(4096)).Upright);
        Assert.True(RollCatalog.Plain(50, 30, M(4096)).Upright);
    }

    [Fact]
    public void Items_align_to_what_a_wide_printer_reaches()
    {
        var doc = new LabelDocument();
        doc.Resize(new(50, 30, Upright: true));
        var e = new LabelElement { Kind = ElementKind.Barcode, Width = 10, Height = 10 };
        doc.AlignAcross(e, HorizontalAlign.Left, headMm: 44);
        doc.AlignDown(e, VerticalAlign.Bottom, headMm: 44);
        Assert.Equal((3, 19), (e.X, e.Y));
    }

    [Theory]
    [InlineData(512, 9, 7, "9.07")]
    [InlineData(512, 3, 139, "9.07")] // the number 907
    [InlineData(4096, 2, 14, "5.26")] // the number 526, not 2.14
    [InlineData(4096, 5, 26, "5.26")]
    [InlineData(2320, 1, 154, "4.10")]
    [InlineData(4352, 2, 14, null)] // could be either
    [InlineData(4352, 1, 154, "4.10")]
    [InlineData(2320, 200, 200, null)]
    public void Firmware_versions_are_read_or_left_unknown(int id, byte a, byte b, string? version) =>
        Assert.Equal(version, Firmware.Read([a, b], M(id).Majors) is { } v ? Firmware.Show(v) : null);

    [Fact]
    public async Task Old_D110_M_firmware_is_flagged()
    {
        Assert.True(Firmware.Risky(M(2320), new(4, 10)));
        Assert.True(Firmware.Risky(M(2320), null));
        Assert.False(Firmware.Risky(M(2320), new(4, 23)));
        Assert.False(Firmware.Risky(M(512), null));
        var c = await Open(new FakePrinter { ModelId = 2320, Version = [1, 154] });
        Assert.Equal(new Version(4, 10), c.State!.Firmware);
    }

    private sealed class Server(string body, HttpStatusCode code = HttpStatusCode.OK) : HttpMessageHandler
    {
        public string Sent = "";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken c)
        {
            Sent = r.Content is null ? "" : await r.Content.ReadAsStringAsync(c);
            return new(code) { Content = new StringContent(body) };
        }
    }

    [Fact]
    public async Task Newer_versions_are_found_and_problems_ignored()
    {
        Task<Version?> App(string body, HttpStatusCode code = HttpStatusCode.OK) => new Updates(new Server(body, code)).NewerAppAsync(new(1, 8, 0));
        Assert.Equal(new Version(1, 10, 0), await App("""{"tag_name":"v1.10.0"}"""));
        foreach (var none in new[] { """{"tag_name":"v1.8.0"}""", """{"tag_name":"v1.7.0"}""", """{"tag_name":"soon"}""", "{}", "[]", "oops" }) Assert.Null(await App(none));
        Assert.Null(await App("""{"tag_name":"v2.0.0"}""", HttpStatusCode.Forbidden));

        var server = new Server("""{"data":{"version":"4.23","isUpdate":false}}""");
        Assert.Equal(new Version(4, 23), await new Updates(server).NewerFirmwareAsync(M(2320), new(4, 10)));
        Assert.Equal("""{"machineName":"D110_M","firmVersion":"4.10"}""", server.Sent);
        Assert.Null(await new Updates(server).NewerFirmwareAsync(M(2320), new(4, 25)));
        Assert.Null(await new Updates(server).NewerFirmwareAsync(M(2320), new(3, 1))); // another major is for other hardware
        Assert.Null(await new Updates(new Server("""{"data":{"hardwareName":"D11"}}""")).NewerFirmwareAsync(M(512), new(9, 7)));
        Assert.Null(await new Updates(new Server("""{"code":400}""")).NewerFirmwareAsync(M(512), new(9, 7)));
    }
}
