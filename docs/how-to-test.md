# Testing Keel - for people and for AI agents (Claude, Codex ...)

How a change to Keel is tested, from a fresh clone to a written result. Written so an AI agent can follow it step by step
without asking; people can follow it the same way. Build commands and the layout: [building.md](building.md).

## Ground rules

- **Never test in the game you play.** Every game test runs in a test machine: the R.A.T.S. Test Rig VM (Windows) or a second
  Linux user / the Linux rig script (below). Your own install stays untouched.
- **Rounds, not single changes**: implement everything, run the offline checks until green, write one test plan, run it in one
  game session, write down every finding, fix them all, then the next round. A game start costs about a minute, a mission two more.
- **Count the game starts first.** A plan is written per game start (A, B, C ...), not per feature: everything one running game
  can show is checked in that game. Prepare with the game closed so the start already shows what a row needs.
- **No retry starts**: a row that fails is written down as seen; the fixes come after the whole plan.
- **Agents**: no game start, no click and no key press on a person's own PC without their OK in that moment. In the test VM the
  person's "test on your own" is the OK for the whole plan. Never type a person's passwords or Steam login; they sign in themselves.
- **Keep no secrets in a test machine**: no tokens, no SSH keys, no personal mail or Steam login you would not want there.
- **Other authors' mods are untrusted**: test them only in the VM, and put the VM's clean copy back afterwards.

## 1. Set up (once)

| Step | How |
|---|---|
| Tools | .NET SDK 8 (`global.json` pins 8.0.4xx), git, PowerShell 5.1+, Python 3 for `tools/release-check.py` |
| Clone | `git clone https://github.com/SEARATS/RatsSeaPowerKeel` and `git submodule update --init` (method history) |
| Game files to compile and check against | Sea Power on Steam, current main (public) branch; its `Sea Power_Data\Managed` folder and `BepInEx\core` (`tools/bepinex.ps1` fetches BepInEx 5.4.23.2, hash checked) |
| Test machine, Windows | R.A.T.S. Test Rig: a Hyper-V Windows 11 VM built by script, internet only, a share of your graphics card, Steam inside, a clean copy to go back to. Repo `struckl/SeaPowerTestRig` (ask in the [R.A.T.S. Discord](https://discord.gg/CzuHd4f8Yf) for access while it is private); one command: `windows\setup.ps1 -Iso <Win11.iso>`, about an hour |
| Test machine, Linux | the Test Rig's `linux/rig.sh status / install / restore` under Steam + Proton; best as a second Linux user with its own Steam |
| Inside the VM | sign in to Steam (a second Steam account with Family Sharing keeps your PC's Steam signed in), install Sea Power, subscribe to Keel, then `windows\clean-copy.ps1 -Save -Yes` |

## 2. Offline checks (no game, run them every time)

```
dotnet build src/SeaPowerKeel/SeaPowerKeel.csproj -c Release
dotnet run -c Release --project tools/offline-check -- --selftest "<Managed>" "<Sea Power>\BepInEx\core"
dotnet run -c Release --project tools/offline-check -- --inicheck "<Managed>"
dotnet run -c Release --project tools/offline-check -- "<Managed>" "<Sea Power>\BepInEx\core" "<folder with mod copies>"
```

| Check | Catches |
|---|---|
| Build | compile errors against the game's current `Managed` DLLs |
| `--selftest` | Keel's own logic on stand-in mods (scanner, entry point, start order, `[ACConfig]`, Anchor Chain hand-over), about 200 checks |
| `--inicheck` | whether the game's `IniHandler` still has what `[ACConfig]` needs |
| A mod folder | how Keel would treat real mods (missing members, start order); copy Workshop items into a temp folder first, never point it at the live Workshop folder of your own game |
| `tools/recovery-fixtures` | startup-failure and rollback behaviour in a real game (its README; disposable, never in normal play) |

All green before any game start.

## 3. Write the test plan

- One file per round, kept out of this repo (plans, records and test shots are not for players): a table `# / Check / Pass when`,
  plus *Before* (setup) and *After* (put back), and the number of game starts.
- Every change of the round gets a row; each row names the mission that can reach it (a submarine row needs a submarine mission).
- Pass-when texts use Keel's own words (a start that throws is FAILED, red; errors are amber).
- Rows that need no game (setup, files, restore) run with the game closed.

## 4. Put the build into the test machine

- `tools/package.ps1` stages `dist\SeaPowerKeel\`; copy its files over Keel's Workshop folder inside the VM
  (`steamapps\workshop\content\1286220\3835527459`), with the game closed. Keep a copy of what you replace and put it back after.
- Fresh install path: KeelSetup.exe from that folder, or by hand: BepInEx zip into the game folder + `SeaPowerKeel.Stub.dll`
  into `BepInEx\plugins`. Linux: `rig.sh install` (sets the launch option `WINEDLLOVERRIDES="winhttp=n,b" %command%` with Steam closed).
- From this PC: `windows\vm-run.ps1 -Command "..."` runs a command in the VM, `windows\vm-desktop.ps1 -Command "..."` runs it on
  the signed-in desktop (Steam, the game). Linux VM: SSH, with `DISPLAY` set to the session's display for the game.

## 5. Run it: watch the log, not the clock

`<Sea Power>\BepInEx\LogOutput.log` is new at every start; only the file written by this start counts. Match each signal with its
log prefix `Keel]` (What's new also logs CHANGELOG lines that can contain the same words).

| Log line | Means |
|---|---|
| `Keel] Game message box: <first words>` | a game message box is up now: take a screenshot, then click it |
| `The game's mod version dialog is shown with Keel's list.` | the game's version question is up: click Ignore |
| `Start-up load screen done` | the game's load screen ended; Keel starts mods next |
| `Started N plugin(s) in ... ms` | all code mods started |
| `Mods menu: Restart button and Reload follow-up ready.` | main menu is up and usable |
| `Menu cards: the game draws the Keel card now` | the loading window handed over to the Keel card |

- Boxes that block a start: the version question (Ignore), a mod's own error box (OK), the News window (its X). Look at a
  screenshot before waiting longer.
- Never click main-menu entries by a fixed position: mods add entries. Find them on a fresh screenshot. Esc does not leave a menu
  page; click its Back.
- Load missions only from a settled main menu (a load mid-mission or right after start can crash the game).
- Linux VM: switch the screensaver and screen lock off; a blank screen stalls the game at "Starting the game's web view".
- Read the result in `BepInEx\Keel-report.txt` (every mod's state, line 1 = game build), `Keel-log.txt` (with times), and the error
  count: lines starting with `[Error` in `LogOutput.log`.
- Things only real play reaches (damage, late contacts, campaign ends): write "not run", never claim them.

## 6. Record and put back

- One row per check: GREEN / RED + what was seen, short and past tense; how many game starts were made.
- A finding that the plan or this file got wrong is fixed here in the same round.
- Put back everything you changed (mod list, configs, `Keel-seen.txt`, replaced files), with the game closed: a running game
  writes its own mod list back when it closes. After tests with other authors' mods: `windows\clean-copy.ps1 -Yes`.
- Report: a PR comment or the [R.A.T.S. feedback board](https://hub.sewerlabs.dev/s/keel) with the table, the game version and
  the mod versions from Keel's report. No screenshots with other people's names in them (Discord overlay, chats).

## Releases

- Merges never bump the version; they add bullets under `## Unreleased` in the CHANGELOG. A release is a deliberate snapshot,
  tested from its tag: [community/releases.md](community/releases.md).
