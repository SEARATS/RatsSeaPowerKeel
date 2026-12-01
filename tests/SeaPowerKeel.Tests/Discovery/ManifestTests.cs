using System.Collections.Generic;
using System.IO;
using SeaPowerKeel.Checks;
using SeaPowerKeel.Discovery;
using Xunit;

namespace SeaPowerKeel.Tests.Discovery;

public class ManifestTests
{
    private static readonly GameBuild Build = new("0.9.3-261116", null);

    private static string Dll(TempFolder temp, string relative) => Path.Combine(temp.Path, relative);

    private static Manifest Read(TempFolder temp, List<string> warnings = null) => Manifest.Read(temp.Path, (warnings ?? new()).Add);

    [Fact]
    public void A_folder_without_keel_ini_has_no_manifest()
    {
        using var temp = new TempFolder();

        Assert.Null(Read(temp));
    }

    [Fact]
    public void A_dll_with_a_matching_rule_is_accepted()
    {
        using var temp = new TempFolder();
        temp.Write(Manifest.FileName, "[GameVersions]\nMod.dll = 0.9.3-261116\n");

        Assert.Null(Read(temp).Mismatch(Dll(temp, "Mod.dll"), Build));
    }

    [Fact]
    public void A_dll_for_another_build_is_refused_naming_both_builds()
    {
        using var temp = new TempFolder();
        temp.Write(Manifest.FileName, "[GameVersions]\nMod.dll = 0.9.3-261123b\n");

        string reason = Read(temp).Mismatch(Dll(temp, "Mod.dll"), Build);

        Assert.Contains("0.9.3-261123b", reason);
        Assert.Contains("0.9.3-261116", reason);
    }

    [Fact]
    public void Any_one_of_several_rules_is_enough()
    {
        using var temp = new TempFolder();
        temp.Write(Manifest.FileName, "[GameVersions]\nMod.dll = >=0.9.4, 0.9.3\n");

        Assert.Null(Read(temp).Mismatch(Dll(temp, "Mod.dll"), Build));
    }

    [Fact]
    public void A_dll_the_manifest_does_not_list_is_accepted()
    {
        using var temp = new TempFolder();
        temp.Write(Manifest.FileName, "[GameVersions]\nMod.dll = 0.9.0\n");

        Assert.Null(Read(temp).Mismatch(Dll(temp, "Other.dll"), Build));
    }

    [Fact]
    public void A_rule_with_a_relative_path_matches_only_that_dll()
    {
        using var temp = new TempFolder();
        temp.Write(Manifest.FileName, "[GameVersions]\nvariants/Other.dll = 0.9.0\n");

        Assert.NotNull(Read(temp).Mismatch(Dll(temp, @"variants\Other.dll"), Build));
        Assert.Null(Read(temp).Mismatch(Dll(temp, "Other.dll"), Build));
    }

    [Fact]
    public void File_names_in_rules_ignore_case()
    {
        using var temp = new TempFolder();
        temp.Write(Manifest.FileName, "[GameVersions]\nmod.DLL = 0.9.0\n");

        Assert.NotNull(Read(temp).Mismatch(Dll(temp, "Mod.dll"), Build));
    }

    [Fact]
    public void A_byte_order_mark_does_not_change_how_the_file_reads()
    {
        // A BOM in front of the first section header must not make that header unreadable and drop its rules.
        const string text = "[GameVersions]\nMod.dll = 0.9.0\n";
        using var plain = new TempFolder();
        using var marked = new TempFolder();
        plain.Write(Manifest.FileName, text);
        marked.Write(Manifest.FileName, text, bom: true);

        string fromPlain = Read(plain).Mismatch(Dll(plain, "Mod.dll"), Build);
        string fromMarked = Read(marked).Mismatch(Dll(marked, "Mod.dll"), Build);

        Assert.NotNull(fromPlain);
        Assert.Equal(fromPlain, fromMarked);
    }

    [Fact]
    public void Comments_after_semicolon_or_hash_are_ignored()
    {
        using var temp = new TempFolder();
        temp.Write(Manifest.FileName, "; whole line\n[GameVersions] # section\nMod.dll = 0.9.3 ; this build\n# Other.dll = 0.1.0\n");

        Manifest manifest = Read(temp);

        Assert.Null(manifest.Mismatch(Dll(temp, "Mod.dll"), Build));
        Assert.Null(manifest.Mismatch(Dll(temp, "Other.dll"), Build));
    }

    [Fact]
    public void An_invalid_rule_is_reported_and_leaves_the_dll_without_a_valid_rule()
    {
        using var temp = new TempFolder();
        temp.Write(Manifest.FileName, "[GameVersions]\nBad.dll = >=bad\n");
        var warnings = new List<string>();

        Manifest manifest = Read(temp, warnings);

        Assert.Contains(warnings, w => w.Contains("invalid [GameVersions] rule for Bad.dll"));
        Assert.Contains("No valid game build rule", manifest.Mismatch(Dll(temp, "Bad.dll"), Build));
    }

    [Fact]
    public void A_flat_only_dll_is_excluded_by_the_legacy_keys_and_the_note_comes_once()
    {
        using var temp = new TempFolder();
        temp.Write(Manifest.FileName, "[Keel]\nflat = Flat.dll, Both.dll\nglobe = Both.dll\n");
        var warnings = new List<string>();

        Manifest manifest = Read(temp, warnings);

        Assert.Contains("Flat-map DLL excluded", manifest.Mismatch(Dll(temp, "Flat.dll"), Build));
        Assert.Null(manifest.Mismatch(Dll(temp, "Both.dll"), Build));
        Assert.Null(manifest.Mismatch(Dll(temp, "Unlisted.dll"), Build));
        Assert.Single(warnings, w => w.Contains("deprecated"));
    }

    [Fact]
    public void A_version_rule_wins_over_the_legacy_keys_for_the_same_dll()
    {
        using var temp = new TempFolder();
        temp.Write(Manifest.FileName, "[GameVersions]\nFlat.dll = 0.9.3\n[Keel]\nflat = Flat.dll\n");

        Assert.Null(Read(temp).Mismatch(Dll(temp, "Flat.dll"), Build));
    }

    [Fact]
    public void An_unknown_game_version_fails_a_version_rule_and_says_so()
    {
        using var temp = new TempFolder();
        temp.Write(Manifest.FileName, "[GameVersions]\nMod.dll = 0.9.3\n");

        string reason = Read(temp).Mismatch(Dll(temp, "Mod.dll"), new GameBuild(null, null));

        Assert.Contains("game version unavailable", reason);
    }

    [Theory]
    [InlineData("0.9.3", "0.9.3-261116", true)]
    [InlineData("0.9.3-261116", "0.9.3-261116", true)]
    [InlineData("0.9.3-261123b", "0.9.3-261116", false)]
    [InlineData(">=0.9.3", "0.9.4", true)]
    [InlineData(">=0.9.3", "0.9.2", false)]
    [InlineData(">0.9.3", "0.9.3", false)]
    [InlineData("<0.10.0", "0.9.9", true)]
    [InlineData("<0.9.3", "0.9.3", false)]
    [InlineData("<=0.9.3", "0.9.3", true)]
    [InlineData(">=0.9.3 <0.9.4", "0.9.3", true)]
    [InlineData(">=0.9.3 <0.9.4", "0.9.4", false)]
    public void Game_build_rules_accept_the_builds_they_describe(string rule, string running, bool accepted)
    {
        using var temp = new TempFolder();
        temp.Write(Manifest.FileName, $"[GameVersions]\nMod.dll = {rule}\n");

        string reason = Read(temp).Mismatch(Dll(temp, "Mod.dll"), new GameBuild(running, null));

        Assert.Equal(accepted, reason == null);
    }
}
