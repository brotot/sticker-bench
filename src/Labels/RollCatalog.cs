using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace LabelMaker.Labels;

/// <summary>A label's shape. Folded labels have two equal sides along their length; the tail wraps a cable and isn't printed.</summary>
public sealed record LabelSize(double Length, double Width, bool Folded = false, double Tail = 0)
{
    public override string ToString() => Folded ? $"Cable label, {Length / 2:0.#} × {Width:0.#} mm" : $"{Length:0.#} × {Width:0.#} mm";
}

/// <summary>
/// Finds a roll's label size from the product code on its chip. The printer doesn't report sizes, so this asks
/// NIIMBOT's catalogue, as the phone app does. Only the product code is sent, and answers are kept for offline use.
/// </summary>
public sealed class RollCatalog(string cacheFile, HttpMessageHandler? handler = null)
{
    private const string Url = "https://print.niimbot.com/api/template/getCloudTemplateByOneCode";
    private readonly HttpClient _http = new(handler ?? new HttpClientHandler()) { Timeout = TimeSpan.FromSeconds(8) };
    private readonly ConcurrentDictionary<string, LabelSize> _known = Load(cacheFile);

    public static RollCatalog Default { get; } = new(Path.Combine(AppSettings.Folder, "rolls.json"));

    private static ConcurrentDictionary<string, LabelSize> Load(string file)
    {
        var known = new ConcurrentDictionary<string, LabelSize> { ["092323006"] = new(74, 12.5, true, 35), ["02282280"] = new(30, 15) };
        try
        {
            foreach (var (code, size) in JsonSerializer.Deserialize<Dictionary<string, LabelSize>>(File.ReadAllText(file)) ?? [])
                if (size is not null && Fits(size)) known[code] = size;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        return known;
    }

    /// <summary>Null when the roll isn't known or the catalogue can't be reached.</summary>
    public async Task<LabelSize?> FindAsync(string code)
    {
        if (_known.TryGetValue(code, out var size)) return size;
        if (code.Length is 0 or > 32 || !code.All(char.IsAsciiLetterOrDigit)) return null;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Url);
            request.Headers.TryAddWithoutValidation("niimbot-user-agent", "AppVersionName/999.0.0");
            request.Content = new StringContent(JsonSerializer.Serialize(new { oneCode = code }), Encoding.UTF8, "application/json");
            using var response = await _http.SendAsync(request);
            response.EnsureSuccessStatusCode();
            size = Parse(await response.Content.ReadAsStringAsync());
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { return null; }
        if (size is null) return null;
        _known[code] = size;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cacheFile)!);
            File.WriteAllText(cacheFile, JsonSerializer.Serialize(_known));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return size;
    }

    internal static LabelSize? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("data", out var d) || d.ValueKind != JsonValueKind.Object) return null;
        double Number(string name) => d.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
        var cable = d.TryGetProperty("isCable", out var c) && c.ValueKind == JsonValueKind.True;
        var folded = cable && d.TryGetProperty("inputAreas", out var areas) && areas.ValueKind == JsonValueKind.Array && areas.GetArrayLength() == 2;
        var size = new LabelSize(Number("width"), Number("height"), folded, cable && Number("cableDirection") == 1 ? Number("cableLength") : 0);
        return Fits(size) ? size : null;
    }

    private static bool Fits(LabelSize s) =>
        s.Length is >= LabelDocument.MinLength and <= LabelDocument.MaxLength && s.Width is >= LabelDocument.MinWidth and <= LabelDocument.MaxWidth && s.Tail is >= 0 and <= 200;
}
