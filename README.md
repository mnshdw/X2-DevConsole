# Dev Console - Xenonauts 2 mod

A debug mod for [Xenonauts 2](https://store.steampowered.com/app/538030/Xenonauts_2/). Provides actions otherwise unavailable to players.

## Install

1. Download the latest `dev_console-*.zip` from the [Releases page](https://github.com/mnshdw/X2-DevConsole/releases).
2. Extract into your Xenonauts 2 user mods folder:
   - **Windows:** `Documents\My Games\Xenonauts 2\Mods\`
   - **Linux (Steam Proton):** `~/.local/share/Steam/steamapps/compatdata/538030/pfx/drive_c/users/steamuser/AppData/LocalLow/Goldhawk Interactive/Xenonauts 2/`
3. Launch Xenonauts 2 -> main menu -> **Mods** -> enable **Dev Console** -> restart.

## Usage

Press **Alt+G** in-game to toggle the console overlay. Type `help` to list available commands. Press **Esc** to close.

Press **Alt+H** (or type `gui`) to open the graphical panel: a movable window with tabs and buttons for every command:

- **Resources** - Cash, Operation Points, and per-base Alloys/Alenium: type an amount (`100k`, `2m` accepted) then *Add* / *Remove*
- **Bases** - construction speed presets (x1 to x100) or a custom multiplier, and every building under construction with a progress bar, time left, and *Finish* buttons
- **Research** / **Engineering** - projects grouped by status with a filter, a *Finish* button per project, and *Finish everything* (asks for a second click)
- **Soldiers** / **Aircraft** - team table with state (injured, medical bay, damaged, refuelling), health/hull and fuel gauges, filters (search, personnel kind - soldiers by default, vehicles such as sentry guns and MARS, scientists, engineers - state, base and loadout profile drop-downs), click a column header to sort; check boxes and bulk actions (heal or repair the selection or everyone who needs it, main stats for the selection, added or set to a value). A name opens the unit sheet: -5/-1/+1/+5 buttons per stat, a typed value to add (*Add*) or to give exactly (*Set*, eg. all main stats at 80), restore buttons, and ‹ › to go to the previous or next unit without going back to the list (soldiers base by base). *Aircraft* also adds a new aircraft of any type to a free hangar. In the Geoscape, healing sets health to full and clears injuries, so the game releases the soldier from the medical bay
- **Panic** - panic per region with a bar, *Add* / *Remove* per region or for all regions
- **Items** - any campaign item, by category (weapons, ammo, armour...) and search, with *In stock only*; items the base holds come first; stock in the chosen base, *Add* / *Remove*, pages of 60, click a column header to sort
- **Combat** - stun or kill all aliens, reload or heal the selected unit, X-ray toggle; targeted actions (stun, kill, heal, teleport the selected unit, spawn an alien of a chosen species and rank) are armed with a button, then applied by hovering the target on the map and pressing **Z** (read nowhere by the game, so camera keys and the game's own cheat keys keep working); **Esc** disarms. Healing restores health, clears stun and stops bleeding, without refilling time units
- **Shortcuts** - change the console (Alt+G), panel (Alt+H) and target (Z) shortcuts; keys of the game's cheat mode are refused, so its cheats keep working: click *Change*, then press the new combination; *Default* and *Reset all* restore them. They are saved in `hotkeys.json` in the mod folder
- Base pickers are drop-downs, so any number of bases fits

Every panel action is also written to the console log. While the console or a panel text field has focus, the game's keyboard shortcuts are muted, and clicks or mouse-wheel scrolls on the console or the panel no longer reach the game underneath. Closing the panel (button, Alt+H, Esc, `gui`) releases all of that at once. The game never receives the key of a Dev Console shortcut: with the game's debug UI on, the H of Alt+H would otherwise also open the game's debug panel.

The panel follows the game's language: English, French, and machine translations for the other game languages (German, Spanish, Polish, Brazilian Portuguese, Russian, Japanese, Korean, Simplified and Traditional Chinese). A missing language or string falls back to English. Console commands and their output stay in English. See [Localization/README.md](Localization/README.md) to fix or add a translation, including how to try one without rebuilding.

### Commands

**Global** (always available):

- `help` - list all commands
- `clear` - clear the console

Note: commands that take `<name>` match with case-insensitive substring, for example `john` matches `John Russel`, `lase` matches `Laser`.

The console will print candidates when there are multiple matches. Rank prefixes (eg. `PVT.`/`CPL.`) are not part of the name.

**Geoscape**:

- `funds <delta>` - add or remove Cash (e.g. `funds 5000`, `funds -1000`)
- `op <delta>` - add or remove Operation Points
- `alloys <delta> [base]` - add or remove Alloys
- `alenium <delta> [base]` - add or remove Alenium
- `panic <delta> <region|all>` - add or remove regional panic (e.g. `panic -10 all`, `panic 5 africa`); `panic ?` lists region IDs, names, current panic, and status
- `item <delta> <item> [base]` - add or remove items in base stores (e.g. `item 10 alloys`); `item ? [filter]` searches available item paths and names
- `stat <stat|all> <delta> <name>` - adjust unit stats (eg. `stat strength 5 jones`, `stat all -2 moon`, `stat fuel 50 angel`); `stat ?` lists stats per kind
- `restore <stat|all> <name>` - restore stats; for soldiers `health`, `timeunits`; for aircrafts `health`, `fuel`, `armor`; `restore ?` lists stats
- `aircraft add <type> [base]` - spawn an aircraft into an empty hangar, ignoring research and cost (eg. `aircraft add phantom`); `aircraft add ?` lists aircraft types, with no `base` arg, picks the first base with a free hangar
- `research complete [<name>|all] [@<base>]` - finish research projects; with no arg, every in-progress one (all bases); `<name>` one project; `all` every project; `@<base>` the base credited by `<name>` and `all` (default: the first base); `?` lists projects
  - in-progress manufacturing orders are finished for every remaining unit (eg. all 7 laser LMGs), one unit at a time through the game's normal delivery
- `engineering complete [<name>|all] [@<base>]` - finish engineering projects; same as `research complete`; what `<name>` and `all` make goes to the stores of `@<base>` (eg. `engineering complete plasma rifle @Endor`)
- `build list [base]` - list buildings under construction with progress and time left
- `build complete [base]` - finish every building under construction, in all bases or in one base; takes effect on the next game tick
- `build speed <x|reset>` - multiply construction speed (eg. `build speed 10`); with no arg, shows the current multiplier. Kept in memory only: not saved, resets to 1 when the game restarts

**GroundCombat**:

- `stun` - knock out the combatant under the mouse cursor
- `stunall` - knock out every alien on the map
- `kill` - kill the combatant under the mouse cursor
- `killall` - kill every conscious alien on the map
- `reload` - refill the selected unit magazine to its maximum
- `restore <stat|all>` - restore stats for the combatant under the mouse cursor (eg. `restore health`, which also clears stun and bleeding); `restore ?` lists stats
- `spawn [species [rank]]` - spawn an alien on the tile under the mouse cursor; with no arg, copies from an alien on the map; `spawn ?` lists species, `spawn <species> ?` lists ranks
- `teleport` - move the selected unit to the tile under the mouse cursor (LoS/cover update on next move or turn)
- `xray` - toggle X-ray vision on enemy silhouettes (does not lift fog of war)

WARNING: Most commands modify live game state and can corrupt save files. **Save before using.**

To see the mod's log output, edit `<game install>/Assets/Configuration/log4net.xml` and lower the `root` level + the three appender thresholds from `ERROR` to `INFO`.

Logs go to `<user mods folder>/Logs/output.log`. You can also press **F8** in-game to cycle log modes.

## Build from source

Requires the [.NET SDK](https://dotnet.microsoft.com/download) (8.0 or later) and a Xenonauts 2 install.

```sh
cp Directory.Build.props.template Directory.Build.props
# edit the three paths in Directory.Build.props to match your machine
dotnet build -c Release
```

The build emits `bin/Release/netstandard2.1/DevConsole.dll` and also copies it (plus the manifest) to `$(ModInstanceFolder)` so the game picks it up immediately.

## Cut a release

```sh
./release.sh
```

Produces `dist/dev_console-<version>.zip` ready to attach to a GitHub Release. Version is read from `mod/manifest.json`.

## Screenshots

<img width="2560" height="1440" alt="Screenshot_20260426_000855" src="https://github.com/user-attachments/assets/a35d2d68-67f2-4fff-b0e9-10c99e6f3c45" />
<img width="2030" height="1329" alt="Screenshot_20260426_015011" src="https://github.com/user-attachments/assets/2fe43636-9c51-449a-94f1-dc8bff74dd13" />

## License

[MIT](LICENSE).
