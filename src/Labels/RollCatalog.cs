using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using StickerBench.Printer;

namespace StickerBench.Labels;

/// <summary>A label's shape. Folded labels have two equal sides along their length; the tail wraps a cable and isn't printed.
/// Spot is the diameter of each sticker on a pair of round ones, and Pitch the distance between their centres.
/// Side is the length of each end on jewelry tags, which have a thin strip between two ends.
/// Upright labels leave the printer top first.</summary>
public sealed record LabelSize(double Length, double Width, bool Folded = false, double Tail = 0, double Spot = 0, double Side = 0, double Pitch = 0, bool Upright = false)
{
    /// <summary>Measured on a printed roll (07052201). The catalogue's own spacing of 14.5 mm put text 0.45 mm off centre.</summary>
    public static readonly LabelSize RoundPair = new(28, 14, Spot: 13, Pitch: 13.6);

    public override string ToString() => Spot > 0 ? $"Two round labels, {Spot:0.#} mm" : Folded ? $"{(Tail > 0 ? "Cable label" : "Folding tag")}, {Length / 2:0.#} × {Width:0.#} mm"
        : Side > 0 ? $"Jewelry tag, {Side:0.#} × {Width:0.#} mm ends" : $"{Length:0.#} × {Width:0.#} mm";
}

/// <summary>
/// Finds a roll's label size from the product code on its chip. The printer doesn't report sizes. Rolls that NIIMBOT
/// lists for the D11 are built in (d11-rolls.json); for others this asks its catalogue, as the phone app does. Only the
/// product code is sent, and answers are kept for offline use.
/// </summary>
public sealed class RollCatalog(string cacheFile, HttpMessageHandler? handler = null)
{
    private const string Url = "https://print.niimbot.com/api/template/getCloudTemplateByOneCode";
    private readonly HttpClient _http = new(handler ?? new HttpClientHandler()) { Timeout = TimeSpan.FromSeconds(8) };
    private readonly ConcurrentDictionary<string, LabelSize> _known = Load(cacheFile);

    private sealed record Rolls(LabelSize Size, string[] Codes);
    private static readonly Rolls[] BuiltIn = ReadBuiltIn();

    /// <summary>Every label shape that fits the D11: plain ones first, by width and length.</summary>
    public static IReadOnlyList<LabelSize> Sizes { get; } = [.. BuiltIn.Select(r => r.Size)];

    // Other printers use the sizes NIIMBOT lists for them. Labels too long to fit across the roll are fed sideways.
    private static readonly LabelSize[] ForD101 = [new(20, 20), new(30, 20), new(40, 20), new(25, 25), new(30, 25), new(40, 25), new(50, 25), new(60, 25)];
    private static readonly LabelSize[] ForWide =
    [
        new(20, 10, Upright: true), new(30, 20, Upright: true), new(30, 30, Upright: true), new(30, 40, Upright: true), new(40, 20, Upright: true),
        new(40, 30, Upright: true), new(40, 40, Upright: true), new(40, 60, Upright: true), new(50, 20, Upright: true), new(50, 25, Upright: true),
        new(50, 30, Upright: true), new(50, 40, Upright: true), new(50, 50, Upright: true), new(50, 70, Upright: true), new(50, 80, Upright: true),
        new(60, 40), new(80, 50),
    ];
    private static readonly LabelSize[] ForB4 = [new(100, 70, Upright: true), new(100, 80, Upright: true), new(100, 100, Upright: true), new(100, 150, Upright: true)];

    /// <summary>The labels to offer for a printer.</summary>
    public static IReadOnlyList<LabelSize> SizesFor(PrinterModel model) =>
        model.Lengthwise ? model.HeadMm > 20 ? [.. Sizes, .. ForD101] : Sizes : model.HeadMm > 100 ? [.. ForWide, .. ForB4] : ForWide;

    /// <summary>A plain label of any size, turned sideways when it's too long to go across the printer.</summary>
    public static LabelSize Plain(double length, double width, PrinterModel model) => new(length, width, Upright: !model.Lengthwise && length <= model.MaxAcross);

    // Must stay below BuiltIn, which it reads when created.
    public static RollCatalog Default { get; } = new(Path.Combine(AppSettings.Folder, "rolls.json"));

    private static Rolls[] ReadBuiltIn()
    {
        using var file = typeof(RollCatalog).Assembly.GetManifestResourceStream("d11-rolls.json")!;
        return JsonSerializer.Deserialize<Rolls[]>(file)!;
    }

    private static ConcurrentDictionary<string, LabelSize> Load(string file)
    {
        var known = new ConcurrentDictionary<string, LabelSize>(BuiltIn.SelectMany(r => r.Codes, (r, code) => KeyValuePair.Create(code, r.Size)));
        try
        {
            foreach (var (code, size) in JsonSerializer.Deserialize<Dictionary<string, LabelSize>>(File.ReadAllText(file)) ?? [])
                if (size is not null && Fits(size)) known.TryAdd(code, size); // built-in sizes win over older saved answers
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        return known;
    }

    /// <summary>Null when the roll isn't known or the catalogue can't be reached.</summary>
    public async Task<LabelSize?> FindAsync(string code, PrinterModel? model = null)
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
            size = Parse(await response.Content.ReadAsStringAsync(), model);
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

    internal static LabelSize? Parse(string json, PrinterModel? model = null)
    {
        model ??= PrinterModel.D11;
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("data", out var d) || d.ValueKind != JsonValueKind.Object) return null;
        double Number(string name) => d.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
        var cable = d.TryGetProperty("isCable", out var c) && c.ValueKind == JsonValueKind.True;
        double length = Number("width"), width = Number("height");
        // The catalogue says how far a label is turned on its roll: 90 or 270 when it lies sideways.
        bool? sideways = d.TryGetProperty("rotate", out var t) && t.ValueKind == JsonValueKind.Number ? t.GetDouble() is 90 or 270 : null;
        var upright = !model.Lengthwise && !(sideways ?? length > model.MaxAcross);
        // Narrow printers always take labels sideways, so one that's listed upright is read turned.
        var turn = model.Lengthwise && (width > model.MaxAcross || (sideways == false && length <= model.MaxAcross));
        if (turn) (length, width) = (width, length);
        var axis = turn ? "y" : "x";
        var areas = d.TryGetProperty("inputAreas", out var a) && a.ValueKind == JsonValueKind.Array ? a.GetArrayLength() : 0;
        var size = new LabelSize(length, width, Upright: upright);
        if (cable) size = size with { Folded = areas != 1 && !(areas == 2 && Start(a[0], axis) == Start(a[1], axis) && Start(a[0], axis) is not null), Tail = Number("cableDirection") == 1 ? Number("cableLength") : 0 };
        else if (areas == 2 && Start(a[0], axis) is { } first && Start(a[1], axis) is { } second)
        {
            // The catalogue doesn't name shapes, but where the two areas sit tells them apart.
            var apart = Math.Abs(second - first);
            var round = length == 2 * width && apart >= length / 2 - 0.1;
            if (round && !upright && (length, width) == (LabelSize.RoundPair.Length, LabelSize.RoundPair.Width)) size = LabelSize.RoundPair;
            else if (round) size = size with { Spot = Math.Min(Math.Round((length - apart) * 2) / 2, width) };
            else if (apart > 0.6 * length) size = size with { Side = Math.Min(25, Math.Round(length / 3, 1)) };
            else if (apart > 0.4 * length) size = size with { Folded = true };
        }
        return Fits(size) && (upright ? length : width) <= model.MaxAcross ? size : null;
    }

    private static double? Start(JsonElement area, string axis) =>
        area.ValueKind == JsonValueKind.Object && area.TryGetProperty(axis, out var x) && x.ValueKind == JsonValueKind.Number ? x.GetDouble() : null;

    private static bool Fits(LabelSize s) =>
        s.Length is >= LabelDocument.MinLength and <= LabelDocument.MaxLength && s.Width is >= LabelDocument.MinWidth and <= LabelDocument.MaxWidth && s.Tail is >= 0 and <= 200;
}
