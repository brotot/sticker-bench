using System.IO;
using System.Text.Json;

namespace LabelMaker;

/// <summary>Remembers the printer, print choices and the label being worked on between runs.</summary>
public sealed class AppSettings
{
    public string? PrinterName { get; set; }
    public ulong PrinterAddress { get; set; }
    public int Density { get; set; } = 2;
    public string? LastLabel { get; set; }

    internal static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Label Maker");
    private static string FilePath => Path.Combine(Folder, "settings.json");

    public static AppSettings Load()
    {
        try { return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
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
