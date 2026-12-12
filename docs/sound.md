# Keel Sound

The game's whole sound for mods, by name, through Keel: one interface for every sound mod instead of each one patching the game.

| | |
|---|---|
| Level | 1: the model, the services and **Observe** on every sound (stages 2 to 4: [ROADMAP](community/ROADMAP.md)) |
| DLL | `SeaPowerKeel.Sound.dll`, next to `SeaPowerKeel.dll` in Keel's folder; Keel starts it before any mod |
| Needs | Keel with Keel Sound (the release after 0.9.0) |
| Costs | nothing until a mod asks: Keel hooks a game part only when a mod first wants a sound or event that needs it |
| Game builds | every lookup is by name; a part a build lacks makes only its sounds unavailable, and Keel's report says which |
| Source | `src/SeaPowerKeel.Sound/` |

## Use it

- Reference `SeaPowerKeel.Sound.dll` from Keel's folder with `<Private>false</Private>` (never ship a copy)
- List Keel as your Workshop item's required item ([for mod authors](for-mod-authors.md))
- Subscribe in your mod's start: Keel hooks the game parts a name needs only then, and sounds that started before are not reported
- Call it from the main thread
- Keep Keel Sound calls in their own class: a player whose Keel has no Keel Sound then only loses that class, not your mod

```csharp
using System.IO;
using SeaPowerKeel.Sound;
using UnityEngine;

internal static class MySounds
{
    private static SoundBus alarms;
    private static AudioClip alarm;

    public static void Start(string modFolder)
    {
        if (!KeelSound.Running)
            return;
        KeelSound.Observe(SoundPoints.VesselEngine, e => Debug.Log($"{e.Kind} {e.Name} on {e.Unit?.name}"));
        KeelSound.Observe("effect", e => Debug.Log($"{e.Name} ({e.Key}) at {e.Position}"));
        alarms = KeelSound.Buses.Register("mymod.alarms", "My Mod alarms", GameBus.Effects);
        KeelSound.Clips.Load(Path.Combine(modFolder, "alarm.ogg"), clip => alarm = clip);
        KeelSound.Events.On(GameEventKind.MissileInbound, e =>
            KeelSound.Play(new SoundRequest { Clip = alarm, ModBus = alarms, Follow = e.Unit?.transform }));
    }
}
```

## Sound points

Each sound of the game has one name (`SoundPoints` has them as constants). A mod observes one name, a branch (`unit`,
`unit.vessel`, `effect`) or `*`.

| Name | What | Bus |
|---|---|---|
| `unit.vessel.engine`, `.prop`, `.flow`, `.sonar` | a ship's loops | Effects, sonar on Sonar |
| `unit.sub.engine`, `.aux-engine`, `.prop`, `.flow`, `.sonar` | a submarine's loops | Effects, sonar on Sonar |
| `unit.aircraft.engine`, `.exhaust`, `.far`, `.afterburner`, `.gears`, `.flaps` | an aircraft's loops (the game never plays gears and flaps) | Effects |
| `unit.helicopter.power-up`, `.engine`, `.rotor-idle`, `.rotor-flight`, `.sonar` | a helicopter's loops | Effects, sonar on Sonar |
| `unit.land.ambient` | a land unit's loop | Effects |
| `unit.biologic.song` | whales and other sea life | Sonar |
| `weapon.booster`, `.sustainer`, `.exhaust`, `.far`, `.prop`, `.sonar` | a weapon in flight or in the water | Effects, sonar on Sonar |
| `weapon.hatch` | a launcher hatch opening | Effects |
| `countermeasure.noisemaker`, `countermeasure.chaff` | decoys | Sonar, Effects |
| `effect.<class>` | one-shots and effect loops: explosions, guns, fires, splashes (`<class>` = the effect's class in the game's data, else its prefab) | Effects |
| `effect.far` | the far version of a distant effect | Effects |
| `environment.sea`, `environment.underwater` | the ambience | Environment |
| `weather.thunder` | thunder | Effects |
| `weather.rain`, `weather.snow` | start and stop only: the game has no sound for them | - |
| `voice.line` | a voice line (Key: its voice.ini key); Queued, then Started at its first clip, Stopped at its end | Voice |
| `radio.sequence` | a mission's radio message (Key: the sequence) | Voice |
| `music.track` | a music track (Key: side/name) | Music |
| `ui.teletype`, `ui.sensor-filter`, `ui.editor-audition` | interface sounds (the filter click comes as Started only) | Effects, Master |
| `video.tutorial` | the tutorial video plays or stops (its sound runs outside the game's mixer) | - |

- `KeelSound.Point(name)` gives a point with `Available` and, when not, `Unavailable` (why)
- A sound counts as playing while its source plays, unmuted, above zero volume: the game mutes many loops instead of stopping them

## Observe

| `SoundEvent` | |
|---|---|
| `Kind` | Queued (voice), Started, Changed (another clip on the same source), Stopped |
| `Name`, `Point` | the full name (`effect.explosion-large`) and its point (`effect`) |
| `Key` | the game's key (voice line, effect class, sequence, track), else the clip's name |
| `Source`, `Clip`, `Bus` | the game's source (null for a queued line), its clip, its bus |
| `Position`, `Unit` | where it sounds (world space), the unit or weapon it belongs to (a Unity component, or null) |
| `Replay` | the game plays a replay |

## Services

| Service | What |
|---|---|
| `KeelSound.Buses` | the game's groups (`Group(GameBus)`), its sliders (`Volume(GameBus)`), `Register` a bus of your own with a slider on Keel's Options tab, `OnChange` |
| `KeelSound.State` | `Paused`, `Underwater`, `TimeCompression`, `Replay`, `InMission`, `Listener`, `ListenerUnit`; `OnChange` |
| `KeelSound.Clips` | `Game(path)` the game's clips (also the ones it ships and never plays), `Load` a .wav/.ogg/.mp3 once for all mods (256 MB cache), `Add`/`Get` clips a mod made |
| `KeelSound.Play` | a `SoundRequest` on a bus: 2D, at a position or following a unit; distances in metres; `SpeedOfSound` delays it like the game's own distant sounds; returns a `SoundHandle` (volume, pitch, stop) |
| `KeelSound.Events` | game events (below); `Unavailable(kind)` says why one is off on this build |

## Game events

`KeelSound.Events.On(kind, handler)`: `Unit` is who it happened to, `Other` the other side, `Detail` the game's word.

| Group | Events |
|---|---|
| Mission | MissionStarted, MissionEnded, MissionUnloaded |
| Alert and orders | AlertRaised, AlertCancelled (computer sides), EmconChanged (on/off), EngageOrder (Other: target), WeaponStatusChanged (Free/Tight/Hold) |
| Air operations | AirOpsStarted, AirOpsEnded, AircraftLaunched, AircraftRecovered (Unit: aircraft, Other: ship) |
| Weapons | WeaponFired (Other: weapon, Detail: type), GunFired (one round), CiwsFired, Hit (Other: shooter, Position: hit point) |
| Threats | UnderFire (Other: shooter), MissileInbound, TorpedoInbound (Other: the weapon) |
| Damage | FireStarted (Detail: size), FireOut, FloodingStarted (Detail: how bad), FloodingStopped, RepairStarted, RepairFinished (3 s without work) |
| Loss | CollisionAvoidance (Other: the unit avoided; the game has no ship collisions), AbandonShip, Destroyed |

## When a game update breaks a part

- `dotnet run -c Release --project tools/offline-check -- --soundcheck "<Managed>"` looks up every game part Keel Sound hooks or
  reads, without the game; a FAIL names the sound points and events that build loses
- In the game, Keel's report has a Keel Sound section: points and events that are off and why, what mods observe, the hooks placed

## Not yet (later stages)

- Replace, Mute, Shape, Layer, Take over (stage 2: voice and radio; 3: units, weapons, effects, environment; 4: music, interface, video)
- The speech net (stage 2)
