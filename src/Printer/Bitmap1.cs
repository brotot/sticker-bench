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
    /// <summary>
    /// Turns a label drawn the way it is read (long side across) into print rows. The label feeds
    /// lengthwise, so each column of the picture is one row for the head, bottom edge first.
    /// Dots beyond the head are cropped evenly from both sides; a narrower label is centred.
    /// </summary>
    public static List<Packet> Encode(Bitmap1 label, int headDots)
    {
        var rowBytes = (headDots + 7) / 8;
        var offset = (label.Height - headDots) / 2;
        var rows = new byte[label.Width][];
        for (var r = 0; r < label.Width; r++)
        {
            var row = rows[r] = new byte[rowBytes];
            for (var c = 0; c < headDots; c++)
            {
                var y = label.Height - 1 - offset - c;
                if (y >= 0 && y < label.Height && label[r, y]) row[c / 8] |= (byte)(0x80 >> (c % 8));
            }
        }

        var packets = new List<Packet>();
        for (var r = 0; r < rows.Length;)
        {
            var run = 1;
            while (r + run < rows.Length && run < 255 && rows[r + run].AsSpan().SequenceEqual(rows[r])) run++;
            packets.Add(MakeRow(r, run, rows[r], headDots));
            r += run;
        }
        return packets;
    }

    private static Packet MakeRow(int index, int repeat, byte[] row, int headDots)
    {
        byte hi = (byte)(index >> 8), lo = (byte)index;
        if (row.All(b => b == 0)) return new Packet(Cmd.EmptyRow, [hi, lo, (byte)repeat]);

        // Black dot counts: one per third of the head when the row divides into thirds, else a total.
        var counts = new byte[3];
        var third = headDots / 24;
        if (row.Length <= third * 3)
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
