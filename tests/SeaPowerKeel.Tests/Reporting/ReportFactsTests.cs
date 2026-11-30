using System;
using System.IO;
using SeaPowerKeel.Reporting;
using Xunit;

namespace SeaPowerKeel.Tests.Reporting;

public class ReportFactsTests
{
    [Theory]
    [InlineData("Sea Power 0.9.1-261112 - 3D globe map", "0.9.1-261112")]
    [InlineData("Sea Power 0.9.1-261112b - 3D globe map", "0.9.1-261112b")]
    public void The_build_is_matched_whole_with_its_letter(string text, string build)
    {
        Assert.Equal(build, ReportFacts.Build.Match(text).Value);
    }

    [Fact]
    public void A_given_build_wins_over_report_and_log()
    {
        string game = ReportFacts.Game("0.9.3-261116", "Sea Power 0.9.1-261112", "0.9.2-261113");

        Assert.Equal("0.9.3-261116", game);
    }

    [Fact]
    public void A_given_text_with_a_build_inside_gives_just_the_build()
    {
        Assert.Equal("0.9.3-261116", ReportFacts.Game("Sea Power 0.9.3-261116 beta", null, null));
    }

    [Fact]
    public void Without_a_given_build_the_first_line_of_the_report_is_read()
    {
        string game = ReportFacts.Game("?", "Keel on Sea Power 0.9.1-261112\n0.9.9-999999", "0.9.2-261113");

        Assert.Equal("0.9.1-261112", game);
    }

    [Fact]
    public void Without_a_build_in_the_report_the_log_is_read()
    {
        Assert.Equal("0.9.2-261113", ReportFacts.Game(null, "no build here\n0.9.9-999999", "start 0.9.2-261113"));
    }

    [Fact]
    public void With_no_build_anywhere_the_given_text_is_kept()
    {
        Assert.Equal("?", ReportFacts.Game("?", "", ""));
        Assert.Equal("", ReportFacts.Game(null, null, null));
    }

    [Fact]
    public void Summary_gives_the_counts_and_the_names_of_problem_mods()
    {
        string report = "Header\n17 running, 1 failed\nNote: x\n\n[FAILED] Beta 1.2 (b) - folder\n[RUNNING] Fine 1.0 (f) - folder\n[ERRORS] Gamma 2.0 (g) - folder";

        Assert.Equal("17 running, 1 failed: Beta 1.2, Gamma 2.0", ReportFacts.Summary(report));
    }

    [Fact]
    public void Summary_finds_the_counts_line_below_a_longer_header()
    {
        string report = "Header\nEuromod setup: ok\n3 running\n[FAILED] Beta 1.2 (b)";

        Assert.Equal("3 running: Beta 1.2", ReportFacts.Summary(report));
    }

    [Fact]
    public void Summary_names_a_problem_mod_once_and_at_most_six()
    {
        string lines = "";
        for (int i = 0; i < 8; i++)
            lines += $"[FAILED] Mod{i} 1.0 (m{i})\n";
        string report = "Header\n1 running\n" + lines + "[FAILED] Mod0 1.0 (m0)\n";

        Assert.Equal("1 running: Mod0 1.0, Mod1 1.0, Mod2 1.0, Mod3 1.0, Mod4 1.0, Mod5 1.0", ReportFacts.Summary(report));
    }

    [Fact]
    public void Summary_is_cut_at_300_characters()
    {
        string report = "Header\n1 running\n[FAILED] " + new string('x', 400) + " (g)";

        string summary = ReportFacts.Summary(report);

        Assert.Equal(300, summary.Length);
        Assert.EndsWith("...", summary);
    }

    [Fact]
    public void Summary_of_no_report_is_empty()
    {
        Assert.Equal("", ReportFacts.Summary(null));
    }

    [Fact]
    public void Read_takes_game_and_summary_from_the_files_of_a_BepInEx_folder()
    {
        string dir = Path.Combine(Path.GetTempPath(), "keel-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, KeelNames.ReportFile), "Sea Power 0.9.3-261116\n2 running, 1 failed\n\n[FAILED] Beta 1.0 (b)\n");

            (string game, string summary) = ReportFacts.Read(dir, null);

            Assert.Equal("0.9.3-261116", game);
            Assert.Equal("2 running, 1 failed: Beta 1.0", summary);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Read_without_the_files_gives_empty_strings()
    {
        (string game, string summary) = ReportFacts.Read(Path.Combine(Path.GetTempPath(), "keel-no-such-" + Guid.NewGuid().ToString("N")), null);

        Assert.Equal("", game);
        Assert.Equal("", summary);
    }
}
