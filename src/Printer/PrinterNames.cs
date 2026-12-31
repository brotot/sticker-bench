using System.Text.RegularExpressions;

namespace StickerBench.Printer;

/// <summary>Tells printers from other Bluetooth devices. The scanning itself is separate for Windows and Mac.</summary>
public static partial class PrinterFinder
{
    // The other names are short enough to match unrelated devices, so those need a serial number too.
    [GeneratedRegex(@"^(D1(1|10)([-_ SHMP]|$)|(D101|B1|B21|B3S|B4|M2|N1|H1S)(?=[-_ SPHC])[-_ A-Z0-9]*[0-9]{5}[A-Z0-9]*$)", RegexOptions.IgnoreCase)]
    private static partial Regex PrinterName();

    internal static bool LooksLikePrinter(string name) => PrinterName().IsMatch(name);
}
