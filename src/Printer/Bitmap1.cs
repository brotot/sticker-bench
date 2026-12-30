namespace StickerBench.Printer;

/// <summary>A black-and-white image; true is a printed dot.</summary>
public sealed class Bitmap1(int width, int height)
{
    private readonly bool[] _dots = new bool[width * height];
    public int Width { get; } = width;
    public int Height { get; } = height;

    public bool this[int x, int y]
    {
        get => _dots[y * Width + x];
        set => _dots[y * Width + x] = value;
    }
}

public static class RasterEncoder
{
    private const int CheckEvery = 200;

    /// <summary>
    /// Turns a label drawn the way it is read into print rows. A lengthwise label leaves the printer sideways, so each
    /// column of the picture is one row for the head, bottom edge first. An upright one prints from its top down.
    /// Dots beyond the head are cropped evenly from both sides. A narrower label is centred on the narrow heads; wide
    /// printers are sent only as many dots as the label has, as the open-source library does.
    /// </summary>
    /// <param name="checks">Adds the row checks that older B21 printers ask for.</param>
    public static List<Packet> Encode(Bitmap1 label, int headDots, bool upright = false, bool checks = false)
    {
        int across = upright ? label.Width : label.Height, along = upright ? label.Height : label.Width;
        var dots = Columns(across, headDots);
        var offset = (across - dots) / 2;
        if (dots > across && headDots > NarrowHead) offset = 0; // only the padding to a whole byte
        var rows = new byte[along][];
        for (var r = 0; r < along; r++)
        {
            var row = rows[r] = new byte[(dots + 7) / 8];
            for (var c = 0; c < dots; c++)
            {
                var at = offset + c;
                if (at >= 0 && at < across && (upright ? label[at, r] : label[r, across - 1 - at])) row[c / 8] |= (byte)(0x80 >> (c % 8));
            }
        }

        var packets = new List<Packet>();
        for (var r = 0; r < rows.Length;)
        {
            var run = 1;
            while (r + run < rows.Length && run < 255 && !(checks && (r + run) % CheckEvery == 0) && rows[r + run].AsSpan().SequenceEqual(rows[r])) run++;
            packets.Add(MakeRow(r, run, rows[r], headDots, checks));
            r += run;
            if (checks && r % CheckEvery == 0) packets.Add(new Packet(Cmd.CheckLine, [(byte)((r - 1) >> 8), (byte)(r - 1), 1]));
        }
        return packets;
    }

    private const int NarrowHead = 144;

    /// <summary>How many dots of each row are sent for a label this many dots across.</summary>
    public static int Columns(int across, int headDots) => headDots <= NarrowHead ? headDots : Math.Min((across + 7) / 8 * 8, headDots);

    private static Packet MakeRow(int index, int repeat, byte[] row, int headDots, bool totalOnly)
    {
        byte hi = (byte)(index >> 8), lo = (byte)index;
        if (row.All(b => b == 0)) return new Packet(Cmd.EmptyRow, [hi, lo, (byte)repeat]);

        // Black dot counts: one per third of the head when the row divides into thirds, else a total.
        var counts = new byte[3];
        var third = headDots / 24;
        if (row.Length <= third * 3 && !totalOnly)
        {
            for (var i = 0; i < row.Length; i++) counts[i / third] += (byte)byte.PopCount(row[i]);
        }
        else
        {
            var total = row.Sum(b => byte.PopCount(b));
            counts[1] = (byte)total;
            counts[2] = (byte)(total >> 8);
        }
        return new Packet(Cmd.BitmapRow, [hi, lo, .. counts, (byte)repeat, .. row]);
    }
}
