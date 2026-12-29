namespace StickerBench.Printer;

/// <summary>Which command sequence a printer expects. Firmware generations differ.</summary>
public enum PrintSequence { D11V1, D110, B1, V4 }

public sealed record PrinterModel(string Name, int Dpi, int HeadDots, int MaxDensity, PrintSequence Sequence)
{
    public double DotsPerMm => Dpi == 300 ? 11.81 : 8;
    public static readonly PrinterModel D11 = new("D11", 203, 96, 3, PrintSequence.D110);

    /// <summary>Model table follows the open-source niimbluelib project (MIT).</summary>
    public static PrinterModel? Find(int id, int protocol) => id switch
    {
        512 => D11 with { Sequence = protocol is 1 or 2 ? PrintSequence.D110 : PrintSequence.D11V1 },
        514 => new("D11S", 203, 96, 3, PrintSequence.D11V1),
        528 => new("D11_H", 300, 144, 5, PrintSequence.V4),
        531 => new("D11 Pro", 300, 144, 5, PrintSequence.V4),
        2304 or 2305 => new("D110", 203, 96, 3, PrintSequence.D110),
        2320 => new("D110_M", 203, 96, 5, protocol >= 4 ? PrintSequence.V4 : PrintSequence.B1),
        _ => null,
    };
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
