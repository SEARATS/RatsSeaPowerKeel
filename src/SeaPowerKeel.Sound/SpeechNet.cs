using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using SeaPowerKeel.Sound.Game;
using SeaPowerKeel.Sound.Playing;
using UnityEngine;

namespace SeaPowerKeel.Sound;

/// <summary>A line for <see cref="SpeechNet.Say"/>: its clips, who says it, how urgent it is. Only <see cref="Clips"/> is needed.</summary>
public sealed class SpeechLine
{
    /// <summary>Played one after another; a null entry is a pause of <see cref="Gap"/> seconds more.</summary>
    public AudioClip[] Clips;

    /// <summary>Seconds of quiet between two clips.</summary>
    public float Gap = 0.08f;

    /// <summary>1 = most urgent ... 7 = an acknowledgement (the game's own scale for voice lines).</summary>
    public int Priority = 5;

    /// <summary>May stop a less urgent line that is on air (a missile warning over a routine report).</summary>
    public bool CutIn;

    /// <summary>Seconds it may wait before it is dropped unspoken (old news); 0 = never.</summary>
    public float StaleAfter = 20f;

    /// <summary>A newer line with the same key takes the place of one still waiting (the latest range, not every one).</summary>
    public string RepeatKey;

    /// <summary>Waits while the game speaks one of its own voice lines or plays a radio sequence.</summary>
    public bool WaitForGame = true;

    /// <summary>The unit speaking, or null (a voice from nowhere: the ship's own crew, a narrator).</summary>
    public Component Speaker;

    /// <summary>Plays at the speaker in the world instead of without a place (radio).</summary>
    public bool AtSpeaker;

    /// <summary>The game group it plays through when no <see cref="ModBus"/> is given.</summary>
    public GameBus Bus = GameBus.Voice;

    public SoundBus ModBus;
    public float Volume = 1f;

    /// <summary>Left (-1) to right (1) for a line without a place.</summary>
    public float Pan;

    /// <summary>What it says, for the report and logs.</summary>
    public string Text;
}

/// <summary>What happened to a line given to the speech net.</summary>
public enum SpeechState
{
    Waiting,
    Speaking,
    /// <summary>Said to the end.</summary>
    Spoken,
    /// <summary>Waited longer than its stale time, or a newer line with its repeat key took its place.</summary>
    Dropped,
    /// <summary>A more urgent line cut in.</summary>
    Cut,
    /// <summary>The mod took it back, or the mission ended.</summary>
    Cancelled,
}

/// <summary>A line on the speech net: follow its state, or take it back.</summary>
public sealed class SpeechHandle
{
    internal SpeechHandle(SpeechLine line, string owner)
    {
        Line = line;
        Owner = owner;
    }

    public SpeechLine Line { get; }
    public SpeechState State { get; internal set; }
    internal string Owner { get; }
    internal int Next;            // the clip to play next
    internal float NextAt;        // not before this (a gap)
    internal SoundHandle Sound;   // the clip on air

    /// <summary>True once it was spoken, dropped, cut or taken back.</summary>
    public bool Done => State > SpeechState.Speaking;

    /// <summary>Called once when it is done.</summary>
    public event Action<SpeechHandle> OnDone;

    /// <summary>Takes the line back: off the queue, or off the air. The net also takes back the mod's lines when it calls <see cref="SpeechNet.Clear"/>.</summary>
    public void Cancel() => KeelSound.Speech.Finish(this, SpeechState.Cancelled);

    internal void Close(SpeechState state)
    {
        State = state;
        OnDone?.Invoke(this);
    }
}

/// <summary>
/// One net for everything spoken: the game's voice lines and radio sequences and every mod's lines. One line is on air at a
/// time; the most urgent waits first; mod buses with <see cref="SoundBus.Duck"/> get quieter while a line is on air. The game's
/// own lines are not held back (a mod that wants them on its net takes them over: <see cref="KeelSound.TakeOver"/> on
/// <see cref="SoundPoints.VoiceLine"/>); a mod's line waits for them unless it says otherwise.
/// </summary>
public sealed class SpeechNet
{
    private readonly SpeechQueue<SpeechHandle> queue = new();
    private readonly Action<string> warn;
    private SpeechHandle onAir;
    private bool gameSpeaking;

    internal SpeechNet(Action<string> warn) => this.warn = warn;

    /// <summary>A mod's line is on air.</summary>
    public bool Speaking => onAir != null;

    /// <summary>The game speaks one of its own voice lines or plays a radio sequence (read while mod lines wait).</summary>
    public bool GameSpeaking => gameSpeaking;

    /// <summary>Lines waiting.</summary>
    public int Waiting => queue.Count;

    /// <summary>Puts a line on the net. Returns null and logs why when it has no clip or Keel Sound is not running.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public SpeechHandle Say(SpeechLine line)
    {
        string owner = KeelSound.Owner(Assembly.GetCallingAssembly());
        if (line?.Clips == null || !line.Clips.Any(c => c != null))
        {
            warn($"{owner} said a line with no clip.");
            return null;
        }
        if (SoundHost.Current == null)
        {
            warn($"{owner} said a line, but Keel Sound is not running.");
            return null;
        }
        var handle = new SpeechHandle(line, owner);
        SpeechHandle replaced = queue.Add(handle, line.Priority, Time.unscaledTime, line.StaleAfter, line.RepeatKey, line.CutIn);
        replaced?.Close(SpeechState.Dropped);
        return handle;
    }

    /// <summary>Takes back every line of the calling mod, waiting or on air.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public void Clear()
    {
        string owner = KeelSound.Owner(Assembly.GetCallingAssembly());
        foreach (SpeechHandle h in queue.Values.Where(h => h.Owner == owner).ToList())
            Finish(h, SpeechState.Cancelled);
        if (onAir != null && onAir.Owner == owner)
            Finish(onAir, SpeechState.Cancelled);
    }

    internal void Finish(SpeechHandle h, SpeechState state)
    {
        if (h.Done)
            return;
        queue.Remove(h);
        if (h == onAir)
        {
            onAir = null;
            h.Sound?.Stop();
            SoundHost.Current?.Player.ApplyAll();     // the ducked buses come back
        }
        h.Close(state);
    }

    internal void Tick(float now)
    {
        if (onAir != null)
            Advance(onAir, now);
        if (queue.Count == 0)
            return;
        foreach (SpeechHandle stale in queue.DropStale(now))
            stale.Close(SpeechState.Dropped);
        gameSpeaking = ReadGame();
        if (onAir != null && queue.Cuts(onAir.Line.Priority))
            Finish(onAir, SpeechState.Cut);
        if (onAir != null)
            return;
        SpeechHandle next = queue.Next(h => !h.Line.WaitForGame || !gameSpeaking);
        if (next == null)
            return;
        onAir = next;
        next.State = SpeechState.Speaking;
        next.NextAt = now;
        SoundHost.Current?.Player.ApplyAll();         // duck the other buses
        Advance(next, now);
    }

    // The next clip once the one before ended and its gap passed; done after the last.
    private void Advance(SpeechHandle h, float now)
    {
        if (h.Sound != null && h.Sound.Playing)
            return;
        if (h.Sound != null)
        {
            h.Sound = null;
            h.NextAt = now + h.Line.Gap;
        }
        if (now < h.NextAt)
            return;
        AudioClip[] clips = h.Line.Clips;
        if (h.Next < clips.Length && clips[h.Next] == null)
        {
            h.Next++;
            h.NextAt = now + h.Line.Gap;
            return;
        }
        if (h.Next >= clips.Length)
        {
            Finish(h, SpeechState.Spoken);
            return;
        }
        h.Sound = SoundHost.Current?.Play(Request(h.Line, clips[h.Next++]), h.Owner);
        if (h.Sound != null)
            h.Sound.Speech = true;
    }

    private static SoundRequest Request(SpeechLine line, AudioClip clip) => new()
    {
        Clip = clip,
        Bus = line.Bus,
        ModBus = line.ModBus,
        Volume = line.Volume,
        Pan = line.Pan,
        Follow = line.AtSpeaker && line.Speaker != null ? line.Speaker.transform : null,
    };

    // The game's own voice channels and radio sequence player, read only while mod lines wait.
    private static bool ReadGame()
    {
        foreach (object channel in GameTypes.Items(GameTypes.Single("SeaPower.VoiceMessage"), "_channels"))
            if (GameTypes.Source(channel, "Source") is AudioSource s && s != null && s.isPlaying)
                return true;
        return GameTypes.Member(GameTypes.Single("SeaPower.RadioSequencePlayer"), "_active") != null;
    }

    internal IEnumerable<string> Describe()
    {
        if (onAir != null)
            yield return $"on air: {onAir.Owner}: {onAir.Line.Text ?? onAir.Line.Clips.FirstOrDefault(c => c != null)?.name}";
        foreach (IGrouping<string, SpeechHandle> g in queue.Values.GroupBy(h => h.Owner))
            yield return $"waiting: {g.Key}: {g.Count()}";
    }
}
