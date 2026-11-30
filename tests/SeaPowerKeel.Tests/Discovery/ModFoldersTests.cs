using System.Linq;
using SeaPowerKeel.Discovery;
using Xunit;

namespace SeaPowerKeel.Tests.Discovery;

public class ModFoldersTests
{
    [Theory]
    [InlineData(@"C:\Games\Mods\Radio", @"C:\Games\Mods\Radio")]
    [InlineData(@"C:\Games\Mods\Radio", "C:/Games/Mods/Radio")]
    [InlineData(@"C:\Games\Mods\Radio", @"c:\games\MODS\radio")]
    [InlineData(@"C:\Games\Mods\Radio", @"C:\Games\Mods\Radio\")]
    [InlineData(@"C:\Games\Mods\Radio", "C:/Games/Mods/Radio/")]
    [InlineData(@"C:\Games\Mods\Radio", @"C:\Games\Mods\..\Mods\Radio")]
    public void The_same_folder_written_differently_is_the_same_path(string a, string b)
    {
        Assert.True(ModFolders.SamePath(a, b));
        Assert.True(ModFolders.SamePath(b, a));
    }

    [Theory]
    [InlineData(@"C:\Games\Mods\Radio", @"C:\Games\Mods\Radio2")]
    [InlineData(@"C:\Games\Mods\Radio", @"C:\Games\Mods")]
    [InlineData(@"C:\Games\Mods\Radio", @"D:\Games\Mods\Radio")]
    public void Different_folders_are_not_the_same_path(string a, string b)
    {
        Assert.False(ModFolders.SamePath(a, b));
    }

    [Fact]
    public void A_missing_path_is_never_the_same()
    {
        Assert.False(ModFolders.SamePath(null, @"C:\x"));
        Assert.False(ModFolders.SamePath(@"C:\x", null));
        Assert.False(ModFolders.SamePath(null, null));
    }

    [Fact]
    public void A_local_folder_is_labelled_with_its_name()
    {
        var folder = new ModFolder { Path = @"Z:\none", Name = "SeaPowerRadio" };

        Assert.Equal("SeaPowerRadio", folder.Label);
    }

    [Fact]
    public void A_workshop_item_without_a_name_is_labelled_with_its_id()
    {
        using var temp = new TempFolder();
        var folder = new ModFolder { Path = temp.Path, Name = "3840000000", SteamId = 3840000000 };

        Assert.Equal("Workshop 3840000000", folder.Label);
    }

    [Fact]
    public void A_workshop_item_is_labelled_with_its_title_and_id()
    {
        using var temp = new TempFolder();
        temp.Write("_info.ini", "[Language_en]\nName=R.A.T.S. Radio\n");
        var folder = new ModFolder { Path = temp.Path, Name = "12", SteamId = 12 };

        Assert.Equal("R.A.T.S. Radio (Workshop 12)", folder.Label);
    }

    [Fact]
    public void The_english_name_wins_over_an_earlier_other_language()
    {
        using var temp = new TempFolder();
        temp.Write("_info.ini", "[Language_de]\nName=Funk\n[Language_en]\nName=Radio\n");

        Assert.Equal("Radio", ModFolder.ReadTitle(temp.Path));
    }

    [Fact]
    public void Without_an_english_section_the_first_name_is_the_title()
    {
        using var temp = new TempFolder();
        temp.Write("_info.ini", "[General]\nName=First\n[Language_de]\nName=Funk\n");

        Assert.Equal("First", ModFolder.ReadTitle(temp.Path));
    }

    [Fact]
    public void An_empty_name_is_skipped()
    {
        using var temp = new TempFolder();
        temp.Write("_info.ini", "[Language_en]\nName=\n[General]\nName=Second\n");

        Assert.Equal("Second", ModFolder.ReadTitle(temp.Path));
    }

    [Fact]
    public void A_title_is_read_the_same_with_a_byte_order_mark()
    {
        using var plain = new TempFolder();
        using var marked = new TempFolder();
        plain.Write("_info.ini", "[Language_en]\nName=Radio\n");
        marked.Write("_info.ini", "[Language_en]\nName=Radio\n", bom: true);

        Assert.Equal("Radio", ModFolder.ReadTitle(plain.Path));
        Assert.Equal(ModFolder.ReadTitle(plain.Path), ModFolder.ReadTitle(marked.Path));
    }

    [Fact]
    public void A_folder_without_an_info_file_has_no_title_and_no_lines()
    {
        using var temp = new TempFolder();
        var folder = new ModFolder { Path = temp.Path, Name = "x" };

        Assert.Null(ModFolder.ReadTitle(temp.Path));
        Assert.Equal("", folder.Title);
        Assert.Empty(folder.InfoLines);
    }

    [Fact]
    public void Info_lines_are_the_lines_of_the_info_file()
    {
        using var temp = new TempFolder();
        temp.Write("_info.ini", "[Keel]\nRequires=1, a, B\n");
        var folder = new ModFolder { Path = temp.Path, Name = "x" };

        Assert.Equal(new[] { "[Keel]", "Requires=1, a, B" }, folder.InfoLines.ToArray());
    }

    [Fact]
    public void A_folder_that_does_not_exist_reads_as_empty_not_as_an_error()
    {
        var folder = new ModFolder { Path = @"Z:\no\such\folder", Name = "x" };

        Assert.Empty(folder.InfoLines);
        Assert.Null(ModFolder.ReadTitle(folder.Path));
    }

    [Fact]
    public void Find_file_returns_the_top_file_then_one_level_below_but_not_deeper()
    {
        using var temp = new TempFolder();
        temp.Write("Mod.dll", "");
        temp.Write("sub/Mod.dll", "");
        temp.Write("sub/deeper/Mod.dll", "");

        string[] found = ModFolders.FindFile(temp.Path, "Mod.dll").ToArray();

        Assert.Equal(2, found.Length);
        Assert.True(ModFolders.SamePath(System.IO.Path.Combine(temp.Path, "Mod.dll"), found[0]));
        Assert.True(ModFolders.SamePath(System.IO.Path.Combine(temp.Path, "sub", "Mod.dll"), found[1]));
    }

    [Fact]
    public void Find_file_in_a_missing_folder_finds_nothing()
    {
        Assert.Empty(ModFolders.FindFile(@"Z:\no\such\folder", "Mod.dll"));
    }
}
