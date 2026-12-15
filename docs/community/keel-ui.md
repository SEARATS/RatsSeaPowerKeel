# Keel UI: one UI layer for every mod

A rough plan, open for discussion. Nothing is built yet. Talk about it in Discord `#proposals`.

## The idea

- Keel gets a UI interface: one easy way for every modder to build settings pages, windows and tabs.
- A mod's UI talks to Keel, not to the game. No game type in the mod: a game update changes Keel's adapters, the mods keep running.
- Everything is drawn by the game, in the game's own style.
- It turns two Wave 3 lines of the [roadmap](ROADMAP.md) into one piece: the shared settings page, and the UI bar with the hotkey manager.
- It is a Keel part of its own, `SeaPowerKeel.UI.dll` next to `SeaPowerKeel.dll`, the way Keel Sound is built (PR #57): started
  before any mod, and it hooks a game screen only when a mod first uses it.

## Where it starts

| What | By | What it brings |
|---|---|---|
| [sp-controls](https://github.com/SEARATS/sp-controls) (Controls & Settings) | agm-114 | about 60 helpers for the game's native controls, windows, a Unit Status tab, typed settings pages |
| Keel's own UI | Keel | the Options tab, message boxes that name the mod, the menu cards |
| R.A.T.S. Rigging | the R.A.T.S. mods | one Options tab per mod |

- **The proposal: sp-controls moves into Keel**, with the changes that needs, and its repo is archived once Keel carries it.
- It is agm-114's work: whether and how it moves is his call. Credit and history come along.
- Today three pieces of code hook the game's Options page, each adding tabs its own way. Keel UI makes that one.

## The yardstick

- rgreat's Alternative mods (Game Interface, Weapons Control, Damage Model, Special Effects) show what a mod needs from a UI
  layer: a full settings window, tabs in Unit Status, controls inside the game's own screens. Their shared kit:
  [SeaPower.AlternativeBase](https://github.com/rgreat/SeaPower.AlternativeBase).
- No code is taken from them. The plan is good when a UI like theirs can be built on it.

## Four layers

Each one is usable on its own.

| Layer | What a mod does | Game or Noesis types in the mod |
|---|---|---|
| Settings | writes a class with `[Setting]` properties; Keel shows the page and saves it | none |
| Places | says where its UI goes, by name (`window`, `unit-status.tab`, `toolbar.button` ...) | none |
| Building blocks | builds the content from Keel's blocks (text, button, table, tabs, slider ...) | none in the end; Noesis controls until then |
| Data | reads Keel's game events and state (unit selected, mission running, pause) | none |

## Places

Every spot a mod's UI can go has one name. A place a game build lacks is unavailable, and Keel's report says which.

| Name | Where |
|---|---|
| `options.page` | the mod's page on the shared settings page |
| `window` | a game window: title bar, close button, drag, resize |
| `window.title-button` | a button in a window's title bar (a gear, a menu) |
| `unit-status.tab` | a tab in the Unit Status window; the mod says for what: own units, contacts, a kind of unit |
| `toolbar.button` | a button next to one of the game's toolbar buttons |
| `overlay` | a framed panel over the screen |
| `message` | a game message box with the mod's name in its top bar |
| `menu.card` | a card at the main menu |
| `main-menu.entry`, `pause-menu.entry` | an entry in the game's menus |
| `mod-bar.button` | the mod's icon on the shared mod bar |
| `hotkeys.page` | the mod's keys on the shared hotkey page |

- **Anchors**: a named spot inside one of the game's own screens where a mod adds a control (the Standing Orders screen, a tab of
  the game's Options, the Task Force Builder). Keel knows where the spot is in each game build; the mod only names it.
- Later, to decide: replacing a game tab, the map (marks under a unit, shapes, picking a target), a unit's right-click menu,
  colour and text on the game's own rows (the weapons panel and its tooltips).

## The settings page

- A class with `[Setting]` properties (yes/no, number, choice) becomes a page. No UI code, no saving code in the mod.
- Keel registers the page after the mod's start: it is the loader and knows every mod.
- One behaviour for every mod's page.
- Built once, for every mod:
  - search over option names, across all mods;
  - a help pane for the row under the mouse;
  - reset per row, revert per group and per page;
  - a mark on every mod and page with edits not applied;
  - pages inside a mod's page; a tab strip that scrolls when the tabs do not fit.
- For pages that are more than a list of options: profiles (named sets of values), table rows, list rows, picker rows (a ship,
  a country), rows that show only while a switch is on, a scripted page for everything else.
- A mod opens its own page from code, for a gear on its window or tab.

## Rules for the API

- No game type in a public signature; in the end no Noesis type either, except one marked way out for a raw control.
- Places and styles by name. One that is missing gives the mod `false`, never an exception.
- It costs nothing until a mod asks.
- What a mod declares at its start is queued until the game's UI is up.
- Built in, not the mod's job:
  - every window and card has its close button top right and stays until the player closes it;
  - a window's top bar carries the mod's name;
  - every key a mod registers also shows as a button or menu entry;
  - the game's hot keys are off while a text box of a mod has the keyboard;
  - a window is kept on the screen, and Keel remembers its place and size.
- A mod's callback that throws is caught and logged under the mod's name, so a crash report names the mod.
- Mods reference the DLL: its public parts only grow (the Wave 3 API promise).

## How a mod would look (sketch, every name open)

```csharp
using SeaPowerKeel.UI;

public class FuelSettings
{
    [Setting("Show labels")] public bool ShowLabels { get; set; } = true;
    [Setting("Refresh interval (s)", Minimum = 1, Maximum = 30)] public int RefreshSeconds { get; set; } = 5;
}

internal static class FuelUi
{
    public static void Start(string modId)
    {
        if (!KeelUI.Running)
            return;
        KeelUI.Settings.Page<FuelSettings>(modId, "Fuel Plan", applied => Apply(applied));
        UiWindow window = KeelUI.Window(modId, "Fuel plan", ui => ui.Stack(
            ui.Text("Tankers on station"),
            ui.Table(Rows, ui.TextColumn("Unit", r => r.Name), ui.ProgressColumn("Fuel", r => r.Fuel)),
            ui.Button("Refresh", Refresh)));
        KeelUI.Place(UiPlaces.ModBarButton, modId, "Fuel plan", window.Toggle);
    }
}
```

## Stages

| Stage | What | Done when |
|---|---|---|
| 1 | Move in: the part, the shared settings page with `[Setting]` models, Keel's and Rigging's tabs on the same page, the helpers as they are | mods show their pages through Keel |
| 2 | Places by name, the built-in rules, the settings extras (search, help pane, reset and revert, marks) | no game type left in a public signature |
| 3 | Keel's own building blocks; data through Keel's events and state | a mod builds a window without a Noesis or game reference |
| 4 | The mod bar and the hotkey page | every mod's window and keys reachable from one place |
| 5 | Clean-up: one copy of everything, sp-controls archived | nothing hooks the Options page but Keel |

## Open questions

- How strict: Keel's own building blocks, or the Noesis helpers public for good?
- Settings behaviour: a draft with Accept and Revert like the game, or apply at once like Keel's tab today?
- Where the values live: a Keel file per mod, or BepInEx config entries?
- Where the page sits: one "Mods" tab in the game's Options, or an own window opened from a menu entry?
- Languages: follow the game's language with texts per mod; one extra language choice for all mods or not?
- sp-controls: its history and credit, its Workshop item, and the mods that use it today (Deck Tweaks, Amphibs, UNREP, Observer).
- Window handling (memory, snap, levels, look): a shared service in Keel UI later, or left to the mods that do it today?
- How far anchors go in the first version: only the spots a mod asks for?
