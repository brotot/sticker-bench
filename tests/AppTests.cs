using System.IO;
using Xunit;

namespace StickerBench.Tests;

public class AppTests
{
    [Fact]
    public void The_changelog_starts_with_this_version()
    {
        Assert.Equal(Changelog.Version, Changelog.Releases[0].Version);
        Assert.Equal(Changelog.Releases.OrderByDescending(r => Version.Parse(r.Version)), Changelog.Releases);
        Assert.All(Changelog.Releases, r =>
        {
            Assert.True(DateOnly.TryParseExact(r.Date, "yyyy-MM-dd", out _));
            Assert.NotEmpty(r.Changes);
        });
    }

    [Fact]
    public void Settings_from_the_old_name_carry_over_once()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            string old = Path.Combine(root.FullName, "old"), now = Path.Combine(root.FullName, "new");
            AppSettings.CarryOver(old, now);
            Assert.False(Directory.Exists(now));

            Directory.CreateDirectory(old);
            File.WriteAllText(Path.Combine(old, "settings.json"), "mine");
            File.WriteAllText(Path.Combine(old, "rolls.json"), "rolls");
            AppSettings.CarryOver(old, now);
            Assert.Equal("mine", File.ReadAllText(Path.Combine(now, "settings.json")));
            Assert.Equal("rolls", File.ReadAllText(Path.Combine(now, "rolls.json")));

            File.WriteAllText(Path.Combine(now, "settings.json"), "newer");
            AppSettings.CarryOver(old, now);
            Assert.Equal("newer", File.ReadAllText(Path.Combine(now, "settings.json")));
            Assert.True(File.Exists(Path.Combine(old, "settings.json")));
        }
        finally { root.Delete(true); }
    }
}
