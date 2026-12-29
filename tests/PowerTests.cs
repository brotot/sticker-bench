using StickerBench.Printer;
using Xunit;

namespace StickerBench.Tests;

public class PowerTests
{
    // Read every two seconds from a D11 while its charger was removed (about 20 s in) and put back (about 55 s in).
    private static readonly int[] Recorded = [8004, 8004, 8004, 8004, 8004, 8004, 8004, 8004, 8004, 8004, 8004, 7990, 7948, 7910, 7896, 7892, 7892, 7892, 7892,
        7888, 7882, 7882, 7882, 7882, 7882, 7882, 7885, 7917, 7959, 7974, 7981, 7983, 7983, 7991];
    private static readonly DateTime Start = new(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 0)]
    [InlineData(2, 1)]
    [InlineData(3, 2)]
    public void Follows_a_real_unplug_and_replug(int every, int from)
    {
        var w = new PowerWatcher();
        var seen = new List<bool?>();
        for (var i = from; i < Recorded.Length; i += every)
        {
            w.Add(Start.AddSeconds(i * 2), Recorded[i]);
            if (seen.Count == 0 || seen[^1] != w.PluggedIn) seen.Add(w.PluggedIn);
        }
        Assert.Equal([null, false, true], seen);
    }

    [Fact]
    public void Noise_and_slow_drain_say_nothing()
    {
        var w = new PowerWatcher();
        for (var i = 0; i < 2000; i++) w.Add(Start.AddSeconds(i * 3), 8000 - i / 4 + i % 3 * 5);
        Assert.Null(w.PluggedIn);
    }

    [Fact]
    public void The_dip_from_printing_is_ignored()
    {
        var w = new PowerWatcher();
        w.Add(Start, 7900);
        w.Printed(Start.AddSeconds(5));
        for (var s = 6; s < 60; s += 3) w.Add(Start.AddSeconds(s), 7700 + s * 3);
        for (var s = 66; s < 120; s += 3) w.Add(Start.AddSeconds(s), 7895);
        Assert.Null(w.PluggedIn);
    }

    [Fact]
    public void Unplugging_during_a_print_or_a_gap_is_not_reported_as_plugged_in()
    {
        foreach (var print in new[] { true, false })
        {
            var w = new PowerWatcher();
            w.Add(Start, 7880);
            w.Add(Start.AddSeconds(3), 7990);
            Assert.True(w.PluggedIn);
            if (print) { w.Printed(Start.AddSeconds(5)); w.Printed(Start.AddSeconds(9)); }
            w.Add(Start.AddSeconds(300), 7870);
            Assert.Null(w.PluggedIn);
        }
    }

    [Fact]
    public async Task The_client_reads_the_voltage()
    {
        var f = new FakePrinter { Millivolts = 7882 };
        await using var c = new NiimbotClient(f);
        await c.InitializeAsync();
        await c.RefreshPowerAsync();
        Assert.Null(c.State!.PluggedIn);
        f.Millivolts = 7974;
        await c.RefreshPowerAsync();
        Assert.True(c.State!.PluggedIn);
        f.Millivolts = 7892;
        await c.RefreshPowerAsync();
        Assert.False(c.State!.PluggedIn);
    }
}
