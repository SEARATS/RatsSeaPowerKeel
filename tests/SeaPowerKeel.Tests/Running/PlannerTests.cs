using System.Collections.Generic;
using System.Linq;
using SeaPowerKeel.Discovery;
using SeaPowerKeel.Reporting;
using SeaPowerKeel.Running;
using Xunit;
using static SeaPowerKeel.Tests.Fakes;

namespace SeaPowerKeel.Tests.Running;

public class PlannerTests
{
    private static List<PluginEntry> Plan(List<PluginEntry> all, ISet<string> elsewhere = null, ISet<string> disabled = null, string process = "Sea Power") =>
        Planner.Plan(all, elsewhere ?? None(), disabled ?? None(), process);

    private static string[] Guids(IEnumerable<PluginEntry> order) => order.Select(p => p.Guid).ToArray();

    [Fact]
    public void Without_dependencies_the_mod_list_order_is_kept()
    {
        var all = new List<PluginEntry> { Plugin("c", 2), Plugin("a", 0), Plugin("b", 1) };

        Assert.Equal(new[] { "a", "b", "c" }, Guids(Plan(all)));
    }

    [Fact]
    public void A_dependency_starts_before_its_user_even_when_lower_in_the_list()
    {
        var all = new List<PluginEntry> { Plugin("user", 0).Needs("lib"), Plugin("lib", 1) };

        Assert.Equal(new[] { "lib", "user" }, Guids(Plan(all)));
    }

    [Fact]
    public void Load_before_puts_the_named_plugin_after()
    {
        PluginEntry early = Plugin("early", 1);
        early.LoadBefore.Add("late");
        var all = new List<PluginEntry> { Plugin("late", 0), early };

        Assert.Equal(new[] { "early", "late" }, Guids(Plan(all)));
    }

    [Fact]
    public void A_missing_hard_dependency_keeps_the_mod_out_and_says_which()
    {
        PluginEntry user = Plugin("user").Needs("lib");

        List<PluginEntry> order = Plan(new List<PluginEntry> { user });

        Assert.Empty(order);
        Assert.Equal(PluginState.NotStarted, user.State);
        Assert.Contains("lib", user.Reason);
    }

    [Fact]
    public void A_missing_soft_dependency_does_not_stop_the_mod()
    {
        PluginEntry user = Plugin("user").Needs("lib", hard: false);

        Assert.Equal(new[] { "user" }, Guids(Plan(new List<PluginEntry> { user })));
    }

    [Fact]
    public void A_dependency_that_is_too_old_keeps_the_mod_out_with_both_versions()
    {
        PluginEntry user = Plugin("user").Needs("lib", min: "2.0");
        var all = new List<PluginEntry> { user, Plugin("lib", version: "1.5") };

        Plan(all);

        Assert.Equal(PluginState.NotStarted, user.State);
        Assert.Contains("2.0", user.Reason);
        Assert.Contains("1.5", user.Reason);
    }

    [Fact]
    public void The_upper_bound_of_a_range_is_inclusive()
    {
        PluginEntry user = Plugin("user").Needs("lib", min: "1.0", max: "2.0");
        var all = new List<PluginEntry> { user, Plugin("lib", version: "2.0") };

        Assert.Equal(new[] { "lib", "user" }, Guids(Plan(all)));
    }

    [Fact]
    public void A_dropped_mod_takes_the_mods_that_need_it_along()
    {
        PluginEntry top = Plugin("top", 0).Needs("middle");
        PluginEntry middle = Plugin("middle", 1).Needs("missing");
        var all = new List<PluginEntry> { top, middle };

        Plan(all);

        Assert.Equal(PluginState.NotStarted, middle.State);
        Assert.Equal(PluginState.NotStarted, top.State);
        Assert.Contains("does not start", top.Reason);
    }

    [Fact]
    public void Of_two_copies_the_newest_runs()
    {
        PluginEntry old = Plugin("mod", 0, "1.0");
        PluginEntry fresh = Plugin("mod", 1, "1.2");

        List<PluginEntry> order = Plan(new List<PluginEntry> { old, fresh });

        Assert.Same(fresh, order.Single());
        Assert.Equal(PluginState.Skipped, old.State);
    }

    [Fact]
    public void Of_two_copies_of_one_version_the_higher_in_the_list_runs()
    {
        PluginEntry high = Plugin("mod", 0);
        PluginEntry low = Plugin("mod", 5);

        Assert.Same(high, Plan(new List<PluginEntry> { low, high }).Single());
    }

    [Fact]
    public void A_plugin_without_an_id_does_not_start()
    {
        PluginEntry p = Plugin("");

        Plan(new List<PluginEntry> { p });

        Assert.Equal(PluginState.NotStarted, p.State);
    }

    [Fact]
    public void Plugins_running_elsewhere_or_switched_off_are_skipped()
    {
        PluginEntry elsewhere = Plugin("a");
        PluginEntry off = Plugin("b");

        Plan(new List<PluginEntry> { elsewhere, off }, new HashSet<string> { "a" }, new HashSet<string> { "b" });

        Assert.Equal(PluginState.Skipped, elsewhere.State);
        Assert.Equal(PluginState.Skipped, off.State);
    }

    [Fact]
    public void A_dependency_running_elsewhere_counts_as_met()
    {
        PluginEntry user = Plugin("user").Needs("lib");

        Assert.Single(Plan(new List<PluginEntry> { user }, new HashSet<string> { "lib" }));
    }

    [Theory]
    [InlineData("Sea Power.exe", true)]
    [InlineData("sea power", true)]
    [InlineData("OtherGame.exe", false)]
    public void A_process_filter_matches_with_or_without_exe(string process, bool starts)
    {
        PluginEntry p = Plugin("mod");
        p.Processes.Add(process);

        Plan(new List<PluginEntry> { p });

        Assert.Equal(starts ? PluginState.Pending : PluginState.Skipped, p.State);
    }

    [Fact]
    public void An_incompatible_mod_that_is_present_keeps_the_mod_out()
    {
        PluginEntry p = Plugin("mod", 0);
        p.Incompatible.Add("rival");
        var all = new List<PluginEntry> { p, Plugin("rival", 1) };

        Plan(all);

        Assert.Equal(PluginState.NotStarted, p.State);
    }

    [Fact]
    public void An_anchor_chain_incompatibility_with_an_absent_mod_starts_with_a_warning()
    {
        PluginEntry p = Plugin("mod", kind: PluginKind.AnchorChain);
        p.Incompatible.Add("absent");

        Assert.Single(Plan(new List<PluginEntry> { p }));
        Assert.Contains(p.Warnings, w => w.Contains("[ACIncompatibility]"));
    }

    [Fact]
    public void A_cycle_starts_in_mod_list_order_with_a_warning()
    {
        PluginEntry a = Plugin("a", 0);
        PluginEntry b = Plugin("b", 1);
        a.LoadBefore.Add("b");
        b.LoadBefore.Add("a");

        Assert.Equal(new[] { "a", "b" }, Guids(Plan(new List<PluginEntry> { b, a })));
        Assert.Contains(a.Warnings, w => w.Contains("circular"));
    }

    [Fact]
    public void A_dependency_on_a_backup_entry_is_met_by_the_main_entry()
    {
        PluginEntry lib = Plugin("lib.ac", 1);
        lib.AlsoKnownAs.Add("lib.bepinex");
        PluginEntry user = Plugin("user", 0).Needs("lib.bepinex");

        Assert.Equal(new[] { "lib.ac", "user" }, Guids(Plan(new List<PluginEntry> { user, lib })));
    }

    [Fact]
    public void Load_order_warning_names_a_dependency_lower_in_the_mods_menu()
    {
        ModFolder userFolder = Folder("user", order: 0);
        ModFolder libFolder = Folder("lib", order: 1);
        PluginEntry user = Plugin("user", folder: userFolder).Needs("lib");
        PluginEntry lib = Plugin("lib", folder: libFolder);
        user.State = lib.State = PluginState.Running;

        Planner.UpdateLoadOrderWarnings(new[] { user, lib }, new[] { userFolder, libFolder });

        Assert.Contains("lib", user.LoadOrderWarning);
        Assert.Null(lib.LoadOrderWarning);
    }
}
