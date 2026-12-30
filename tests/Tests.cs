using System.IO;
using StickerBench.Labels;
using StickerBench.Printer;
using Xunit;

namespace StickerBench.Tests;

public class PacketTests
{
    // Frames captured from real D110 and D11 printers.
    [Theory]
    [InlineData(0xC1, "01", "035555C10101C1AAAA")]
    [InlineData(0x40, "08", "555540010849AAAA")]
    [InlineData(0x1A, "01", "55551A01011AAAAA")]
    public void Frames_match_captures(byte cmd, string data, string frame) =>
        Assert.Equal(frame, Convert.ToHexString(new Packet(cmd, Convert.FromHexString(data)).ToBytes()));

    [Fact]
    public void Reader_handles_split_joined_and_corrupt_frames()
    {
        var bytes = Convert.FromHexString("FF" + "55554A010348AAAA" + "55554A010399AAAA" + "55554802020048AAAA");
        var reader = new PacketReader();
        var got = bytes.SelectMany(b => reader.Feed([b])).ToList();
        Assert.Equal([0x4A, 0x48], got.Select(p => p.Command));
        Assert.Equal(2, new PacketReader().Feed(bytes).Count());
    }

    [Fact]
    public void Roll_counts_come_from_a_real_tag()
    {
        var tag = Convert.FromHexString("881DC707759800000930393233323330303610505A30483632333331323030323633300048002E01");
        Assert.Equal(new RollInfo("092323006", 60, 46, 1), NiimbotClient.ParseRoll(tag));
        for (var n = 0; n < tag.Length; n++) Assert.Null(NiimbotClient.ParseRoll(tag[..n])); // cut short
    }

    [Theory]
    [InlineData("D11-A123456789", true)]
    [InlineData("D110-G326030307", true)]
    [InlineData("D11_H-123", true)]
    [InlineData("B1-H206030023", true)]
    [InlineData("B21_Pro-G123456789", true)]
    [InlineData("B21S-C2B-E100200300", true)]
    [InlineData("D101-F330010203", true)]
    [InlineData("M2_H-J412345678", true)]
    [InlineData("N1-G912345678", true)]
    [InlineData("B1 Speaker", false)]
    [InlineData("M2-Keyboard", false)]
    [InlineData("B4200312", false)]
    [InlineData("D1200", false)]
    [InlineData("Dryer", false)]
    public void Finds_only_printers(string name, bool yes) => Assert.Equal(yes, PrinterFinder.LooksLikePrinter(name));
}

public class RasterTests
{
    [Fact]
    public void Bottom_left_dot_prints_first_and_leftmost()
    {
        var b = new Bitmap1(320, 96) { [0, 95] = true, [319, 0] = true };
        var p = RasterEncoder.Encode(b, 96);
        Assert.Equal("0000" + "010000" + "01" + "800000000000000000000000", Convert.ToHexString(p[0].Data));
        Assert.Equal("013F" + "000001" + "01" + "000000000000000000000001", Convert.ToHexString(p[^1].Data));
    }

    [Fact]
    public void Rows_are_all_covered_and_runs_fit_one_byte()
    {
        var p = RasterEncoder.Encode(new Bitmap1(600, 96), 96);
        Assert.All(p, x => Assert.Equal(Cmd.EmptyRow, x.Command));
        Assert.Equal([255, 255, 90], p.Select(x => (int)x.Data[2]));
        Assert.Equal([0, 255, 510], p.Select(x => x.Data[0] << 8 | x.Data[1]));
    }

    [Fact]
    public void Wide_labels_lose_equal_edges_and_narrow_ones_are_centred()
    {
        var wide = new Bitmap1(1, 120) { [0, 119 - 12] = true, [0, 119] = true };
        Assert.Equal(0x80, RasterEncoder.Encode(wide, 96)[0].Data[6]);
        var narrow = new Bitmap1(1, 80) { [0, 79] = true };
        Assert.Equal(0x80, RasterEncoder.Encode(narrow, 96)[0].Data[7]);
    }
}

/// <summary>Answers like a D11, rebuilding what would come out on paper.</summary>
sealed class FakePrinter : ITransport
{
    public event Action<byte[]>? Received;
    public event Action? Closed;
    public List<byte> Commands { get; } = [];
    public Dictionary<int, byte[]> Rows { get; } = [];
    public int ModelId = 512, FailAt = -1, StatusStops = int.MaxValue;
    public byte ErrorCode = 2;
    public byte Connect = 2;
    public int Millivolts = 8004;
    public int Busy; // how many times page commands are refused first
    public byte[] Version = [9, 7];
    public List<byte[]> Sizes { get; } = [];
    public List<int> Checks { get; } = [];
    private readonly PacketReader _in = new();
    private int _copies = 1, _polls, _ends;

    public Task SendAsync(byte[] data)
    {
        foreach (var p in _in.Feed(data)) Handle(p);
        return Task.CompletedTask;
    }

    private void Handle(Packet p)
    {
        Commands.Add(p.Command);
        if (p.Command == FailAt) { Reply(Cmd.PrintError, ErrorCode); return; }
        switch (p.Command)
        {
            case Cmd.BitmapRow:
                for (var i = 0; i < p.Data[5]; i++) Rows[(p.Data[0] << 8 | p.Data[1]) + i] = p.Data[6..];
                return;
            case Cmd.EmptyRow:
                for (var i = 0; i < p.Data[2]; i++) Rows[(p.Data[0] << 8 | p.Data[1]) + i] = [];
                return;
            case Cmd.CheckLine: Checks.Add(p.Data[0] << 8 | p.Data[1]); Reply(0xD3, 1); return;
            case Cmd.SetPageSize: Sizes.Add(p.Data); if (p.Data.Length >= 6) _copies = p.Data[4] << 8 | p.Data[5]; Reply(0x14, 1); return;
            case Cmd.PageStart when Busy > 0: Busy--; Reply(0x04, 0); return;
            case Cmd.PrinterInfo when p.Data[0] == 9: Reply(0x49, Version); return;
            case Cmd.StatusData: Reply(0xB5, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 3, 0); return;
            case Cmd.Connect: Reply(0xC2, Connect); return;
            case Cmd.PrinterInfo when p.Data[0] == 8: Reply(0x48, (byte)(ModelId >> 8), (byte)ModelId); return;
            case Cmd.PrinterInfo when p.Data[0] == 10: Reply(0x4A, 3); return;
            case Cmd.PrinterInfo: Reply((byte)(0x40 + p.Data[0]), (byte)'S'); return;
            case Cmd.RfidInfo: Reply(0x1B, 0); return;
            case Cmd.Heartbeat: Reply(0xDD, (byte)(Millivolts >> 8), (byte)Millivolts, 0, 101, 0, 101, 50, 73, 1, 4); return;
            case Cmd.PrintQuantity: _copies = p.Data[0] << 8 | p.Data[1]; Reply(0x16, 1); return;
            case Cmd.PrintStatus:
                var page = Math.Min(Math.Min(_polls++, _copies), StatusStops);
                Reply(0xB3, 0, (byte)page, 100, 100);
                return;
            case Cmd.PageEnd:
                Reply(0xE4, 1);
                if (Connect != 2) for (byte i = 1; i <= _copies; i++) Reply(Cmd.PageIndex, 0, i);
                return;
            case Cmd.PrintEnd: Reply(0xF4, (byte)(_ends++ > 0 ? 1 : 0)); return;
            default: Reply(Cmd.Replies(p.Command, p.Data[0])[0], 1); return;
        }
    }

    // Split each answer in two, as Bluetooth may.
    private void Reply(byte command, params byte[] data)
    {
        var b = new Packet(command, data).ToBytes();
        Received?.Invoke(b[..3]);
        Received?.Invoke(b[3..]);
    }

    public void Drop() => Closed?.Invoke();
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

public class ClientTests
{
    private static async Task<NiimbotClient> Open(FakePrinter f)
    {
        var c = new NiimbotClient(f) { StallTimeout = TimeSpan.FromSeconds(1), ReplyTimeout = TimeSpan.FromMilliseconds(300) };
        await c.InitializeAsync();
        return c;
    }

    [Fact]
    public async Task Prints_with_the_D11_sequence()
    {
        var f = new FakePrinter();
        var c = await Open(f);
        Assert.Equal((PrintSequence.D110, 75), (c.State!.Model.Sequence, c.State.BatteryPercent!.Value));
        f.Commands.Clear();
        await c.PrintAsync(new Bitmap1(240, 96) { [5, 5] = true }, 2, 2);
        byte[] expected = [Cmd.SetDensity, Cmd.SetLabelType, Cmd.PrintStart, Cmd.PrintClear, Cmd.PageStart, Cmd.SetPageSize, Cmd.PrintQuantity,
            Cmd.EmptyRow, Cmd.BitmapRow, Cmd.EmptyRow, Cmd.PageEnd, Cmd.PrintStatus, Cmd.PrintStatus, Cmd.PrintStatus, Cmd.PrintEnd, Cmd.PrintEnd];
        Assert.Equal(expected, f.Commands.Take(expected.Length));
        Assert.Equal(240, f.Rows.Count);
    }

    [Fact]
    public async Task Older_D11_firmware_reports_pages_itself()
    {
        var f = new FakePrinter { Connect = 1 };
        var c = await Open(f);
        Assert.Equal(PrintSequence.D11V1, c.State!.Model.Sequence);
        await c.PrintAsync(new Bitmap1(80, 96), 3, 2);
        Assert.DoesNotContain(Cmd.PrintStatus, f.Commands);
    }

    [Fact]
    public async Task Printer_errors_are_explained_and_the_job_is_closed()
    {
        var f = new FakePrinter { FailAt = Cmd.PageEnd };
        var c = await Open(f);
        var e = await Assert.ThrowsAsync<PrinterException>(() => c.PrintAsync(new Bitmap1(80, 96), 1, 2));
        Assert.Contains("out of labels", e.Message);
        Assert.Equal(Cmd.PrintEnd, f.Commands[^1]);
        f.FailAt = -1;
        await c.PrintAsync(new Bitmap1(80, 96), 1, 2);
    }

    [Fact]
    public async Task A_stuck_print_stops_waiting()
    {
        var c = await Open(new FakePrinter { StatusStops = 1 });
        var e = await Assert.ThrowsAsync<PrinterException>(() => c.PrintAsync(new Bitmap1(80, 96), 3, 2));
        Assert.Contains("stopped responding", e.Message);
    }

    [Fact]
    public async Task Losing_the_connection_ends_the_print()
    {
        var f = new FakePrinter { StatusStops = 0 };
        var c = await Open(f);
        var job = c.PrintAsync(new Bitmap1(80, 96), 1, 2);
        await Task.Delay(250);
        f.Drop();
        Assert.Contains("disconnected", (await Assert.ThrowsAsync<PrinterException>(() => job)).Message);
    }

    [Fact]
    public async Task Other_printers_are_refused() =>
        Assert.Contains("isn't supported", (await Assert.ThrowsAsync<PrinterException>(() => Open(new FakePrinter { ModelId = 5376 }))).Message);
}

public class LabelTests
{
    private static void Sta(Action a)
    {
        Exception? error = null;
        var t = new Thread(() => { try { a(); } catch (Exception e) { error = e; } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error is not null) throw new Exception(error.Message, error);
    }

    private static LabelDocument Doc(params LabelElement[] e)
    {
        var d = new LabelDocument();
        foreach (var x in e) d.Elements.Add(x);
        return d;
    }

    private static double Far(double x, double y) => Math.Sqrt(x * x + y * y);

    [Theory]
    [InlineData(ElementKind.QrCode, "https://example.com/box/42", 11)]
    [InlineData(ElementKind.QrCode, "Café ☕", 11)]
    [InlineData(ElementKind.Barcode, "BIN-0042", 38)]
    public void Codes_scan_back(ElementKind kind, string text, double width) => Sta(() =>
    {
        var r = LabelRenderer.Render(Doc(new LabelElement { Kind = kind, Text = text, X = 0.5, Y = 0.5, Width = width, Height = 11 }), 8);
        Assert.Equal(text, TestScan.Read(r.Dots));
    });

    [Fact]
    public void Fitted_text_stays_in_its_box_and_fills_it() => Sta(() =>
    {
        foreach (var text in new[] { "Hi", "Extension cords", "Line one\nLine two", "A much longer label that has to wrap" })
        {
            var dots = LabelRenderer.Render(Doc(new LabelElement { Kind = ElementKind.Text, Text = text, X = 5, Y = 2, Width = 30, Height = 8 }), 8).Dots;
            var on = (from y in Enumerable.Range(0, 96) from x in Enumerable.Range(0, 320) where dots[x, y] select (x, y)).ToList();
            Assert.InRange(on.Min(p => p.x), 40, 280);
            Assert.InRange(on.Max(p => p.x), 40, 280);
            Assert.True(on.Max(p => p.y) - on.Min(p => p.y) > 20, text);
        }
    });

    [Fact]
    public void Bad_contents_give_a_message_not_a_crash() => Sta(() =>
    {
        LabelElement[] bad =
        [
            new() { Kind = ElementKind.QrCode },
            new() { Kind = ElementKind.QrCode, Text = new string('x', 5000) },
            new() { Kind = ElementKind.Barcode, Text = "é☕" },
            new() { Kind = ElementKind.Barcode, Text = new string('1', 200) },
            new() { Kind = ElementKind.Image, Image = [1, 2, 3] },
            new() { Kind = ElementKind.Image },
        ];
        Assert.Equal(bad.Length, LabelRenderer.Render(Doc(bad), 8).Problems.Count);
    });

    [Fact]
    public void Folded_labels_print_the_design_on_both_sides() => Sta(() =>
    {
        var d = Doc(new LabelElement { Kind = ElementKind.Text, Text = "Router", X = 1, Y = 1, Width = 60, Height = 10 });
        d.Resize(new(74, 12.5, true, 35));
        Assert.Equal((37d, 74d), (d.DesignLength, d.Length));
        var same = LabelRenderer.Render(d, 8).Dots;
        Assert.Equal((592, 100), (same.Width, same.Height));
        var ink = 0;
        for (var y = 0; y < 100; y++)
            for (var x = 0; x < 296; x++) { Assert.Equal(same[x, y], same[x + 296, y]); if (same[x, y]) ink++; }
        Assert.True(ink > 100);

        d = Doc(new LabelElement { Kind = ElementKind.Text, Text = "Router", X = 1, Y = 1, Width = 30, Height = 10 });
        d.Resize(new(74, 12.5, true, 35));
        same = LabelRenderer.Render(d, 8).Dots;
        d.SetSameOnBothSides(false);
        Assert.Equal(2, d.Elements.Count);
        var apart = LabelRenderer.Render(d, 8).Dots;
        for (var y = 0; y < 100; y++) for (var x = 0; x < 592; x++) Assert.Equal(same[x, y], apart[x, y]);
        d.SetSameOnBothSides(true);
        Assert.Single(d.Elements);
    });

    [Fact]
    public void Round_pairs_print_centred_in_each_circle_and_nowhere_else() => Sta(() =>
    {
        var before = new LabelElement { Kind = ElementKind.Text, Text = "Label printer\nUSB charger", X = 1, Y = 1, Width = 38, Height = 10 };
        var d = Doc(before);
        d.Resize(LabelSize.RoundPair);
        Assert.True(d.Repeats);
        foreach (var (x, y) in new[] { (before.X, before.Y), (before.X + before.Width, before.Y + before.Height) })
            Assert.True(Far(x - 7.2, y - 7) <= 6.51);
        (before.X, before.Y, before.Width, before.Height) = (0, 0, 14.4, 14); // spills past the circle
        var same = LabelRenderer.Render(d, 8).Dots;
        Assert.Equal((224, 112), (same.Width, same.Height));
        var ink = 0;
        for (var y = 0; y < 112; y++)
            for (var x = 0; x < 224; x++)
            {
                if (!same[x, y]) continue;
                ink++;
                Assert.True(Far(x + 0.5 - (x < 112 ? 57.6 : 166.4), y + 0.5 - 56) <= 52);
                var twin = x < 112 ? x + 109 : x - 109; // edge dots may round differently
                if (Far(twin + 0.5 - (twin < 112 ? 57.6 : 166.4), y + 0.5 - 56) < 51) Assert.True(same[twin, y]);
            }
        Assert.True(ink > 100);

        d.SetSameOnBothSides(false);
        Assert.Equal(2, d.Elements.Count);
        var apart = LabelRenderer.Render(d, 8).Dots;
        for (var y = 0; y < 112; y++) for (var x = 0; x < 224; x++) Assert.Equal(same[x, y], apart[x, y]);
        Assert.Equal(d.ToJson(), LabelDocument.FromJson(d.ToJson()).ToJson());

        d.Resize(new(74, 12.5, true, 35)); // separate sides stay on their own side
        Assert.Equal(37, d.Elements[1].X - d.Elements[0].X, 1);
        d.SetSameOnBothSides(true);
        Assert.Single(d.Elements);
    });

    [Fact]
    public void Files_round_trip_and_bad_files_are_refused()
    {
        var d = Doc(new LabelElement { Kind = ElementKind.Image, Image = [1, 2, 3], X = 3 }, new LabelElement { Text = "A\nB" });
        (d.Length, d.Width) = (50, 14);
        var back = LabelDocument.FromJson(d.ToJson());
        Assert.Equal(d.ToJson(), back.ToJson());
        Assert.Equal(2, back.Elements.Count);
        foreach (var bad in new[] { "", "null", "[]", "{\"Elements\":null}", "{\"Elements\":[null]}" })
            Assert.Throws<InvalidDataException>(() => LabelDocument.FromJson(bad));
    }
}
