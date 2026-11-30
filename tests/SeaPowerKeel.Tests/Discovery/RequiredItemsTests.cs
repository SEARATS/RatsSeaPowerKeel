using System.Collections.Generic;
using System.Linq;
using SeaPowerKeel.Discovery;
using Xunit;

namespace SeaPowerKeel.Tests.Discovery;

public class RequiredItemsTests
{
    private static RequiredItem Item(ulong id) => new() { WorkshopId = id, PluginId = "p" + id, Name = "Item " + id };

    private static ModFolder Entry(string name, bool enabled, ulong steamId = 0) =>
        new() { Path = name, Name = name, SteamId = steamId, Enabled = enabled };

    [Fact]
    public void A_requires_line_names_the_id_the_plugin_and_the_name()
    {
        List<RequiredItem> items = RequiredItems.InInfoIni("[Keel]\nRequires=3840000000, dev.x.lib, The Lib\n");

        RequiredItem item = Assert.Single(items);
        Assert.Equal(3840000000UL, item.WorkshopId);
        Assert.Equal("dev.x.lib", item.PluginId);
        Assert.Equal("The Lib", item.Name);
        Assert.Equal("steam://url/CommunityFilePage/3840000000", item.PageUrl);
    }

    [Fact]
    public void Without_a_name_the_plugin_id_is_the_name()
    {
        RequiredItem item = Assert.Single(RequiredItems.InInfoIni("[Keel]\nRequires=5, dev.y.lib\n"));

        Assert.Equal("dev.y.lib", item.Name);
    }

    [Fact]
    public void A_name_may_contain_commas()
    {
        RequiredItem item = Assert.Single(RequiredItems.InInfoIni("[Keel]\nRequires=5, a.b, Radio, the big one\n"));

        Assert.Equal("Radio, the big one", item.Name);
    }

    [Fact]
    public void Numbered_keys_in_any_case_and_comments_are_accepted()
    {
        List<RequiredItem> items = RequiredItems.InInfoIni(
            "[keel]\nRequires=1, a.a, A ; comment\nrequires2 = 2,b.b\nREQUIRES10=3, c.c # note\n");

        Assert.Equal(new ulong[] { 1, 2, 3 }, items.Select(i => i.WorkshopId).ToArray());
        Assert.Equal("A", items[0].Name);
        Assert.Equal("c.c", items[2].Name);
    }

    [Theory]
    [InlineData("[Language_en]\nRequires=9, not.here, Wrong section\n")]
    [InlineData("[Keel]\nRequires=0, zero.id, Zero\n")]
    [InlineData("[Keel]\nRequires=abc, bad.id, Bad\n")]
    [InlineData("[Keel]\nRequires=5\n")]
    [InlineData("[Keel]\nRequires=5, , Empty plugin\n")]
    [InlineData("[Keel]\nRequiresMore=6, a.b, C\n")]
    [InlineData("[Keel]\n=7, a.b, No key\n")]
    [InlineData("")]
    public void Lines_that_do_not_name_an_item_are_skipped(string infoIni)
    {
        Assert.Empty(RequiredItems.InInfoIni(infoIni));
    }

    [Fact]
    public void No_text_means_no_items()
    {
        Assert.Empty(RequiredItems.InInfoIni(null));
    }

    [Fact]
    public void Windows_line_endings_read_the_same()
    {
        List<RequiredItem> items = RequiredItems.InInfoIni("[Keel]\r\nRequires=1, a.a, A\r\nRequires2=2, b.b, B\r\n");

        Assert.Equal(new[] { "A", "B" }, items.Select(i => i.Name).ToArray());
    }

    [Fact]
    public void The_keel_section_ends_at_the_next_section()
    {
        List<RequiredItem> items = RequiredItems.InInfoIni("[Keel]\nRequires=1, a.a, A\n[General]\nRequires=2, b.b, B\n");

        Assert.Equal(new ulong[] { 1 }, items.Select(i => i.WorkshopId).ToArray());
    }

    [Fact]
    public void A_folder_with_an_info_file_names_its_items()
    {
        using var temp = new TempFolder();
        temp.Write("_info.ini", "[Keel]\nRequires=1, a.a, A\n");

        Assert.Single(RequiredItems.OfFolder(temp.Path));
    }

    [Fact]
    public void A_byte_order_mark_does_not_hide_the_keel_section()
    {
        using var temp = new TempFolder();
        temp.Write("_info.ini", "[Keel]\nRequires=1, a.a, A\n", bom: true);

        Assert.Single(RequiredItems.OfFolder(temp.Path));
    }

    [Fact]
    public void A_folder_without_an_info_file_or_a_missing_folder_has_no_items()
    {
        using var temp = new TempFolder();

        Assert.Empty(RequiredItems.OfFolder(temp.Path));
        Assert.Empty(RequiredItems.OfFolder(@"Z:\no\such\folder"));
        Assert.Empty(RequiredItems.OfFolder(null));
    }

    [Fact]
    public void An_item_that_is_off_is_switched_on_when_a_mod_that_is_on_needs_it()
    {
        ModFolder mod = Entry("mod", true);
        ModFolder needed = Entry("77", false, 77);
        ModFolder unrelated = Entry("88", false, 88);

        List<ModFolder> result = RequiredItems.ToSwitchOn(new[] { mod, needed, unrelated }, f => f == mod ? new[] { Item(77) } : new RequiredItem[0]);

        Assert.Same(needed, Assert.Single(result));
    }

    [Fact]
    public void A_mod_that_is_off_switches_nothing_on()
    {
        ModFolder mod = Entry("mod", false);
        ModFolder needed = Entry("77", false, 77);

        Assert.Empty(RequiredItems.ToSwitchOn(new[] { mod, needed }, f => f == mod ? new[] { Item(77) } : new RequiredItem[0]));
    }

    [Fact]
    public void An_item_that_is_already_on_is_left_alone()
    {
        ModFolder mod = Entry("mod", true);
        ModFolder needed = Entry("77", true, 77);

        Assert.Empty(RequiredItems.ToSwitchOn(new[] { mod, needed }, f => f == mod ? new[] { Item(77) } : new RequiredItem[0]));
    }

    [Fact]
    public void A_local_folder_is_never_switched_on_as_an_item()
    {
        ModFolder mod = Entry("mod", true);
        ModFolder local = Entry("77", false);

        Assert.Empty(RequiredItems.ToSwitchOn(new[] { mod, local }, f => f == mod ? new[] { Item(77) } : new RequiredItem[0]));
    }

    [Fact]
    public void Switching_on_with_nothing_off_does_not_need_the_game()
    {
        var listed = new List<ModFolder> { Entry("mod", true), Entry("77", true, 77) };

        List<ModFolder> result = RequiredItems.SwitchOn(listed, _ => { }, _ => { });

        Assert.Empty(result);
    }
}
