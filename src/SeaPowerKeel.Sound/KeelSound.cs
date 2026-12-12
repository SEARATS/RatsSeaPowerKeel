using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using SeaPowerKeel.Sound.Game;
using SeaPowerKeel.Sound.Observing;

namespace SeaPowerKeel.Sound;

/// <summary>
/// Keel Sound: the game's whole sound for mods, by Keel's names (docs/sound.md in Keel's repo).
/// - Sound points: every sound of the game by name (<see cref="SoundPoints"/>), with verbs (<see cref="SoundVerb"/>) a mod uses on
///   them; this Keel offers Observe on all of them.
/// - Services: buses and volumes, the game's state, clips, playing, game events.
/// Keel starts it before any mod. Every call is safe on any game build: a part Keel cannot reach there says so
/// (<see cref="SoundPoint.Unavailable"/>, <see cref="GameEvents.Unavailable"/>) and simply never fires.
/// Call it from the main thread.
/// </summary>
public static class KeelSound
{
    /// <summary>
    /// The API level: 1 = model, services and Observe. It grows by one with each stage that adds verbs or services; a mod built
    /// for a higher level checks it before using newer parts.
    /// </summary>
    public const int Level = 1;

    internal static readonly Action<string> Warn = text => Keel.Log.LogWarning("Sound: " + text);

    internal static readonly Observers<SoundEvent> Sounds = new(Warn);

    public static SoundBuses Buses { get; } = new(Warn);

    public static SoundState State { get; } = new(Warn);

    public static SoundClips Clips { get; } = new(Warn);

    public static GameEvents Events { get; } = new(Warn);

    /// <summary>True once Keel started Keel Sound on this game (false only when it could not, see Keel's report).</summary>
    public static bool Running => SoundHost.Current != null;

    /// <summary>Every sound point of the model, also those this game build lacks.</summary>
    public static IReadOnlyList<SoundPoint> Points => SoundPoints.All;

    /// <summary>A point by name (a family member such as <c>effect.explosion-large</c> gives its family), or null.</summary>
    public static SoundPoint Point(string name) => SoundPoints.Find(name);

    /// <summary>
    /// Calls <paramref name="handler"/> for every sound under <paramref name="name"/>: one point (<c>unit.vessel.engine</c>), a
    /// branch (<c>unit</c>, <c>unit.vessel</c>, <c>effect</c>) or <c>*</c>. Dispose the result to stop. Subscribe at your mod's
    /// start: Keel hooks the game parts a name needs only now, and sounds that started before are not reported.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static IDisposable Observe(string name, Action<SoundEvent> handler)
    {
        string pattern = PointNames.Normalize(name) ?? throw new ArgumentException($"'{name}' is not a sound point name.", nameof(name));
        if (pattern != PointNames.All && !SoundPoints.Covers(pattern))
            Warn($"{Owner(Assembly.GetCallingAssembly())} observes '{name}', which names no sound point of Keel Sound level {Level}.");
        return Sounds.Add(pattern, handler, Owner(Assembly.GetCallingAssembly()));
    }

    /// <summary>
    /// Plays a clip on a bus, without a place or at one (a position or a unit to follow), and returns its handle. Returns null and
    /// logs why when Keel Sound is not running or the request has no clip.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static SoundHandle Play(SoundRequest request)
    {
        if (request == null || (request.Clip == null && request.Resource == null))
        {
            Warn($"{Owner(Assembly.GetCallingAssembly())} asked to play nothing (no clip).");
            return null;
        }
        if (SoundHost.Current == null)
        {
            Warn($"{Owner(Assembly.GetCallingAssembly())} asked to play {request.Clip?.name ?? request.Resource.name}, but Keel Sound is not running.");
            return null;
        }
        return SoundHost.Current.Play(request, Owner(Assembly.GetCallingAssembly()));
    }

    private static readonly Dictionary<Assembly, string> owners = new();

    /// <summary>
    /// The mod behind a call, for the report and for warnings. Every public entry passes Assembly.GetCallingAssembly() and is
    /// NoInlining, so the caller is the mod's own code.
    /// </summary>
    internal static string Owner(Assembly caller)
    {
        if (caller == null)
            return "unknown";
        if (!owners.TryGetValue(caller, out string name))
            owners[caller] = name = caller.GetName().Name;
        return name;
    }
}
