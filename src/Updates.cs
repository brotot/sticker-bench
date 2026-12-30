using System.Net.Http;
using System.Text;
using System.Text.Json;
using StickerBench.Printer;

namespace StickerBench;

/// <summary>Asks whether there's a newer app or printer firmware. Being offline is never an error.</summary>
public sealed class Updates(HttpMessageHandler? handler = null)
{
    public const string Repo = "https://github.com/brotot/sticker-bench";
    private const string LatestApp = "https://api.github.com/repos/brotot/sticker-bench/releases/latest";
    private const string LatestFirmware = "https://print.niimbot.com/api/firmware/machineCascadeDetail";
    private readonly HttpClient _http = new(handler ?? new HttpClientHandler()) { Timeout = TimeSpan.FromSeconds(8) };

    /// <summary>The newer app version, or null when this one is current or GitHub can't be reached.</summary>
    public async Task<Version?> NewerAppAsync(Version current)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, LatestApp);
        request.Headers.TryAddWithoutValidation("User-Agent", "StickerBench");
        return await AskAsync(request, root => Text(root, "tag_name")?.TrimStart('v')) is { } v && v > current ? v : null;
    }

    /// <summary>Firmware newer than what's in the printer. Only the model and its version are sent.</summary>
    public async Task<Version?> NewerFirmwareAsync(PrinterModel model, Version current)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, LatestFirmware);
        request.Headers.TryAddWithoutValidation("niimbot-user-agent", "AppVersionName/999.0.0");
        request.Content = new StringContent(JsonSerializer.Serialize(new { machineName = model.CloudName, firmVersion = Firmware.Show(current) }), Encoding.UTF8, "application/json");
        var found = await AskAsync(request, root => root.TryGetProperty("data", out var d) ? Text(d, "version") : null);
        return found is not null && found.Major == current.Major && found > current ? found : null; // another major is for other hardware
    }

    private async Task<Version?> AskAsync(HttpRequestMessage request, Func<JsonElement, string?> read)
    {
        try
        {
            using var response = await _http.SendAsync(request);
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return doc.RootElement.ValueKind == JsonValueKind.Object && Version.TryParse(read(doc.RootElement), out var v) ? v : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { return null; }
    }

    private static string? Text(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
