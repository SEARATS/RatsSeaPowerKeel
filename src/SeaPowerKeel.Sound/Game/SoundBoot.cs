using System.Linq;
using System.Text;
using SeaPowerKeel.Sound.Observing;
using SeaPowerKeel.UI;
using UnityEngine;

namespace SeaPowerKeel.Sound.Game;

/// <summary>Keel calls <see cref="Start"/> before any mod (Parts.Start): Keel Sound's object, its hooks, its report and options.</summary>
internal static class SoundBoot
{
    internal static void Start()
    {
        var catalogue = new Catalogue();
        catalogue.Resolve();
        var go = new GameObject("Keel Sound");
        Object.DontDestroyOnLoad(go);
        SoundHost host = go.AddComponent<SoundHost>();
        host.Begin(catalogue);

        KeelSound.Sounds.Wanted = pattern =>
        {
            catalogue.Need(pattern);
            SoundHost.Registry.Recheck();    // loops tagged before are watched now
        };
        SoundRules.Changed = SoundHost.Registry.Recheck;
        SoundRules.Wire(catalogue.Need);
        SoundExtras.Start(KeelSound.Buses.Config, catalogue);
        KeelSound.Events.Handlers.Wanted = catalogue.Need;
        KeelSound.Buses.Handlers.Wanted = _ => catalogue.Need(ScreenHooks.Buses);
        foreach (string pattern in KeelSound.Sounds.Patterns.Concat(KeelSound.Events.Handlers.Patterns).Concat(SoundRules.Patterns))
            catalogue.Need(pattern);
        if (KeelSound.Buses.Handlers.Count > 0)
            catalogue.Need(ScreenHooks.Buses);

        Parts.ReportSections.Add(() => Report(host));
        Parts.OptionsSections.Add(Options);
        Keel.Log.LogInfo($"Sound: Keel Sound level {KeelSound.Level} ready: {Available()} on this game build.");
    }

    private static string Available()
    {
        int points = SoundPoints.All.Count(p => p.Available), events = System.Enum.GetValues(typeof(GameEventKind)).Length;
        int missing = KeelSound.Events.Missing().Count();
        return $"{points} of {SoundPoints.All.Count} sound points, {events - missing} of {events} game events";
    }

    private static string Report(SoundHost host)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Keel Sound level {KeelSound.Level}: {Available()}");
        foreach (SoundPoint p in SoundPoints.All.Where(p => !p.Available))
            sb.AppendLine($"    point {p.Name}: {p.Unavailable}");
        foreach (string e in KeelSound.Events.Missing())
            sb.AppendLine("    event " + e);
        string mixer = GameMixer.Missing();
        if (mixer != null)
            sb.AppendLine("    warning: " + mixer + " (game buses and volumes are not available)");
        if (host.StateMissing != null)
            sb.AppendLine("    warning: " + host.StateMissing + " (the game's state is not read)");
        Section(sb, "observes", KeelSound.Sounds.Describe());
        Section(sb, "rules", SoundRules.Describe());
        Section(sb, "speech", KeelSound.Speech.Describe());
        Section(sb, "extras", SoundExtras.Describe());
        Section(sb, "game events", KeelSound.Events.Describe());
        Section(sb, "state", KeelSound.State.Describe());
        Section(sb, "buses", KeelSound.Buses.Describe());
        Section(sb, "game parts", host.Catalogue.Describe().Where(d => !d.StartsWith("missing")));
        Section(sb, "failed", host.Failures());
        sb.AppendLine($"    clips: {KeelSound.Clips.Describe()}");
        sb.AppendLine($"    playing: {host.Player.Busy} of {host.Player.Made} sources" + (host.Player.Busy > 0 ? " (" + string.Join(", ", host.Player.Owners()) + ")" : ""));
        sb.Append($"    watched game sources: {SoundHost.Registry.Count}");
        return sb.ToString();
    }

    private static void Section(StringBuilder sb, string name, System.Collections.Generic.IEnumerable<string> lines)
    {
        foreach (string line in lines)
            sb.AppendLine($"    {name}: {line}");
    }

    // One slider per bus a mod added (the game's own sliders stay on the game's audio tab), then Keel's sound extras.
    private static void Options(OptionsRows rows)
    {
        rows.Header("Sound");
        foreach (SoundBus bus in KeelSound.Buses.All)
            rows.Slider(bus.Name, $"Added by {bus.Owner}; plays on top of the game's {bus.Parent} slider.", bus.Entry, 0f, 1f, 0.05f, v => $"{v * 100f:0} %");
        SoundExtras.Options(rows);
    }
}
