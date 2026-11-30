using System.IO;
using SeaPowerKeel.Discovery;
using Xunit;

namespace SeaPowerKeel.Tests.Discovery;

public class ModListTests
{
    [Fact]
    public void Switching_off_a_folder_changes_only_its_line()
    {
        string settings = "Mod1Directory=A,True,0\r\nMod2Directory=B,True,11\r\nOther=1\r\n";

        string result = ModList.SwitchOff(settings, "B");

        Assert.Equal("Mod1Directory=A,True,0\r\nMod2Directory=B,False,11\r\nOther=1\r\n", result);
    }

    [Fact]
    public void A_folder_that_is_already_off_stays_off()
    {
        string settings = "Mod1Directory=A,False,0";

        Assert.Equal(settings, ModList.SwitchOff(settings, "A"));
    }

    [Fact]
    public void A_folder_that_is_not_in_the_list_leaves_the_text_unchanged()
    {
        string settings = "Mod1Directory=A,True,0\nMod2Directory=B,True,0";

        Assert.Equal(settings, ModList.SwitchOff(settings, "C"));
    }

    [Fact]
    public void Folder_names_match_whole_not_by_prefix()
    {
        string settings = "Mod1Directory=Radio2,True,0\nMod2Directory=Radio,True,0";

        string result = ModList.SwitchOff(settings, "Radio");

        Assert.Equal("Mod1Directory=Radio2,True,0\nMod2Directory=Radio,False,0", result);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void The_line_ending_of_the_file_is_kept(string newline)
    {
        string settings = "[LoadOrder]" + newline + "Mod1Directory=A,True,5" + newline + "Mod2Directory=B,True,6" + newline;

        string result = ModList.SwitchOff(settings, "A");

        Assert.Equal("[LoadOrder]" + newline + "Mod1Directory=A,False,5" + newline + "Mod2Directory=B,True,6" + newline, result);
    }

    [Fact]
    public void The_number_of_mod_files_and_other_keys_are_not_touched()
    {
        // The game reads only NumberOfModFiles entries: switching off must not change the count or other sections.
        string settings = "[LoadOrder]\nNumberOfModFiles=2\nMod1Directory=A,True,0\nMod2Directory=B,True,0\n[Audio]\nVolume=3\n";

        string result = ModList.SwitchOff(settings, "A");

        Assert.Equal("[LoadOrder]\nNumberOfModFiles=2\nMod1Directory=A,False,0\nMod2Directory=B,True,0\n[Audio]\nVolume=3\n", result);
    }

    [Fact]
    public void A_line_with_an_empty_steam_id_part_is_still_switched_off()
    {
        Assert.Equal("Mod1Directory=A,False,", ModList.SwitchOff("Mod1Directory=A,True,", "A"));
    }

    [Fact]
    public void Pack_off_switches_the_folder_off_and_removes_the_request_file()
    {
        using var temp = new TempFolder();
        string settings = temp.Write("usersettings.ini", "Mod1Directory=77,True,77\nMod2Directory=88,True,88\n");
        temp.Write(KeelNames.PackOffFile, "77\n");

        string folder = ModList.ApplyPackOff(temp.Path, settings);

        Assert.Equal("77", folder);
        Assert.Equal("Mod1Directory=77,False,77\nMod2Directory=88,True,88\n", File.ReadAllText(settings));
        Assert.False(File.Exists(Path.Combine(temp.Path, KeelNames.PackOffFile)));
    }

    [Fact]
    public void Pack_off_without_a_request_file_does_nothing()
    {
        using var temp = new TempFolder();
        string settings = temp.Write("usersettings.ini", "Mod1Directory=77,True,77");

        Assert.Null(ModList.ApplyPackOff(temp.Path, settings));
        Assert.Equal("Mod1Directory=77,True,77", File.ReadAllText(settings));
    }

    [Fact]
    public void Pack_off_with_an_empty_request_file_returns_null_and_still_removes_it()
    {
        using var temp = new TempFolder();
        string settings = temp.Write("usersettings.ini", "Mod1Directory=77,True,77");
        string request = temp.Write(KeelNames.PackOffFile, "  \n");

        Assert.Null(ModList.ApplyPackOff(temp.Path, settings));
        Assert.False(File.Exists(request));
        Assert.Equal("Mod1Directory=77,True,77", File.ReadAllText(settings));
    }

    [Fact]
    public void Pack_off_without_a_settings_file_returns_null()
    {
        using var temp = new TempFolder();
        temp.Write(KeelNames.PackOffFile, "77");

        Assert.Null(ModList.ApplyPackOff(temp.Path, Path.Combine(temp.Path, "usersettings.ini")));
    }
}
