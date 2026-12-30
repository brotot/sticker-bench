namespace StickerBench.Printer;

/// <summary>One NIIMBOT frame: 55 55 | command | length | data | xor checksum | AA AA.</summary>
public sealed record Packet(byte Command, byte[] Data)
{
    public byte[] ToBytes()
    {
        if (Data.Length > 255) throw new ArgumentException("Packet data is limited to 255 bytes.");
        var prefix = Command == Cmd.Connect ? 1 : 0; // Connect alone is preceded by 0x03
        var b = new byte[prefix + Data.Length + 7];
        if (prefix == 1) b[0] = 3;
        b[prefix] = b[prefix + 1] = 0x55;
        b[prefix + 2] = Command;
        b[prefix + 3] = (byte)Data.Length;
        Data.CopyTo(b, prefix + 4);
        b[^3] = Checksum(Command, Data);
        b[^2] = b[^1] = 0xAA;
        return b;
    }

    internal static byte Checksum(byte command, ReadOnlySpan<byte> data)
    {
        var x = (byte)(command ^ data.Length);
        foreach (var d in data) x ^= d;
        return x;
    }
}

/// <summary>Reassembles frames from a byte stream that may split or join them, skipping corrupt data.</summary>
public sealed class PacketReader
{
    private readonly List<byte> _buf = [];

    public IEnumerable<Packet> Feed(byte[] bytes)
    {
        _buf.AddRange(bytes);
        var found = new List<Packet>();
        while (_buf.Count >= 4)
        {
            if (_buf[0] != 0x55 || _buf[1] != 0x55) { _buf.RemoveAt(0); continue; }
            var len = _buf[3];
            if (_buf.Count < len + 7) break;
            var data = _buf.GetRange(4, len).ToArray();
            if (_buf[len + 5] != 0xAA || _buf[len + 6] != 0xAA || _buf[len + 4] != Packet.Checksum(_buf[2], data))
            {
                _buf.RemoveAt(0);
                continue;
            }
            found.Add(new Packet(_buf[2], data));
            _buf.RemoveRange(0, len + 7);
        }
        return found;
    }

    public void Clear() => _buf.Clear();
}

public static class Cmd
{
    public const byte PrintStart = 0x01, PageStart = 0x03, SetPageSize = 0x13, PrintQuantity = 0x15,
        RfidInfo = 0x1A, PrintClear = 0x20, SetDensity = 0x21, SetLabelType = 0x23, PrinterInfo = 0x40,
        EmptyRow = 0x84, BitmapRow = 0x85, CheckLine = 0x86, PrintStatus = 0xA3, StatusData = 0xA5, Connect = 0xC1,
        Heartbeat = 0xDC, PageEnd = 0xE3, PrintEnd = 0xF3;

    public const byte NotSupported = 0x00, PrintError = 0xDB, PageIndex = 0xE0;

    /// <summary>The reply IDs that answer a request.</summary>
    public static byte[] Replies(byte command, byte firstData) => command switch
    {
        PrintStart => [0x02],
        PageStart => [0x04],
        SetPageSize => [0x14],
        PrintQuantity => [0x16],
        RfidInfo => [0x1B],
        PrintClear => [0x30],
        SetDensity => [0x31],
        SetLabelType => [0x33],
        PrinterInfo => [(byte)(0x40 + firstData)],
        CheckLine => [0xD3],
        PrintStatus => [0xB3],
        StatusData => [0xB5],
        Connect => [0xC2],
        Heartbeat => [0xDD, 0xDE, 0xDF, 0xD9],
        PageEnd => [0xE4],
        PrintEnd => [0xF4],
        _ => throw new ArgumentOutOfRangeException(nameof(command)),
    };
}
