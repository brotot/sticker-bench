using System.IO;
using System.Reflection;

namespace StickerBench;

public sealed record Release(string Version, string Date, IReadOnlyList<string> Changes)
{
    public string Heading => $"Version {Version}";
}

/// <summary>The app's version and the CHANGELOG.md built into it.</summary>
public static class Changelog
{
    public static string Version { get; } = typeof(Changelog).Assembly.GetName().Version!.ToString(3);

    public static IReadOnlyList<Release> Releases { get; } = Load();

    private static List<Release> Load()
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("CHANGELOG.md")!;
        return Parse(new StreamReader(s).ReadToEnd());
    }

    internal static List<Release> Parse(string text)
    {
        var all = new List<Release>();
        foreach (var line in text.Split('\n').Select(l => l.TrimEnd()))
        {
            if (line.StartsWith("## "))
            {
                var parts = line[3..].Split(" - ", 2);
                all.Add(new Release(parts[0].Trim(), parts.Length > 1 ? parts[1].Trim() : "", new List<string>()));
            }
            else if (line.StartsWith("- ") && all.Count > 0) ((List<string>)all[^1].Changes).Add(line[2..]);
        }
        return all;
    }
}
