using System;
using System.Collections.Generic;
using System.Linq;
using SeaPowerKeel.Sound.Clips;
using SeaPowerKeel.Sound.Observing;
using SeaPowerKeel.Sound.Playing;
using UnityEngine;

namespace SeaPowerKeel.Sound.Game;

/// <summary>
/// Keel Sound's object in the game, never destroyed: once per frame it reads the game's state, runs the watchers someone needs,
/// looks at the watched sources and moves the mods' own sounds on. With no mod using Keel Sound a frame costs one check.
/// </summary>
internal sealed class SoundHost : MonoBehaviour
{
    private const long ClipBudget = 256L * 1024 * 1024;   // decoded size of loaded files: about 25 minutes of stereo sound

    internal static SoundHost Current { get; private set; }

    internal static readonly SourceRegistry Registry = new();

    private readonly StateWatcher state = new();
    private readonly List<Watcher> running = new();
    private readonly Dictionary<string, int> failures = new();
    private Catalogue catalogue;
    private Player player;
    private string stateMissing;
    private int chooseAt;

    internal Catalogue Catalogue => catalogue;

    internal Player Player => player;

    internal string StateMissing => stateMissing;

    internal void Begin(Catalogue c)
    {
        catalogue = c;
        player = new Player(transform);
        KeelSound.Clips.Cache = new ClipCache(this, ClipBudget, KeelSound.Warn, clip => player.Plays(clip));
        stateMissing = state.Missing();
        Current = this;
    }

    internal SoundHandle Play(SoundRequest request, string owner) => player.Play(request, owner, KeelSound.State.Listener);

    internal void BusChanged(SoundBus bus) => player.BusChanged(bus);

    internal IEnumerable<string> Failures() => failures.Select(f => $"{f.Key} failed {f.Value} time(s), see the log");

    private void Update()
    {
        if (Used() && stateMissing == null)
            Guard("state", state.Tick);
        if (Time.frameCount >= chooseAt)
        {
            chooseAt = Time.frameCount + 60;
            running.Clear();
            running.AddRange(catalogue.Watchers.Where(w => w.Missing() == null && w.Wanted()));
        }
        foreach (Watcher w in running)
            Guard(w.GetType().Name, w.Tick);
        if (player.Busy > 0)
            Guard("player", () => player.Tick(Time.deltaTime, KeelSound.State.Paused));
        if (KeelSound.Speech.Speaking || KeelSound.Speech.Waiting > 0)
            Guard("speech", () => KeelSound.Speech.Tick(Time.unscaledTime));
    }

    // After every Update: the game has written its sources for this frame, so the mods' rules go on top of it.
    private void LateUpdate()
    {
        if (Registry.Count > 0)
            Guard("sources", Registry.Poll);
    }

    // The game's state is read only while something depends on it: an observer, a game event handler, a sound playing.
    private bool Used() =>
        KeelSound.State.Watched || KeelSound.Sounds.Count > 0 || SoundRules.Count > 0 || KeelSound.Events.Handlers.Count > 0 || player.Busy > 0;

    // One part failing (a game build that changed under a watcher) leaves the others running; the first error is logged.
    private void Guard(string part, Action step)
    {
        try
        {
            step();
        }
        catch (Exception ex)
        {
            failures.TryGetValue(part, out int n);
            failures[part] = n + 1;
            if (n == 0)
                Keel.Log.LogError($"Sound: {part} failed ({ex.GetType().Name}: {ex.Message}); further errors are only counted.\n{ex.StackTrace}");
        }
    }

    private void OnDestroy()
    {
        if (Current == this)
            Current = null;
    }
}
