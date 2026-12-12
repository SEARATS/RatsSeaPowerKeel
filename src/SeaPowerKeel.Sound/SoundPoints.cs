using System;
using System.Collections.Generic;
using System.Linq;
using SeaPowerKeel.Sound.Observing;

namespace SeaPowerKeel.Sound;

/// <summary>
/// The model: every sound of the game by Keel's name. The names are settled for good; a name that a game build cannot serve
/// stays in the list, marked unavailable. Use the constants instead of typing names.
/// </summary>
public static class SoundPoints
{
    public const string VesselEngine = "unit.vessel.engine";
    public const string VesselProp = "unit.vessel.prop";
    public const string VesselFlow = "unit.vessel.flow";
    public const string VesselSonar = "unit.vessel.sonar";
    public const string SubEngine = "unit.sub.engine";
    public const string SubAuxEngine = "unit.sub.aux-engine";
    public const string SubProp = "unit.sub.prop";
    public const string SubFlow = "unit.sub.flow";
    public const string SubSonar = "unit.sub.sonar";
    public const string AircraftEngine = "unit.aircraft.engine";
    public const string AircraftExhaust = "unit.aircraft.exhaust";
    public const string AircraftFar = "unit.aircraft.far";
    public const string AircraftAfterburner = "unit.aircraft.afterburner";
    /// <summary>Built by the game for every aircraft and never played (0.9.3).</summary>
    public const string AircraftGears = "unit.aircraft.gears";
    /// <summary>Built by the game for every aircraft and never played (0.9.3).</summary>
    public const string AircraftFlaps = "unit.aircraft.flaps";
    public const string HelicopterPowerUp = "unit.helicopter.power-up";
    public const string HelicopterEngine = "unit.helicopter.engine";
    public const string HelicopterRotorIdle = "unit.helicopter.rotor-idle";
    public const string HelicopterRotorFlight = "unit.helicopter.rotor-flight";
    public const string HelicopterSonar = "unit.helicopter.sonar";
    public const string LandAmbient = "unit.land.ambient";
    public const string BiologicSong = "unit.biologic.song";

    public const string WeaponBooster = "weapon.booster";
    public const string WeaponSustainer = "weapon.sustainer";
    public const string WeaponExhaust = "weapon.exhaust";
    public const string WeaponFar = "weapon.far";
    /// <summary>Torpedo propellers, and missiles leaving a submerged submarine.</summary>
    public const string WeaponProp = "weapon.prop";
    /// <summary>Torpedo seekers and sonobuoys.</summary>
    public const string WeaponSonar = "weapon.sonar";
    /// <summary>A launcher's hatch opening.</summary>
    public const string WeaponHatch = "weapon.hatch";
    public const string Noisemaker = "countermeasure.noisemaker";
    public const string Chaff = "countermeasure.chaff";

    /// <summary>
    /// Every effect sound (guns, launches, explosions, hits, splashes, crashes, fires, sinking), as <c>effect.&lt;name&gt;</c>:
    /// the effect's class in the game's effects.ini, else its prefab's name.
    /// </summary>
    public const string Effect = "effect";
    /// <summary>The distant layer the game blends in for large explosions.</summary>
    public const string EffectFar = "effect.far";

    public const string Sea = "environment.sea";
    public const string Underwater = "environment.underwater";
    public const string Thunder = "weather.thunder";
    /// <summary>The game plays no rain sound (0.9.3): its start and stop are reported without a source, for mods that add one.</summary>
    public const string Rain = "weather.rain";
    /// <summary>The game plays no snow sound (0.9.3): its start and stop are reported without a source, for mods that add one.</summary>
    public const string Snow = "weather.snow";

    /// <summary>A crew or unit voice line; the key is its voice.ini key.</summary>
    public const string VoiceLine = "voice.line";
    /// <summary>A message of a mission's radio sequence; the key is the sequence's name.</summary>
    public const string RadioSequence = "radio.sequence";

    /// <summary>A music track; the key is its group (nato, wp, night, victory, defeat, strategicmap, mainmenu) and name.</summary>
    public const string Music = "music.track";

    public const string Teletype = "ui.teletype";
    public const string SensorFilter = "ui.sensor-filter";
    public const string EditorAudition = "ui.editor-audition";
    public const string TutorialVideo = "video.tutorial";

    private static readonly SoundPoint[] all =
    {
        Unit(VesselEngine), Unit(VesselProp), Unit(VesselFlow), Unit(VesselSonar),
        Unit(SubEngine), Unit(SubAuxEngine), Unit(SubProp), Unit(SubFlow), Unit(SubSonar),
        Unit(AircraftEngine), Unit(AircraftExhaust), Unit(AircraftFar), Unit(AircraftAfterburner), Unit(AircraftGears), Unit(AircraftFlaps),
        Unit(HelicopterPowerUp), Unit(HelicopterEngine), Unit(HelicopterRotorIdle), Unit(HelicopterRotorFlight), Unit(HelicopterSonar),
        Unit(LandAmbient), Unit(BiologicSong),
        Weapon(WeaponBooster), Weapon(WeaponSustainer), Weapon(WeaponExhaust), Weapon(WeaponFar), Weapon(WeaponProp), Weapon(WeaponSonar),
        Weapon(WeaponHatch), Weapon(Noisemaker), Weapon(Chaff),
        new(Effect, SoundDomain.Effects, family: true), new(EffectFar, SoundDomain.Effects),
        new(Sea, SoundDomain.Environment), new(Underwater, SoundDomain.Environment), new(Thunder, SoundDomain.Environment),
        new(Rain, SoundDomain.Environment), new(Snow, SoundDomain.Environment),
        new(VoiceLine, SoundDomain.Voice), new(RadioSequence, SoundDomain.Voice),
        new(Music, SoundDomain.Music),
        new(Teletype, SoundDomain.Interface), new(SensorFilter, SoundDomain.Interface), new(EditorAudition, SoundDomain.Interface),
        new(TutorialVideo, SoundDomain.Interface),
    };

    private static readonly SoundVerb[] observeOnly = { SoundVerb.Observe };

    internal static IReadOnlyList<SoundPoint> All => all;

    /// <summary>The verbs this Keel offers on a domain's points (level 1: Observe everywhere).</summary>
    internal static SoundVerb[] VerbsOf(SoundDomain domain) => observeOnly;

    private static readonly Dictionary<string, SoundPoint> found = new(StringComparer.Ordinal);   // each sound event asks once

    internal static SoundPoint Find(string name)
    {
        if (name == null)
            return null;
        if (found.TryGetValue(name, out SoundPoint hit))
            return hit;
        string n = PointNames.Normalize(name);
        hit = n == null ? null : all.FirstOrDefault(p => p.Name == n) ?? all.FirstOrDefault(p => p.Family && PointNames.Matches(p.Name, n));
        found[name] = hit;
        return hit;
    }

    /// <summary>True when a pattern names a point, a family member or a branch with points below it.</summary>
    internal static bool Covers(string pattern) => all.Any(p => PointNames.Related(pattern, p.Name));

    private static SoundPoint Unit(string name) => new(name, SoundDomain.Units);

    private static SoundPoint Weapon(string name) => new(name, SoundDomain.Weapons);
}
