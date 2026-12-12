using System.Collections.Generic;
using UnityEngine;

namespace SeaPowerKeel.Sound.Game;

/// <summary>What Keel knows about one of the game's sources: its sound point name, its unit, its key.</summary>
internal sealed class SourceTag(string name, Component unit, GameBus bus, string key = null)
{
    public readonly string Name = name;
    public readonly Component Unit = unit;
    public readonly GameBus Bus = bus;
    public readonly string Key = key;
}

/// <summary>
/// The game's sources Keel watches, each under its sound point. The game starts, stops, mutes and fades its sources from many
/// places, many of them every frame; instead of hooking each place, Keel looks at the watched sources once per frame and
/// reports what changed. A sound counts as playing while its source plays, unmuted, above zero volume: the game mutes many loops
/// instead of stopping them (a sonar switched off, the camera under water, the game paused).
/// - Long-lived sources (unit loops, the sea, music) stay watched until the game destroys them.
/// - One-shots (pooled copies of effect sounds) are watched once: until they stop, or a minute if they never start.
/// Every source a hook names is also tagged, so a pooled copy the game makes of it later is reported under the same name.
/// </summary>
internal sealed class SourceRegistry
{
    private const float NeverStartedAfter = 60f;

    private sealed class Entry
    {
        public AudioSource Source;
        public SourceTag Tag;
        public bool Once;
        public float Since;
        public bool Playing;
        public AudioClip Clip;
    }

    private readonly List<Entry> entries = new();
    private readonly Dictionary<AudioSource, Entry> watched = new();
    private readonly Dictionary<AudioSource, SourceTag> tags = new();
    private int sweepAt;

    public int Count => entries.Count;

    /// <summary>Tags a long-lived source and watches it when its name is observed. A source watched already keeps its entry.</summary>
    public void Add(AudioSource source, SourceTag tag) => Watch(source, tag, once: false);

    /// <summary>Watches a one-shot (a pooled copy, a source played once) under a tag; a reused source gets the new tag.</summary>
    public void AddOnce(AudioSource source, SourceTag tag) => Watch(source, tag, once: true);

    /// <summary>The tag a hook gave this source, or null.</summary>
    public SourceTag TagOf(AudioSource source) => source != null && tags.TryGetValue(source, out SourceTag t) ? t : null;

    /// <summary>True when a playing source counts as heard.</summary>
    public static bool Audible(AudioSource s) => s.isPlaying && !s.mute && s.volume > 0.001f && s.enabled;

    private void Watch(AudioSource source, SourceTag tag, bool once)
    {
        if (source == null || tag == null)
            return;
        if (!once)
            tags[source] = tag;
        if (!KeelSound.Sounds.Wants(tag.Name))
            return;
        if (watched.TryGetValue(source, out Entry known))
        {
            if (!once || known.Tag == tag)
                return;
            if (known.Playing)
                Send(known, SoundEventKind.Stopped);
            known.Tag = tag;
            known.Playing = false;
            known.Since = Time.unscaledTime;
            return;
        }
        var e = new Entry { Source = source, Tag = tag, Once = once, Since = Time.unscaledTime };
        entries.Add(e);
        watched[source] = e;
    }

    /// <summary>One look at every watched source: starts, clip changes, stops, and sources the game destroyed.</summary>
    public void Poll()
    {
        float now = Time.unscaledTime;
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            Entry e = entries[i];
            if (Look(e, now))
                continue;
            entries.RemoveAt(i);
            watched.Remove(e.Source);   // a destroyed source still finds its key: Unity hashes by instance id, and two dead objects compare equal
        }
        if (Time.frameCount >= sweepAt)
        {
            sweepAt = Time.frameCount + 600;
            Sweep();
        }
    }

    // False when the entry is done: its source is gone, or a one-shot has ended.
    private static bool Look(Entry e, float now)
    {
        if (e.Source == null)     // Unity's ==: the game destroyed it (unit gone, mission unloaded)
        {
            if (e.Playing)
                Send(e, SoundEventKind.Stopped);
            return false;
        }
        bool playing = Audible(e.Source);
        AudioClip clip = e.Source.clip;
        if (playing != e.Playing)
        {
            e.Playing = playing;
            e.Clip = clip;
            Send(e, playing ? SoundEventKind.Started : SoundEventKind.Stopped);
            return playing || !e.Once;
        }
        if (playing && clip != e.Clip)
        {
            e.Clip = clip;
            Send(e, SoundEventKind.Changed);
        }
        return !e.Once || playing || now - e.Since < NeverStartedAfter;
    }

    // Tags of destroyed sources go; so do watched entries whose name nobody observes any more.
    private void Sweep()
    {
        var gone = new List<AudioSource>();
        foreach (AudioSource s in tags.Keys)
            if (s == null)
                gone.Add(s);
        foreach (AudioSource s in gone)
            tags.Remove(s);
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            if (KeelSound.Sounds.Wants(entries[i].Tag.Name))
                continue;
            watched.Remove(entries[i].Source);
            entries.RemoveAt(i);
        }
    }

    public void Clear()
    {
        entries.Clear();
        watched.Clear();
        tags.Clear();
    }

    private static void Send(Entry e, SoundEventKind kind)
    {
        SourceTag t = e.Tag;
        Vector3 at = e.Source != null ? e.Source.transform.position : KeelSound.State.Listener != null ? KeelSound.State.Listener.position : Vector3.zero;
        Raise(t, kind, e.Source, e.Clip, at);
    }

    /// <summary>Reports a sound under a tag (also for sounds without a watched source: video, rain, a one-shot click).</summary>
    public static void Raise(SourceTag t, SoundEventKind kind, AudioSource source, AudioClip clip, Vector3 at)
    {
        if (!KeelSound.Sounds.Wants(t.Name))
            return;
        KeelSound.Sounds.Raise(t.Name, new SoundEvent(SoundPoints.Find(t.Name), t.Name, kind)
        {
            Key = t.Key ?? (clip != null ? clip.name : null),
            Source = source,
            Clip = clip,
            Bus = t.Bus,
            Position = at,
            Unit = t.Unit,
            Replay = KeelSound.State.Replay,
        });
    }
}
