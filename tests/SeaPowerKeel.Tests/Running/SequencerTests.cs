using System.Collections.Generic;
using System.Linq;
using SeaPowerKeel.Reporting;
using SeaPowerKeel.Running;
using Xunit;
using static SeaPowerKeel.Tests.Fakes;

namespace SeaPowerKeel.Tests.Running;

public class SequencerTests
{
    private readonly List<string> steps = new();

    private Sequencer New(List<PluginEntry> order) => new()
    {
        Prepare = p => steps.Add("prepare " + p.Guid),
        Start = p => { steps.Add("start " + p.Guid); p.State = PluginState.Running; },
        Replan = () => order.Where(p => p.State == PluginState.Pending).ToList(),
    };

    [Fact]
    public void Every_mod_is_prepared_before_any_starts()
    {
        var order = new List<PluginEntry> { Plugin("a"), Plugin("b") };

        New(order).Run(order).ToList();

        Assert.Equal(new[] { "prepare a", "prepare b", "start a", "start b" }, steps);
    }

    [Fact]
    public void Each_step_yields_once_so_the_game_gets_a_frame()
    {
        var order = new List<PluginEntry> { Plugin("a"), Plugin("b"), Plugin("c") };

        Assert.Equal(6, New(order).Run(order).Count());
    }

    [Fact]
    public void A_mod_that_failed_to_prepare_does_not_start()
    {
        var order = new List<PluginEntry> { Plugin("a"), Plugin("b") };
        Sequencer s = New(order);
        s.Prepare = p => { if (p.Guid == "a") p.Stop(PluginState.Failed, "load failed"); };

        s.Run(order).ToList();

        Assert.Equal(new[] { "start b" }, steps);
        Assert.Equal(1, s.StartedCount);
    }

    [Fact]
    public void Starting_counts_only_the_mods_still_waiting()
    {
        var order = new List<PluginEntry> { Plugin("a"), Plugin("b"), Plugin("c") };
        Sequencer s = New(order);
        s.Prepare = p => { if (p.Guid == "b") p.Stop(PluginState.Failed, "load failed"); };
        var seen = new List<(string, int, int)>();
        s.Starting = (p, i, n) => seen.Add((p.Guid, i, n));

        s.Run(order).ToList();

        Assert.Equal(new[] { ("a", 1, 2), ("c", 2, 2) }, seen);
    }

    [Fact]
    public void Anchor_chain_mods_left_to_anchor_chain_are_not_started()
    {
        PluginEntry ac = Plugin("ac", kind: PluginKind.AnchorChain);
        var order = new List<PluginEntry> { Plugin("plain"), ac };
        Sequencer s = New(order);
        s.HandOver = _ =>
        {
            ac.State = PluginState.LeftToAnchorChain;
            return true;
        };

        s.Run(order).ToList();

        Assert.DoesNotContain("start ac", steps);
        Assert.Contains("start plain", steps);
    }
}
