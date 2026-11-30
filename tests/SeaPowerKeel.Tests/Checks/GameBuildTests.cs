using System;
using System.IO;
using System.Security.Cryptography;
using SeaPowerKeel.Checks;
using Xunit;

namespace SeaPowerKeel.Tests.Checks;

public class GameBuildTests : IDisposable
{
    private readonly string managed = Path.Combine(Path.GetTempPath(), "keel-gamebuild-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(managed))
            Directory.Delete(managed, true);
    }

    private static GameBuild Build(string version) => new(version, "unused");

    private static bool Accepts(string rule, string version) => GameBuildRule.Parse(rule).Accepts(Build(version));

    [Theory]
    [InlineData("0.9.3", "0.9.3", false)]
    [InlineData("0.9.3-261116", "0.9.3", true)]
    [InlineData(" 0.9.3 ", "0.9.3", false)]
    [InlineData("0.9.3-beta.1", "0.9.3", true)]
    public void A_version_text_gives_its_release_and_whether_it_is_tagged(string text, string release, bool tagged)
    {
        Assert.Equal(new Version(release), GameBuild.ParseRelease(text.Trim(), out bool isTagged));
        Assert.Equal(tagged, isTagged);
        Assert.Equal(new Version(release), Build(text).Release);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0.9")]
    [InlineData("v0.9.3")]
    [InlineData("0.9.3-")]
    [InlineData("0.9.3.1")]
    [InlineData("abc")]
    public void Text_that_is_not_a_version_has_no_release(string text)
    {
        Assert.Null(GameBuild.ParseRelease(text, out _));
        Assert.Null(Build(text).Release);
    }

    [Fact]
    public void The_version_text_is_trimmed()
    {
        Assert.Equal("0.9.3", Build("  0.9.3\n").VersionText);
    }

    [Theory]
    [InlineData(">=0.9.0", "0.9.3-261116", true)]
    [InlineData(">=0.9.0", "0.8.7", false)]
    [InlineData(">0.9.3", "0.9.3", false)]
    [InlineData("<0.10.0", "0.9.3", true)]
    [InlineData("<0.10.0", "0.10.0", false)]
    [InlineData("<=0.9.3", "0.9.3", true)]
    [InlineData("0.9.3", "0.9.3-261116", true)]
    [InlineData("0.9.3", "0.9.4", false)]
    public void A_single_term_compares_the_release(string rule, string game, bool accepted)
    {
        Assert.Equal(accepted, Accepts(rule, game));
    }

    [Theory]
    [InlineData("0.9.3", true)]
    [InlineData("0.9.9", true)]
    [InlineData("0.8.9", false)]
    [InlineData("0.10.0", false)]
    public void Several_terms_must_all_hold(string game, bool accepted)
    {
        Assert.Equal(accepted, Accepts(">=0.9.0 <0.10.0", game));
    }

    [Fact]
    public void A_tagged_term_wants_exactly_that_version_text()
    {
        Assert.True(Accepts("0.9.3-261116", "0.9.3-261116"));
        Assert.True(Accepts("0.9.3-RC1", "0.9.3-rc1"));
        Assert.False(Accepts("0.9.3-261116", "0.9.3-261117"));
        Assert.False(Accepts("0.9.3-261116", "0.9.3"));
    }

    [Fact]
    public void A_game_without_a_readable_version_fits_no_version_rule()
    {
        Assert.False(Accepts("<1.0.0", null));
    }

    [Theory]
    [InlineData("")]
    [InlineData("nonsense")]
    [InlineData(">=")]
    [InlineData("=>0.9.0")]
    [InlineData(">=0.9.0 nonsense")]
    [InlineData(">=0.9.3-261116")]
    [InlineData("sha256:abc")]
    public void A_rule_that_cannot_be_read_is_null(string text)
    {
        Assert.Null(GameBuildRule.Parse(text));
    }

    [Fact]
    public void A_hash_rule_accepts_the_build_whose_game_dll_has_that_hash()
    {
        Directory.CreateDirectory(managed);
        byte[] content = { 1, 2, 3, 4 };
        File.WriteAllBytes(Path.Combine(managed, MethodSnapshot.AssemblyFile), content);
        string hash = Convert.ToHexString(SHA256.HashData(content));

        GameBuildRule rule = GameBuildRule.Parse("sha256:" + hash.ToLowerInvariant());

        Assert.True(rule.UsesHash);
        Assert.True(rule.Accepts(new GameBuild("0.9.3", managed)));
        Assert.True(rule.Accepts(new GameBuild(null, managed)));
    }

    [Fact]
    public void A_hash_rule_rejects_a_build_with_another_game_dll()
    {
        Directory.CreateDirectory(managed);
        File.WriteAllBytes(Path.Combine(managed, MethodSnapshot.AssemblyFile), new byte[] { 9 });

        GameBuildRule rule = GameBuildRule.Parse("sha256:" + new string('a', 64));

        Assert.False(rule.Accepts(new GameBuild("0.9.3", managed)));
    }

    [Fact]
    public void A_hash_rule_needs_exactly_64_hex_digits()
    {
        Assert.Null(GameBuildRule.Parse("sha256:" + new string('a', 63)));
        Assert.Null(GameBuildRule.Parse("sha256:" + new string('g', 64)));
        Assert.NotNull(GameBuildRule.Parse("SHA256:" + new string('A', 64)));
    }
}
