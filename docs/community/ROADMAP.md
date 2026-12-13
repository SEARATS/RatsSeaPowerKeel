# Keel roadmap

This file is the plan and lives here on GitHub. It is discussed in Discord: one thread per wave in `#proposals`, and the
`#roadmap` post links here.

## Wave 0: ship what is already done

- [x] Keel's loading window counts mods with errors again (0.7.0)
- [x] No flat-map warning for mods' other-map builds on 0.9.x (0.7.0)
- [x] Anchor Chain 1.2.0's FindFile works under Keel (0.7.0)
- [x] Install without an exe, with the by-hand and Linux steps ([install](../install.md), merged, next release)
- [x] An install video for the by-hand way ([by hand](https://youtu.be/zgh4juVfNAw), [Linux](https://youtu.be/m3LcgFdr7NY))
- [x] Every release links its VirusTotal results; the GitHub release carries the same files and the source
- [x] Every release lists a SHA-256 checksum per file, so anyone can check the download and compare it with their own build

## Wave 1: small wins

- [x] Mod Manager Restart keeps the launch options (Linux loses `WINEDLLOVERRIDES`, Keel issue #4; PR #18, next release)
- [ ] Start with the first partner mods ([partner-mods](partner-mods.md)): each one runs under Keel, and its author says what it needs
- [ ] A Tester role in Discord: players who try a Keel build before it ships, named in the release post if they want
- [ ] Contributors listed in Keel's README credits and in its report window
- [ ] Log lines name their mod: a warning or error in the game's log shows which mod wrote it (from the call's stack), and a
  "Method not found" names the mod whose DLL uses that member (Keel already checks every DLL against the running build)
- [ ] Mod notices: a mod tells its players what to adapt after an update ("settings reset, pick your crew again"), from a
  `keel-notices.txt` in its folder or a call at run time; the game draws it as a card next to What's new (info or amber),
  once per mod version, it stays until its x is clicked, and the report window keeps every notice

## Mods we start with

Who we start with (partners, wanted modders): [partner-mods.md](partner-mods.md).

## Wave 2: Keel becomes the interface

- [ ] Anchor Chain carried on inside Keel; Anchor Chain 1.3 offers the switch ([Anchor Chain PR #33](https://github.com/SeaPower-Modders/AnchorChain/pull/33), waiting for its merge and release) 
- [ ] Conflict finder: the report names two mods patching the same game method 
- [ ] Per-mod start and frame cost in the report; safe start (game + Keel only) 
- [ ] Declared dependencies and a load order Keel sorts itself 
- [x] Early start before the load screen (`StartEarly` 0.5.0, `BlockingStart` PR #9, splash preparation PR #16 by agm-114, Anchor Chain issue #32)
- [ ] Compatibility list: which known mods run on which game build under Keel, filled from Keel's reports (with consent)
- [ ] Safety check at load: the report lists what each mod's code can reach (start programs, the network, files outside
  the game and its save folder, the registry, code loaded from bytes), and Keel asks once before such a mod starts the
  first time. A .NET mod cannot be fully fenced in inside the game: Keel makes this visible, it cannot make it impossible
- [ ] After each game update a post in `#game-updates`: what changed and when Keel's update is out

## Wave 3: the stable mod API

- [ ] Game events from Keel: mission start/end, unit selected, contact detected, time compression 
- [ ] Version adapters per game build, so a mod built for an older build keeps running; frame time measured from the start 
  - how adapters work (pass-through, permanent, timed with retirement, Keel extras): [diagrams](diagrams.md)
- [ ] Compat packs, next to the adapters: a pack (first: Modern Naval Operations) keeps mods that do not use the Keel API
  running on a new build with modified copies of their DLLs; only with the player's Trust, every copy checked by Keel, a caution
  box while modified copies run, authors can opt out (`Keel.NoCompatPack`). In review: PR #35 by SEST-DEV; how it fits: [diagrams](diagrams.md)

  ![Keel as the interface: adapters at every call, the compat pack slot before loading](pictures/keel-interface.png)

- [ ] Keel Sound: the game's whole sound behind one interface, for every sound mod ([Keel Sound](../sound.md))
  - every sound by name (units, weapons, effects, environment, voice, music, interface), the same verbs on each: observe,
    replace, mute, shape, layer, take over
  - services: buses with their own sliders, the game's state, clips, playing, one speech net, game events
  - stages 1 to 4 built on branch `keel-sound-stage1` (not released, not run in the game yet):
    - stage 1: the names, the services and observe on every sound
    - stage 2: voice lines and radio sequences (speech net, take over, replace); R.A.T.S. Radio Net moves onto it
    - stage 3: units, weapons, effects, environment (replace, mute, shape, layer, take over); sound overhauls such as VOPSound
    - stage 4: music, interface, video
  - later: Keel extras a player switches on (music from mod folders)
- [ ] One shared settings page for all mods in the game's Options ; agm-114's settings and UI prototypes from his own mod are the starting point
- [ ] Shared UI bar and hotkey manager 
  - one small toolbar with an icon per mod (set by the mod) that opens that mod's window
  - a hotkey page where players set every mod's keys; mods join on their own, but it may have to cover every mod that reads keys, since clashing keys cause too much odd behaviour
- [ ] API promise: a versioned API; a part marked old keeps working for at least two game updates, announced ahead 
- [ ] "Build on Keel" guide and one example mod; a porting checklist for moving a mod from game internals onto Keel's events 
- [ ] Shared timestamped logging, and crash reports routed to the author, for mods that build on the API (only those can be told apart) 

- [ ] Crash hunting mode, off by default: a memory monitor and debug harness for access-violation crashes, because a mod
  named in `Keel-crash.txt` is not always the one at fault

After Wave 3 a game update only needs a Keel update; the mods on its API keep running. The model is
[KSP Realism Overhaul](https://github.com/KSP-RO), which has given Kerbal Space Program a stable shared base for twelve years.

## On the horizon

- A code signing certificate for KeelSetup.exe

## Community

How we work, the partner mods, what went wrong in November and the topics still open: [the community folder](README.md).
