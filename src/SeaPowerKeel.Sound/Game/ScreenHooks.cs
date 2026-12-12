using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SeaPowerKeel.Sound.Game;

/// <summary>
/// The hooks outside the 3D world's sound: queued voice lines, music tracks, the screens' sounds, the tutorial video and the
/// game's volume sliders. The playing and stopping of voice and radio lines is read by watchers (Watchers.cs).
/// </summary>
internal static class ScreenHooks
{
    /// <summary>The name a bus hook serves: placed when a mod listens for volume changes.</summary>
    internal const string Buses = "buses";

    private static bool videoOn;

    public static IEnumerable<Hook> Hooks()
    {
        Type me = typeof(ScreenHooks);
        yield return new Hook("SeaPower.VoiceMessage", "QueueTransmission", null, me, nameof(Queued), null, new[] { SoundPoints.VoiceLine });
        yield return new Hook("SeaPower.MusicManager", "CreateAudioSource", null, me, null, nameof(TrackMade), new[] { SoundPoints.Music }, AdoptMusic);
        yield return new Hook("SeaPower.RichMissionMessages", "CreateNavalMessageTeletypeAudioSource", Array.Empty<string>(), me, null, nameof(TeletypeMade),
            new[] { SoundPoints.Teletype });
        yield return new Hook("FullscreenShaderToggleCycle", "CycleMaterial", Array.Empty<string>(), me, null, nameof(FilterSwitched), new[] { SoundPoints.SensorFilter });
        yield return new Hook("SeapowerUI.ViewModels.EffectsTabViewModel", "Audition", new[] { "System.String" }, me, null, nameof(Auditioned),
            new[] { SoundPoints.EditorAudition });
        yield return new Hook("SeapowerUI.TutorialMenuView", "OnMouseDownPlayMedia", null, me, null, nameof(VideoPlays), new[] { SoundPoints.TutorialVideo });
        foreach (string stop in new[] { "OnMouseDownPauseMedia", "OnMouseDownStopMedia", "Element_MediaEnded", "SetMediaElementSource" })
            yield return new Hook("SeapowerUI.TutorialMenuView", stop, null, me, null, nameof(VideoStops), new[] { SoundPoints.TutorialVideo });
        yield return new Hook("SeaPower.OptionsManager", "ApplyOptions", Array.Empty<string>(), me, null, nameof(VolumesApplied), new[] { Buses });
    }

    // QueueTransmission(string key, ObjectBase speaker, string nation, List<VoiceClipData> clips): the game may still drop it.
    private static void Queued(object[] __args) => WeaponHooks.Guard("voice", () =>
    {
        Component speaker = __args[1] as Component;
        SourceRegistry.Raise(new SourceTag(SoundPoints.VoiceLine, speaker, GameBus.Voice, __args[0] as string), SoundEventKind.Queued, null, null,
            speaker != null ? speaker.transform.position : Vector3.zero);
    });

    // CreateAudioSource(MusicClipData data, bool loop) adds a new source and fades it in over the one before.
    private static void TrackMade(object __instance, object[] __args) => WeaponHooks.Guard("music", () =>
        SoundHost.Registry.Add(GameTypes.Items(__instance, "_audioSources").LastOrDefault() as AudioSource, MusicTag(__args[0])));

    private static void AdoptMusic()
    {
        object music = GameTypes.Single("SeaPower.MusicManager");
        foreach (object s in GameTypes.Items(music, "_audioSources"))
            SoundHost.Registry.Add(s as AudioSource, MusicTag(GameTypes.Member(music, "_selectedMusic")));
    }

    private static SourceTag MusicTag(object track) =>
        new(SoundPoints.Music, null, GameBus.Music, $"{GameTypes.Member(track, "_side")}/{GameTypes.Member(track, "_name")}");

    private static void TeletypeMade(AudioSource __result) =>
        SoundHost.Registry.AddOnce(__result, new SourceTag(SoundPoints.Teletype, null, GameBus.Effects));

    // The click is a PlayOneShot on the camera's source, which isPlaying does not show: it is reported as started only.
    private static void FilterSwitched(object __instance) => WeaponHooks.Guard("sensor filter", () =>
    {
        AudioSource source = GameTypes.Source(__instance, "audioSource");
        AudioClip click = GameTypes.Member(__instance, "switchSound") as AudioClip;
        if (source != null && click != null)
            SourceRegistry.Raise(new SourceTag(SoundPoints.SensorFilter, null, GameBus.Master), SoundEventKind.Started, source, click, source.transform.position);
    });

    // The editor's audition source has no mixer group: only the master volume applies to it.
    private static void Auditioned(object __instance, object[] __args) =>
        SoundHost.Registry.AddOnce(GameTypes.Source(__instance, "_audition"), new SourceTag(SoundPoints.EditorAudition, null, GameBus.Master, __args[0] as string));

    // The tutorial video's sound is played by the UI (Noesis), outside the game's mixer: only its start and stop are known.
    private static void VideoPlays() => Video(true);

    private static void VideoStops() => Video(false);

    private static void Video(bool on)
    {
        if (on == videoOn)
            return;
        videoOn = on;
        SourceRegistry.Raise(new SourceTag(SoundPoints.TutorialVideo, null, GameBus.Master), on ? SoundEventKind.Started : SoundEventKind.Stopped, null, null, Vector3.zero);
    }

    private static void VolumesApplied() => KeelSound.Buses.Changed();
}
