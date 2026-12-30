using System.IO;
using System.Text.Json;

namespace StickerBench;

/// <summary>Remembers the printer, print choices and the label being worked on between runs.</summary>
public sealed class AppSettings
{
    public string? PrinterName { get; set; }
    public ulong PrinterAddress { get; set; }
    /// <summary>The last printer's model, so its label sizes are offered before it connects.</summary>
    public int ModelId { get; set; }
    public int Protocol { get; set; }
    public bool CheckForUpdates { get; set; } = true;
    public int Density { get; set; } = 2;
    public string? LastLabel { get; set; }

    private static string Roaming => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    internal static string Folder => Path.Combine(Roaming, "Sticker Bench");
    private static string FilePath => Path.Combine(Folder, "settings.json");

    public static AppSettings Load()
    {
        CarryOver(Path.Combine(Roaming, "Label Maker"), Folder); // the app's name before 1.4
        try { return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    /// <summary>Copies the files a renamed app left behind, unless it already has its own.</summary>
    internal static void CarryOver(string from, string to)
    {
        try
        {
            if (!Directory.Exists(from) || File.Exists(Path.Combine(to, "settings.json"))) return;
            Directory.CreateDirectory(to);
            foreach (var file in Directory.GetFiles(from, "*.json"))
                if (!File.Exists(Path.Combine(to, Path.GetFileName(file)))) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this));
            File.Move(temp, FilePath, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // losing preferences shouldn't stop work
    }
}
