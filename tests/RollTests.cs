using System.IO;
using System.Net;
using System.Net.Http;
using LabelMaker.Labels;
using Xunit;

namespace LabelMaker.Tests;

public class RollTests
{
    // Trimmed from the catalogue's real answers.
    private const string Cable = """{"data":{"isCable":true,"cableDirection":1,"cableLength":35,"height":12.5,"width":74,"inputAreas":[{"x":3.2},{"x":39.9}]},"code":1}""";
    private const string Plain = """{"data":{"isCable":false,"cableDirection":-1,"cableLength":0,"height":15,"width":30,"inputAreas":[{"x":1.7}]},"code":1}""";

    private const string RoundPair = """{"data":{"name":"TT14*28-220透明双排圆","isCable":false,"cableDirection":-1,"cableLength":0,"height":14,"width":28,"inputAreas":[{"x":1.96},{"x":16.473}]},"code":1}""";

    private sealed class Server(Func<HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<string> Sent { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken c)
        {
            Sent.Add(await r.Content!.ReadAsStringAsync(c));
            return answer();
        }
    }

    [Fact]
    public void Reads_cable_and_plain_sizes()
    {
        Assert.Equal(new LabelSize(74, 12.5, true, 35), RollCatalog.Parse(Cable));
        Assert.Equal(new LabelSize(30, 15), RollCatalog.Parse(Plain));
        Assert.Equal(new LabelSize(28, 14, Spot: 13.5), RollCatalog.Parse(RoundPair));
        LabelSize? Two(double length, double width, double x1, double x2) =>
            RollCatalog.Parse(System.Text.Json.JsonSerializer.Serialize(new { data = new { isCable = false, width = length, height = width, inputAreas = new[] { new { x = x1 }, new { x = x2 } } } }));
        Assert.Equal(new LabelSize(28, 14, Spot: 14), Two(28, 14, 3, 17));
        Assert.Equal(new LabelSize(50, 14, true), Two(50, 14, 5.6, 27));
        Assert.Equal(new LabelSize(75, 12, Side: 25), Two(75, 12, 5.2, 51.4));
        Assert.Equal(new LabelSize(80, 13, Side: 25), Two(80, 13, 1.1, 56));
        Assert.Equal(new LabelSize(22, 12), Two(22, 12, 0.3, 0.3));
        Assert.Equal(new LabelSize(40, 12), RollCatalog.Parse("""{"data":{"width":12,"height":40}}"""));
        foreach (var none in new[] { "[]", "{}", """{"data":null}""", """{"data":{"width":50,"height":80}}""" }) Assert.Null(RollCatalog.Parse(none));
    }

    [Fact]
    public async Task Asks_once_sends_only_the_code_and_remembers()
    {
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            var server = new Server(() => new(HttpStatusCode.OK) { Content = new StringContent(Plain) });
            var rolls = new RollCatalog(file, server);
            Assert.Equal(new LabelSize(30, 15), await rolls.FindAsync("555"));
            await rolls.FindAsync("555");
            Assert.Equal(["""{"oneCode":"555"}"""], server.Sent);

            var offline = new RollCatalog(file, new Server(() => throw new HttpRequestException()));
            Assert.Equal(new LabelSize(30, 15), await offline.FindAsync("555"));
            Assert.Null(await offline.FindAsync("556"));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task Every_d11_roll_is_built_in_and_every_shape_can_be_drawn()
    {
        Assert.True(RollCatalog.Sizes.Count > 20);
        Assert.Equal(RollCatalog.Sizes.Count, RollCatalog.Sizes.Select(s => s.ToString()).Distinct().Count());
        var rolls = new RollCatalog(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json"), new Server(() => throw new HttpRequestException()));
        Assert.Equal(new LabelSize(74, 12.5, true, 35), await rolls.FindAsync("092323006"));
        Assert.Equal(new LabelSize(30, 15), await rolls.FindAsync("02282280"));
        foreach (var from in RollCatalog.Sizes)
            foreach (var to in RollCatalog.Sizes)
            {
                var d = LabelDocument.Starter();
                d.Resize(from);
                Assert.Equal(from, d.Size);
                d.Resize(to);
                Assert.Equal(to, d.Size);
                var e = d.Elements[0];
                Assert.True(e.X >= 0 && e.Y >= 0 && e.X + e.Width <= d.SideLength * (d.Paired ? 1 : 2) + 0.05 && e.Y + e.Height <= d.Width + 0.05, $"{from} -> {to}");
            }
    }

    [Fact]
    public async Task Built_in_sizes_replace_older_saved_ones()
    {
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            File.WriteAllText(file, """{"07052201":{"Length":28,"Width":14,"Folded":false,"Tail":0}}""");
            Assert.Equal(new LabelSize(28, 14, Spot: 13.5), await new RollCatalog(file).FindAsync("07052201"));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task Bad_answers_and_codes_are_ignored()
    {
        var server = new Server(() => new(HttpStatusCode.OK) { Content = new StringContent("<html>") });
        var rolls = new RollCatalog(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json"), server);
        Assert.Null(await rolls.FindAsync("557"));
        Assert.Null(await rolls.FindAsync("a\"b"));
        Assert.Single(server.Sent);
    }
}
