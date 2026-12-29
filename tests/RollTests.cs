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
    public async Task Bad_answers_and_codes_are_ignored()
    {
        var server = new Server(() => new(HttpStatusCode.OK) { Content = new StringContent("<html>") });
        var rolls = new RollCatalog(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json"), server);
        Assert.Null(await rolls.FindAsync("557"));
        Assert.Null(await rolls.FindAsync("a\"b"));
        Assert.Single(server.Sent);
    }
}
