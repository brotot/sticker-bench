namespace StickerBench.Printer;

/// <summary>Which command sequence a printer expects. Firmware generations differ.</summary>
public enum PrintSequence { D11V1, D110, B1, V4, H1S, B21V1, B21L2B }

/// <param name="HeadDots">Dots across the print head.</param>
public sealed record PrinterModel(string Name, int Dpi, int HeadDots, int MaxDensity, PrintSequence Sequence)
{
    public int Id { get; init; }
    public int Protocol { get; init; }
    /// <summary>Labels leave the printer sideways, so their long side runs along the roll.</summary>
    public bool Lengthwise { get; init; }
    /// <summary>What NIIMBOT's firmware lookup calls this printer.</summary>
    public string CloudName { get; init; } = Name;
    /// <summary>Major firmware versions seen on this printer. See <see cref="Firmware.Read"/>.</summary>
    public int[] Majors { get; init; } = [];

    public double DotsPerMm => Dpi == 300 ? 11.81 : 8;
    public double HeadMm => HeadDots / DotsPerMm;
    /// <summary>The widest roll that goes in, a little more than the head covers.</summary>
    public double MaxAcross => HeadMm + 3;
    public bool Tested => Id == 512;

    public static readonly PrinterModel D11 = Find(512, 1)!;

    /// <summary>Model table follows the open-source niimbluelib project (MIT) and its list of printers people have tested.</summary>
    public static PrinterModel? Find(int id, int protocol)
    {
        PrinterModel Narrow(string name, int dpi, int dots, int density, PrintSequence s, params int[] majors) =>
            new(name, dpi, dots, density, s) { Lengthwise = true, Majors = majors };
        PrinterModel Wide(string name, int dpi, int dots, PrintSequence s, params int[] majors) => new(name, dpi, dots, 5, s) { Majors = majors };
        var model = id switch
        {
            512 => Narrow("D11", 203, 96, 3, protocol is 1 or 2 ? PrintSequence.D110 : PrintSequence.D11V1, 1, 2, 3, 9, 21),
            514 => Narrow("D11S", 203, 96, 3, PrintSequence.D11V1),
            528 => Narrow("D11_H", 300, 144, 5, PrintSequence.V4, 4),
            531 => Narrow("D11 Pro", 300, 144, 5, PrintSequence.V4) with { CloudName = "D11_Pro" },
            2304 or 2305 => Narrow("D110", 203, 96, 3, PrintSequence.D110, 13),
            2320 => Narrow("D110_M", 203, 96, 5, protocol >= 4 ? PrintSequence.V4 : PrintSequence.B1, 4),
            2560 => Narrow("D101", 203, 192, 3, protocol >= 4 ? PrintSequence.V4 : PrintSequence.B1, 9),
            3586 => Narrow("N1", 203, 96, 3, PrintSequence.B1, 3),
            4352 => Narrow("H1S", 203, 96, 3, PrintSequence.H1S),
            4096 => Wide("B1", 203, 384, PrintSequence.B1, 3, 5),
            4097 => Wide("B1 Pro", 300, 576, PrintSequence.V4, 2),
            768 => Wide("B21", 203, 384, PrintSequence.B21V1),
            769 => Wide("B21-L2B", 203, 384, PrintSequence.B21L2B),
            771 => Wide("B21-C2B", 203, 384, PrintSequence.B21V1),
            775 => Wide("B21-C2B", 203, 384, PrintSequence.B1, 40),
            776 => Wide("B21S-C2B", 203, 384, PrintSequence.D110),
            777 => Wide("B21S", 203, 384, PrintSequence.D110),
            785 => Wide("B21 Pro", 300, 576, PrintSequence.V4, 2, 3) with { CloudName = "B21_Pro" },
            4608 => Wide("M2_H", 300, 576, PrintSequence.B1, 1),
            272 => Wide("B3S_P", 203, 576, PrintSequence.B1, 3),
            6656 => Wide("B4", 203, 832, PrintSequence.B1, 1),
            _ => null,
        };
        return model is null ? null : model with { Id = id, Protocol = protocol };
    }
}

public sealed class PrinterException(string message, Exception? inner = null) : Exception(message, inner)
{
    public static PrinterException FromCode(int code) => new(code switch
    {
        1 => "The printer's cover is open. Close it and print again.",
        2 or 8 => "The printer is out of labels, or the roll isn't seated properly.",
        3 => "The printer's battery is too low to print. Charge it and try again.",
        4 => "The printer reports a battery problem.",
        5 => "Printing was cancelled on the printer.",
        6 => "The printer rejected the label data.",
        7 => "The print head is too hot. Let it cool for a few minutes.",
        9 => "The printer is busy. Try again in a moment.",
        10 or 12 => "The printer reports a print head problem.",
        11 => "The printer is too cold to print.",
        16 or 17 or 28 => "The printer doesn't accept this label roll.",
        _ => $"The printer reported error {code}.",
    });
}
