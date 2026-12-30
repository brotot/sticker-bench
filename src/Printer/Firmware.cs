namespace StickerBench.Printer;

public static class Firmware
{
    /// <summary>Early D110_M firmware has been reported to leave the printer permanently dead. 4.23 is what NIIMBOT offers those printers.</summary>
    private static readonly Version SafeD110M = new(4, 23);

    /// <summary>
    /// Printers send 5.26 either as the bytes 5, 26 or as the number 526, without saying which. The major versions
    /// known for the model settle it. Null when they don't, because a wrong version is worse than none.
    /// </summary>
    public static Version? Read(byte[] d, int[] majors)
    {
        if (d.Length != 2) return null;
        var number = d[0] << 8 | d[1];
        var found = new List<Version>();
        if (d[0] > 0 && d[1] < 100) found.Add(new(d[0], d[1]));
        if (number >= 100) found.Add(new(number / 100, number % 100));
        if (majors.Length > 0) found.RemoveAll(v => !majors.Contains(v.Major));
        return found.Distinct().Count() == 1 ? found[0] : null;
    }

    public static string Show(Version v) => $"{v.Major}.{v.Minor:00}";

    /// <summary>Whether printing should wait for a firmware update. An unreadable version counts as old.</summary>
    public static bool Risky(PrinterModel model, Version? firmware) => model.Name == "D110_M" && (firmware is null || firmware < SafeD110M);
}
