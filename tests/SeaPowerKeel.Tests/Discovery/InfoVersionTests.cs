using System;
using System.IO;
using SeaPowerKeel.Discovery;
using Xunit;

namespace SeaPowerKeel.Tests.Discovery;

public class InfoVersionTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "keel-infoversion-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, true);
    }

    private static string[] Ini(string body) => ("[Language_en]\nName=X\n[Compatibility]\n;comment\n" + body).Split('\n');

    private static bool Off(string body, string game = "0.8.7") => InfoVersion.Mismatch(Ini(body), game) != null;

    [Theory]
    [InlineData("ExactVersion=0.8.7", false)]
    [InlineData("ExactVersion=0.8.6", true)]
    [InlineData("ApproximateVersion=0.8.4", false)]
    [InlineData("ApproximateVersion=0.8.7", false)]
    [InlineData("ApproximateVersion=0.8.9", true)]
    [InlineData("ApproximateVersion=0.7.9", true)]
    [InlineData("ExcludeVersions=0.8.5, 0.8.7", true)]
    [InlineData("ExcludeVersions=0.8.5, 0.8.6", false)]
    public void Exact_approximate_and_excluded_versions_follow_the_games_rule(string line, bool flagged)
    {
        Assert.Equal(flagged, Off(line));
    }

    [Theory]
    [InlineData("GreaterThanVersion=0.8.7", true)]
    [InlineData("GreaterThanVersion=0.8.6", false)]
    [InlineData("GreaterThanEqualToVersion=0.8.7", false)]
    [InlineData("GreaterThanEqualToVersion=0.8.8", true)]
    [InlineData("LessThanVersion=0.8.7", true)]
    [InlineData("LessThanVersion=0.8.8", false)]
    [InlineData("LessThanEqualToVersion=0.8.7", false)]
    [InlineData("LessThanEqualToVersion=0.8.6", true)]
    public void A_bound_counts_equal_only_on_its_or_equal_key(string line, bool flagged)
    {
        Assert.Equal(flagged, Off(line));
    }

    [Theory]
    [InlineData("0.9.3-261116", false)]
    [InlineData("0.10.0", true)]
    [InlineData("0.8.7", true)]
    public void The_range_mods_ship_with_accepts_the_current_game_and_not_the_next_minor(string game, bool flagged)
    {
        string range = "GreaterThanEqualToVersion=0.9.0\nLessThanVersion=0.10.0";

        Assert.Equal(flagged, Off(range, game));
    }

    [Fact]
    public void The_strict_key_wins_over_its_or_equal_twin()
    {
        Assert.True(Off("GreaterThanVersion=0.8.7\nGreaterThanEqualToVersion=0.8.7"));
    }

    [Fact]
    public void Exact_decides_before_the_exclude_list()
    {
        Assert.False(Off("ExactVersion=0.8.7\nExcludeVersions=0.8.7"));
    }

    [Fact]
    public void A_fitting_lower_bound_does_not_hide_a_failing_upper_bound()
    {
        Assert.True(Off("GreaterThanEqualToVersion=0.8.0\nLessThanVersion=0.8.7"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("ApproximateVersion=nonsense")]
    [InlineData("ExactVersion=")]
    [InlineData("OtherKey=0.1.0")]
    public void No_readable_statement_gives_no_verdict(string body)
    {
        Assert.False(Off(body));
    }

    [Fact]
    public void An_unreadable_game_version_gives_no_verdict()
    {
        Assert.Null(InfoVersion.Mismatch(Ini("ExactVersion=0.1.0"), "not-a-version"));
        Assert.Null(InfoVersion.Mismatch(Ini("ExactVersion=0.1.0"), null));
    }

    [Fact]
    public void Only_the_compatibility_section_counts()
    {
        Assert.Null(InfoVersion.Mismatch(new[] { "[Other]", "ExactVersion=0.1.0" }, "0.8.7"));
    }

    [Fact]
    public void Section_and_key_names_ignore_case_and_blanks()
    {
        string[] lines = { "[compatibility]", "  ExactVersion = 0.1.0  " };

        Assert.NotNull(InfoVersion.Mismatch(lines, "0.8.7"));
    }

    [Fact]
    public void Comment_lines_are_skipped()
    {
        Assert.Null(InfoVersion.Mismatch(new[] { "[Compatibility]", ";ExactVersion=0.1.0", "#ExactVersion=0.1.0" }, "0.8.7"));
    }

    [Fact]
    public void The_sentence_names_the_stated_version_and_the_game()
    {
        string text = InfoVersion.Mismatch(Ini("ApproximateVersion=0.7.9"), "0.8.7");

        Assert.Contains("about 0.7.9", text);
        Assert.Contains("0.8.7", text);
    }

    [Theory]
    [InlineData("GreaterThanVersion=0.9.0", "newer than 0.9.0")]
    [InlineData("GreaterThanEqualToVersion=0.9.0", "0.9.0 or newer")]
    [InlineData("LessThanVersion=0.8.0", "older than 0.8.0")]
    [InlineData("LessThanEqualToVersion=0.8.0", "0.8.0 or older")]
    public void A_failing_bound_is_worded_for_its_side(string line, string words)
    {
        Assert.Contains(words, InfoVersion.Mismatch(Ini(line), "0.8.7"));
    }

    [Fact]
    public void A_missing_folder_or_file_gives_no_verdict()
    {
        Assert.Null(InfoVersion.MismatchInFolder(folder, "0.8.7"));
        Assert.Null(InfoVersion.MismatchInFolder(null, "0.8.7"));
    }

    [Fact]
    public void A_folder_with_a_failing_info_ini_is_flagged()
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "_info.ini"), "[Compatibility]\nLessThanVersion=0.8.0\n");

        Assert.NotNull(InfoVersion.MismatchInFolder(folder, "0.8.7"));
    }

    [Theory]
    [InlineData("1.2.3", 1, 2, 3)]
    [InlineData("v1.2", 1, 2, 0)]
    [InlineData("0.9.3-261116", 0, 9, 3)]
    public void Number_reads_the_leading_version_and_pads_a_missing_patch(string text, int major, int minor, int patch)
    {
        Assert.Equal(new Version(major, minor, patch), InfoVersion.Number(text));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1")]
    [InlineData("99999999999.1.1")]
    public void Number_is_null_for_text_that_is_no_version(string text)
    {
        Assert.Null(InfoVersion.Number(text));
    }
}
