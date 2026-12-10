# Changelog

## 0.16.0

### Added

- **Graphical panel** (Alt+H, or the `gui` command): a movable window with tabs that cover every
  Geoscape and ground combat command, so nothing has to be typed.
  - Resources: cash, operation points, alloys and alenium per base (`100k`, `2m` accepted).
  - Bases: construction speed presets or a custom multiplier; buildings under construction with
    progress, time left and *Finish* buttons.
  - Research / Engineering: projects by status with a filter, *Finish* per project, and
    *Finish everything* behind a second click. Projects under way get one row per order, grouped
    by the base whose queue holds it and in queue order, so the same item made in two bases shows
    twice; orders still waiting their turn are marked as such. A *Deliver to* (engineering) or
    *Credit to* (research) base picker decides where *Make 1*, *Finish* on a project not started
    and *Finish everything* put their result; the buttons name that base.
  - Every action says which base it touches: funds and operation points are marked as shared by
    every base, base stores and items name the chosen base, construction speed is marked as
    applying to every base, *Finish the N shown* only finishes the buildings listed, and the
    aircraft form names the base its "first free hangar" resolves to.
  - Soldiers / Aircraft: sortable table with state, health or hull, fuel and accuracy; filters by
    search, personnel kind (soldiers by default, vehicles such as sentry guns and MARS, scientists,
    engineers, from the game's own division), state, base and loadout profile; check boxes and bulk actions
    (*Heal all injured*, *Repair and refuel all*, main stats for the selection; a selection only
    counts the checked units the filters show); a unit sheet with
    per-stat buttons and restore actions, ‹ › buttons to the previous or next unit (soldiers base
    by base, in the list order), and a typed value that is added (*Add*) or given exactly (*Set*,
    eg. every main stat at 80, also for a selection); adding an aircraft to a free hangar.
  - Panic: panic per region, or all regions at once.
  - Items: every campaign item by category and search, *In stock only*, stock of the chosen base,
    sortable columns, pages of 60. Names show in the game's language with the English name in
    brackets (eg. "Fusil à fusion avancé (Advanced Fusion Rifle)"), and the search, the panel and
    `item add` accept either; the aircraft types of *Add an aircraft* are translated the same way.
    A *Manufacture* column says whether engineering can make the item (*Producible*: its project
    is unlocked; *Locked*: research still needed; a dash: no engineering project makes it).
  - Combat: stun or kill all aliens, reload or heal the selected unit, X-ray; targeted actions
    (stun, kill, heal, teleport, spawn a chosen species and rank) armed with a button and applied
    with **Z** on the hovered tile. Healing restores health, clears stun and stops bleeding,
    without refilling time units.
  - Shortcuts: the console, panel and target shortcuts can be changed (press the new
    combination), reset one by one or all at once, and are saved in `hotkeys.json` in the mod
    folder.
  - Base pickers are drop-downs, so any number of bases fits.
- **`build` command**: `build list [base]`, `build complete [base]`, and `build speed <x|reset>`
  (construction speed multiplier for the session, not stored in the save).
- **Localization of the panel**: follows the game's language and falls back to English.
  French is included, plus machine translations for German, Spanish, Polish, Brazilian Portuguese,
  Russian, Japanese, Korean, Simplified and Traditional Chinese. A file in the mod's `lang/` folder
  overrides or adds a language without rebuilding (see `Localization/README.md`). Console commands
  and their output stay in English.

### Changed

- `research complete` / `engineering complete` finish every remaining unit of a manufacturing
  order (eg. all 7 laser LMGs), one unit at a time through the game's normal delivery, instead of
  only the current unit. `complete <name>` and `complete all` take an optional `@<base>`, the
  base they credit (what they make goes to its stores; the first base by default), and say
  which base it was.
- `restore health` / `restore all` in ground combat also stops bleeding.
- `restore health` / `restore all` on the Geoscape also clears injuries, so the game releases the
  soldier from the medical bay.
- While the console or a panel text field has focus, game keyboard shortcuts are muted; clicks and
  mouse-wheel scrolls on the console or the panel no longer reach the game underneath. Closing the
  console or the panel releases all of it.
- The item list (`item ?`, the panel's Items tab) no longer shows weapons and magazines
  twice: the campaign also lists the ground combat version of these items, under the same path. Only the Geoscape version, the one base stores hold, is kept; an item that exists only as
  a ground combat template is marked `[GC]`. `item add laser_lmg_v2` is no longer ambiguous.
- `reload` refills the magazine of every weapon the unit carries, not only the active item, and
  says how many were refilled or already full.
- Commands that target the unit under the cursor (`stun`, `kill`, `restore`, and the panel's
  targeted actions) also find a stunned or unconscious unit, or one behind a door: the game's own
  cursor pick ignores those, so the unit standing on the hovered tile is used instead.
- The game does not receive the key of a Dev Console shortcut: with the game's debug UI on, the
  H of Alt+H would also open the game's debug panel. Mod shortcuts may not use the keys of the
  game's cheat mode, so those cheats (eg. T, max time units of the hovered unit) keep working
  while the panel is open.
- Repairing an aircraft that is being replaced (`restore health|all`, the panel's repair
  buttons) finishes the replacement instead of freezing it. The game only counts a replacement
  down while the hull is at zero, so raising the hull left the aircraft "replacing" for good.
  Aircraft already stuck that way are shown as *Replacement stuck* and the same repair frees
  them. The aircraft list shows each aircraft's base (column, filter and search) and the days
  left before a replacement arrives.
