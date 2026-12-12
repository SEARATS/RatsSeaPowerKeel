using System;

namespace SeaPowerKeel.Sound;

/// <summary>
/// One sound of the game, by Keel's name for it (<see cref="SoundPoints"/>). The names stay the same on every game build; what
/// changes between builds is whether Keel can reach the sound there (<see cref="Available"/>).
/// </summary>
public sealed class SoundPoint
{
    internal SoundPoint(string name, SoundDomain domain, bool family = false)
    {
        Name = name;
        Domain = domain;
        Family = family;
        Unavailable = "Keel Sound has not started.";
    }

    public string Name { get; }

    public SoundDomain Domain { get; }

    /// <summary>
    /// True for a point that stands for many sounds named below it from the game's data (<c>effect</c>: every effect class of
    /// effects.ini comes as <c>effect.&lt;class&gt;</c>).
    /// </summary>
    public bool Family { get; }

    /// <summary>True when Keel reaches this sound on the running game build.</summary>
    public bool Available => Unavailable == null;

    /// <summary>Why Keel cannot reach it on this build (a game part it needs is missing), or null when it can.</summary>
    public string Unavailable { get; internal set; }

    /// <summary>True when this Keel offers the verb for this point and the point is available.</summary>
    public bool Supports(SoundVerb verb) => Available && Array.IndexOf(SoundPoints.VerbsOf(Domain), verb) >= 0;

    public override string ToString() => Name;
}
