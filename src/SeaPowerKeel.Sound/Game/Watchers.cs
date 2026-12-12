using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SeaPowerKeel.Sound.Game;

/// <summary>
/// Sounds the game keeps on its manager objects (the sea, voice channels, radio, weather) are read from there once per frame
/// while someone observes them, instead of hooking the many places that drive them. Each watcher checks at start that this
/// game build still has what it reads.
/// </summary>
internal abstract class Watcher
{
    public abstract string[] Serves { get; }

    private string missing;
    private bool checkedOnce;

    /// <summary>Null when this build has what the watcher reads, else what it lacks (looked up once).</summary>
    public string Missing()
    {
        if (!checkedOnce)
        {
            // Every watcher reads the game's managers through its Singleton class.
            missing = GameTypes.Has("SeaPower.Singleton`1", "InstanceExists") ? Check() : "the game has no SeaPower.Singleton.InstanceExists";
            checkedOnce = true;
        }
        return missing;
    }

    protected abstract string Check();

    public abstract void Tick();

    public bool Wanted() => Serves.Any(s => KeelSound.Sounds.WantsBranch(s));

    protected static string Lacks(params (string type, string member)[] needs)
    {
        foreach ((string type, string member) in needs)
        {
            if (GameTypes.Get(type) == null)
                return $"the game has no {type}";
            if (member != null && !GameTypes.Has(type, member))
                return $"the game has no {type}.{member}";
        }
        return null;
    }

    // Managers are looked up at most once a second while there is none (in the menus there is no voice or radio player).
    private readonly Dictionary<string, (object obj, float at)> managers = new();

    protected object Manager(string type)
    {
        if (managers.TryGetValue(type, out var m) && (m.obj is Object u ? u != null : m.obj != null))
            return m.obj;
        if (m.at > Time.unscaledTime - 1f && m.at <= Time.unscaledTime)
            return null;
        object found = GameTypes.Single(type);
        managers[type] = (found, Time.unscaledTime);
        return found;
    }
}

/// <summary>The sea and the underwater ambience: two sources the environment manager makes for each mission.</summary>
internal sealed class EnvironmentWatcher : Watcher
{
    private const string Type = "SeaPower.EnvironmentAudioManager";

    public override string[] Serves { get; } = { SoundPoints.Sea, SoundPoints.Underwater };

    protected override string Check() => Lacks((Type, "_oceanWavesAudioSource"), (Type, "_underwaterAudioSource"));

    public override void Tick()
    {
        object env = Manager(Type);
        if (env == null)
            return;
        SoundHost.Registry.Add(GameTypes.Source(env, "_oceanWavesAudioSource"), sea);
        SoundHost.Registry.Add(GameTypes.Source(env, "_underwaterAudioSource"), under);
    }

    private readonly SourceTag sea = new(SoundPoints.Sea, null, GameBus.Environment);
    private readonly SourceTag under = new(SoundPoints.Underwater, null, GameBus.Environment);
}

/// <summary>
/// Weather: thunder sources are tagged (the game plays them through the distance system, see EffectHooks); rain and snow have
/// no sound in the game, so their start and stop are reported without a source, for mods that add one.
/// </summary>
internal sealed class WeatherWatcher : Watcher
{
    private const string Camera = "SeaPower.CameraManager", Env = "SeaPower.Environment";
    private bool raining, snowing;

    public override string[] Serves { get; } = { SoundPoints.Thunder, SoundPoints.Rain, SoundPoints.Snow, SoundPoints.Effect };

    protected override string Check() => Lacks((Camera, "_lightningGOlist"), (Env, "IsRaining"), (Env, "IsSnowing"));

    public override void Tick()
    {
        TagThunder();
        object env = Manager(Env);
        raining = Flip(SoundPoints.Rain, raining, GameTypes.Member(env, "IsRaining") is true);
        snowing = Flip(SoundPoints.Snow, snowing, GameTypes.Member(env, "IsSnowing") is true);
    }

    private int taggedFrame = -999;

    // The lightning objects are made once per mission; looking every second is enough to tag them before their first flash.
    private void TagThunder()
    {
        if (Time.frameCount - taggedFrame < 60)
            return;
        taggedFrame = Time.frameCount;
        foreach (object go in GameTypes.Items(Manager(Camera), "_lightningGOlist"))
            if (go is GameObject g && g != null)
                foreach (AudioSource s in g.GetComponentsInChildren<AudioSource>(true))
                    if (SoundHost.Registry.TagOf(s) == null)
                        SoundHost.Registry.Add(s, new SourceTag(SoundPoints.Thunder, null, GameBus.Effects));
    }

    private static bool Flip(string name, bool was, bool now)
    {
        if (now != was)
            SourceRegistry.Raise(new SourceTag(name, null, GameBus.Environment), now ? SoundEventKind.Started : SoundEventKind.Stopped,
                null, null, KeelSound.State.Listener != null ? KeelSound.State.Listener.position : Vector3.zero);
        return now;
    }
}

/// <summary>
/// Voice lines as lines, not clips: the game plays a line as several clips on one of its two channels. A line has started when
/// its first clip played (the channel has spoken) and stopped when the channel lets it go.
/// </summary>
internal sealed class VoiceWatcher : Watcher
{
    private const string Type = "SeaPower.VoiceMessage";
    private readonly Dictionary<object, object> onAir = new();     // channel -> the line it plays

    public override string[] Serves { get; } = { SoundPoints.VoiceLine };

    protected override string Check() => Lacks((Type, "_channels"), (Type + "+VoiceChannel", "Transmission"), (Type + "+VoiceChannel", "HasSpoken"),
        (Type + "+VoiceTransmission", "Key"), (Type + "+VoiceTransmission", "Speaker"));

    public override void Tick()
    {
        object voice = Manager(Type);
        foreach (object channel in GameTypes.Items(voice, "_channels"))
        {
            object line = GameTypes.Member(channel, "HasSpoken") is true ? GameTypes.Member(channel, "Transmission") : null;
            onAir.TryGetValue(channel, out object was);
            if (line == was)
                continue;
            AudioSource source = GameTypes.Source(channel, "Source");
            if (was != null)
                Send(was, SoundEventKind.Stopped, source);
            if (line != null)
                Send(line, SoundEventKind.Started, source);
            onAir[channel] = line;
        }
    }

    private static void Send(object line, SoundEventKind kind, AudioSource source)
    {
        Component speaker = GameTypes.Member(line, "Speaker") as Component;
        var tag = new SourceTag(SoundPoints.VoiceLine, speaker, GameBus.Voice, GameTypes.Member(line, "Key") as string);
        Vector3 at = speaker != null ? speaker.transform.position : KeelSound.State.Listener != null ? KeelSound.State.Listener.position : Vector3.zero;
        SourceRegistry.Raise(tag, kind, source, source != null ? source.clip : null, at);
    }
}

/// <summary>A mission's radio sequence, one message at a time (the player's own source, 2D, on the Voice group).</summary>
internal sealed class RadioWatcher : Watcher
{
    private const string Type = "SeaPower.RadioSequencePlayer";
    private object sequence;
    private int message = -1;

    public override string[] Serves { get; } = { SoundPoints.RadioSequence };

    protected override string Check() => Lacks((Type, "_active"), (Type, "_messageIndex"), (Type, "_source"), (Type, "_audioPaused"),
        ("SeaPower.RadioSequenceData", "Name"));

    public override void Tick()
    {
        object radio = Manager(Type);
        AudioSource source = GameTypes.Source(radio, "_source");
        object active = GameTypes.Member(radio, "_active");
        bool on = active != null && source != null && (source.isPlaying || GameTypes.Member(radio, "_audioPaused") is true);
        int index = on && GameTypes.Member(radio, "_messageIndex") is int i ? i : -1;
        if (on == (sequence != null) && active == sequence && index == message)
            return;
        if (sequence != null)
            Send(sequence, SoundEventKind.Stopped, source);
        sequence = on ? active : null;
        message = index;
        if (sequence != null)
            Send(sequence, SoundEventKind.Started, source);
    }

    private static void Send(object sequence, SoundEventKind kind, AudioSource source) =>
        SourceRegistry.Raise(new SourceTag(SoundPoints.RadioSequence, null, GameBus.Voice, GameTypes.Member(sequence, "Name") as string), kind,
            source, source != null ? source.clip : null, KeelSound.State.Listener != null ? KeelSound.State.Listener.position : Vector3.zero);
}

/// <summary>Reads the game's state for <see cref="SoundState"/> and reports each change.</summary>
internal sealed class StateWatcher
{
    private AudioListener listener;
    private float listenerLookAt = -999f;

    private static readonly (string type, string member)[] reads =
    {
        ("SeaPower.Singleton`1", "InstanceExists"), ("SeaPower.GameTime", "IsPaused"), ("SeaPower.GameTime", "TimeCompression"),
        ("SeaPower.CameraManager", "isUnderWater"), ("SeaPower.RollingReplay.RollingReplayManager", "IsActive"), ("SeaPower.GameMain", "_initialized"),
        ("SeaPower.RenderPosition", "getSelectedObject"),
    };

    /// <summary>Null when this build has everything the state is read from, else the first part it lacks.</summary>
    public string Missing() =>
        reads.Where(r => !GameTypes.Has(r.type, r.member)).Select(r => $"the game has no {r.type}.{r.member}").FirstOrDefault();

    public void Tick()
    {
        SoundState s = KeelSound.State;
        Set(s.Paused, GameTypes.Static("SeaPower.GameTime", "IsPaused") is true, v => s.Paused = v, SoundStateChange.Paused);
        Set(s.TimeCompression, GameTypes.Static("SeaPower.GameTime", "TimeCompression") is float tc ? tc : 1f, v => s.TimeCompression = v, SoundStateChange.TimeCompression);
        Set(s.Underwater, GameTypes.Call(GameTypes.Single("SeaPower.CameraManager"), "isUnderWater") is true, v => s.Underwater = v, SoundStateChange.Underwater);
        Set(s.Replay, GameTypes.Static("SeaPower.RollingReplay.RollingReplayManager", "IsActive") is true, v => s.Replay = v, SoundStateChange.Replay);
        Set(s.InMission, GameTypes.Member(GameTypes.Single("SeaPower.GameMain"), "_initialized") is true, v => s.InMission = v, SoundStateChange.Mission);
        Listen(s);
    }

    private void Listen(SoundState s)
    {
        if (listener == null && Time.unscaledTime - listenerLookAt > 1f)
        {
            listenerLookAt = Time.unscaledTime;
#pragma warning disable CS0618 // FindObjectOfType: once a second at most, only while there is no listener
            listener = Object.FindObjectOfType<AudioListener>();
#pragma warning restore CS0618
        }
        s.Listener = listener != null ? listener.transform : null;
        Component unit = s.InMission ? GameTypes.Call(GameTypes.Single("SeaPower.RenderPosition"), "getSelectedObject") as Component : null;
        if (unit != s.ListenerUnit)
        {
            s.ListenerUnit = unit;
            s.Raise(SoundStateChange.Listener);
        }
    }

    private static void Set<T>(T was, T now, System.Action<T> store, SoundStateChange change)
    {
        if (EqualityComparer<T>.Default.Equals(was, now))
            return;
        store(now);
        KeelSound.State.Raise(change);
    }
}
