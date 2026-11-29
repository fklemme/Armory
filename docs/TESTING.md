# Testing Armory

Two levels of testing:

1. **Quick harness** — Core (+ optionally Simple Sidearms), a generated 3-colonist
   map. Fast, deterministic, no user data. Good for scoring/catalog/scanning
   regressions.
2. **Live save** — a copy of a real colony with the full mod list, loaded in an
   isolated save-data folder. Slower, but it exercises real weapons, modded defs,
   Simple Sidearms state, and the actual Upgrades tab.

Neither level touches the user's save or config, and neither uses keystrokes or
window focus.

---

## Quick harness

```powershell
.\tools\Quicktest-Armory.ps1
.\tools\Quicktest-Armory.ps1 -IncludeSimpleSidearms
```

It creates an isolated `Config/ModsConfig.xml` under
`%TEMP%\opencode\armorytest`, launches RimWorld with `-quicktest`, prints
`[Armory]` lines, and closes only that instance. The generated map is enough to
verify the weapon catalog, demand rows, and exceptions.

Armory settings for the isolated game live in
`%TEMP%\opencode\armorytest\Config\Mod_Armory_ArmoryMod.xml`.

---

## Live save (scripted test driver)

Armory ships a test driver in `Source/Armory/Testing/`. It is compiled into the
normal DLL but does nothing unless the active save-data folder contains
`armory-test.txt`, which only `tools/Test-Armory.ps1` creates (in an isolated
folder). No copy-in scaffold, nothing to delete before committing.

### Prerequisites

- RimWorld closed (the DLL is locked while it runs; the script refuses to start
  otherwise and never kills the game).
- Loading 70+ mods and a ~20 MB save takes one to two minutes.

### Run

```powershell
# Newest save, 6000 ticks with the player's own Armory settings
.\tools\Test-Armory.ps1 -Ticks 6000 -Build

# Specific save, periodic dumps, a setting override
.\tools\Test-Armory.ps1 -SaveName "Autosave-2" -Ticks 20000 -DumpEvery 5000 -Set "swapCooldownTicks=600"

# No ticks, only screenshots at Workshop resolution
.\tools\Test-Armory.ps1 -Capture "Colonists:Triss","Weapons","Upgrades","Log" -Width 1920 -Height 1080 -UiScale 1
```

| Switch | Effect |
|---|---|
| `-SaveName` | Save to copy (default: newest in the real save folder) |
| `-Ticks` | Game ticks to run after the start dump (0 = load, dump, capture only) |
| `-DumpEvery` | Extra state dump every N ticks |
| `-Speed` | `Normal` .. `Ultrafast` (default) |
| `-Set name=value` | Override any public `ArmorySettings` field (repeatable) |
| `-Action tick\|verb\|colonist[\|arg]` | Scenario step at a tick offset (repeatable): `draw-sidearm`, `draft`, `undraft`, `destroy-sidearm`, `drop-sidearm` (optional `melee`/`ranged`), `down`, `heal` |
| `-Scenario name` | Preset actions, `-Ticks 12000` unless given: `downed` (down + heal), `drop`, `destroy`, `drawn`, `drafted` (draft, draw, undraft), or `all`; each uses its own colonist |
| `-Capture View[:Colonist]` | Screenshot an Armory view; views: Colonists, Weapons, Upgrades, Log |
| `-Width` / `-Height` / `-UiScale` | Window and UI scale (default 1600x900 @ 1.0) |
| `-Build` | `dotnet build -c Release` first |
| `-NoWait` / `-KeepOpen` | Do not wait for the report / leave the game running afterwards |

The player's real Config and saves are copied to `%TEMP%\armory-test\` and never
modified. Armory automation is switched off in the copied settings so the start
dump shows the save as it was; the driver then restores the player's
`autoEquipEnabled` / `manageSidearms` values (or `-Set` values).

### What the driver does

1. Waits for the `-quicktest` map, then loads the save from the play scene
   (loading from the entry scene leaves the world grid half-initialised).
2. Dumps every colonist's state (`=== state start ===`).
3. Applies the setting overrides and runs `-Ticks` ticks, unpausing if a letter
   or event pauses the game.
4. Dumps the end state, lists every Armory decision made during the run and runs
   the invariant checks.
5. Opens each requested view, selects the colonist, waits for lazy content, and
   captures `armory-<view>-<colonist>.png` with Unity's `ScreenCapture`.
6. Writes `ARMORY TEST DONE result=PASS|FAIL fails=N warns=M` and quits.

### Report

`%TEMP%\armory-test\armory-test-report.txt` (also echoed as `[Armory] test:` lines
in `Player.log`). Per colonist:

```
pawn Banks | role ranged Assault | managed | job Mine | drafted no
  hand   current The Disciplined Burngun {unique hellcat rifle} #978661 | logical ... | best Carbine (excellent) #261343
  side1  Steel gladius (excellent 99%) #1189967
  side2  -
  holds  [equipped] The Disciplined Burngun {unique hellcat rifle} #978661; Steel gladius (excellent 99%) #1189967
  ss     mode BySkill | remembered Steel gladius, Unique hellcat rifle | missing - | default Unique hellcat rifle | preferred - | forced -
```

Each colonist also gets `plan` (hold and next step) and `slots` lines (per slot: the
step, `keep` or `empty` with the best blocked option and its reason code, or a
note). In an action, a colonist can be given as `#N`: the Nth colonist (by name)
that holds a hand weapon and at least one sidearm, fixed at its first use.

`{...}` is the weapon type of a named unique weapon, which is what SS memory
lists. `#n` is the thing id. `holds` marks `[cargo]` (Pick Up And Haul) and
`[carrying]`.

Checks (`ArmoryInvariants`), state checks only after a run with ticks:

| Code | Level | Meaning |
|---|---|---|
| `ERROR` | FAIL | An error/exception mentioning Armory was logged |
| `PHANTOM` | FAIL | SS remembers a weapon the pawn does not hold |
| `LOOP` | FAIL | Same pawn + weapon acquired and dropped/forgotten at least twice each |
| `DUPLICATE` | WARN | Two held weapons with the same def + material |
| `TOO_MANY` | WARN | More than hand + 2 sidearms held |
| `UNREMEMBERED` | WARN | A held weapon is missing from SS memory |
| `HAND` | WARN | Equipped weapon differs from the logical hand (no sidearm drawn) |
| `BUSY` | WARN | A pawn made more than one decision per in-game hour |
| `STUCK` | WARN | The plan has a step and no hold, but nothing happened for 6000 ticks |
| `MANUAL_PAUSE` | WARN | A manual change was detected (a scripted run has no player input) |
| `PENDING_PICKUPS` | WARN | More than one sidearm pickup job current or queued for one colonist |

With `-Set autoEquipEnabled=False` the state checks describe the save itself,
which is useful to confirm that a problem exists before testing a fix.

### In the player's own game

Dev mode → Debug actions → **Armory → Dump colonist state** writes the same dump
plus state checks to `Player.log` and the persistent `ArmoryLogs` session file.

### Testing without Simple Sidearms or with a different load order

The isolated folder is rebuilt on every run, so edit it between runs:
run once with `-KeepOpen`, close the game, edit
`%TEMP%\armory-test\Config\ModsConfig.xml` (remove
`<li>petetimessix.simplesidearms</li>`, or move `<li>kruecke.armory</li>` before
it), and launch manually:

```powershell
& "C:\Program Files (x86)\Steam\steamapps\common\RimWorld\RimWorldWin64.exe" -quicktest -savedatafolder="$env:TEMP\armory-test"
```

The marker is still in place, so the driver runs again with the same settings.

### Testing performance, incremental builds and lazy demand (0.12.0)

- With automatic equipping on and the Armory tab closed, run at Fast and
  Ultrafast. The combat snapshot should rebuild at most once per the configured
  real-time floor (default 2 s), not once per planner tick. The header age is in
  real seconds.
- While a refresh runs, the header should briefly read `updating`. The previous
  list must stay visible and the game should not freeze for a whole snapshot
  build. The same applies while the game is paused.
- Open **Upgrades**. It may briefly show `Calculating upgrade demand...`; rows
  should then appear without a single-frame stall. Demand must run only while
  this tab is open (or for the map-load diagnostic log).
- Leave Upgrades open through several snapshot refreshes. The rows must stay
  visible while new demand is calculated; they must not disappear or flash an
  empty `Calculating...` state after the first build.
- Click **Refresh** while Upgrades is open. The old demand job must be canceled,
  the new snapshot must publish, and the rows must not be duplicated.
- Turn automation off and leave the tab closed: no periodic snapshot rebuild
  should occur. Open the tab to refresh again.

### Testing the header counters (0.12.0)

- Open the Armory tab and leave the game running. When `updated ...` changes from
  `just now` to `1s ago`, `2s ago`, the
  `N colonists | M loose weapons | updated` block must stay in the same place.
  Only the age value inside its reserved field may change.
- Check at 1920x1080 with UI scale 1.0 and 1.25. The Workshop gallery uses 1.25
  for legibility; both scales use the same 1280x720 window layout.

### Testing sidearm loadouts (0.11.x-0.12.4)

Use the isolated save with Simple Sidearms enabled. The test config should have
three total SS slots including the hand, otherwise Sidearm 2 cannot fit.

- **Multi-line rows:** each colonist shows a Hand line, Sidearm 1 line and
  Sidearm 2 line. `Hand` is green; both sidearm labels are blue; blocked/missing
  candidates are orange; a useful empty slot is gray.
- **Duplicate cleanup:** pick a colonist carrying two copies of the same sidearm.
  After a planner pass, exactly one is carried and any extra is dropped. The
  accepted state is one keeper plus a legal Sidearm 2 when one is useful.
- **Downing/recovery:** down that colonist, let Simple Sidearms drop and restore
  weapons, heal the pawn, and let Armory run several passes. The pawn must end
  with the planned set, not a persistent duplicate. Armory may temporarily show
  `Sidearm job`; it should settle to `Fully equipped`.
- **Drawn sidearm:** draft the pawn in combat or otherwise make Simple Sidearms
  draw Sidearm 2. The hand line should keep the logical hand and show `(stowed)`;
  the sidearm line should show `(drawn)`; status is `Sidearm drawn`; Armory must
  not report a manual weapon change or add a duplicate. After SS stows the
  sidearm, the status returns to normal.
- **Left-over unremembered sidearm outside combat (0.11.1):** load a save where a
  colonist has an **unremembered** sidearm equipped while not drafted and the
  remembered planned hand is in the inventory. After a planner pass the hand is
  restored through Simple Sidearms, the old sidearm is in the inventory, and a
  sidearm that no longer covers a gap is dropped. Status passes through
  `Restoring hand` / `Cleaning up sidearms` and ends at `Fully equipped` or
  `No useful Sidearm 2`.
- **Remembered sidearm in hand (0.11.1 / 0.12.0):** with **Align Simple
  Sidearms hand preference** off, a remembered sidearm that still fills a gap is
  left to Simple Sidearms. With alignment on, Armory sets the SS hand preference
  to the planned hand and restores it, leaving the old weapon as a sidearm. Armory
  must not fight SS by re-equipping the same pair every pass.
- **Remembered no-gap Sidearm 2 (0.11.1):** add the sidearm def to SS's remembered
  list in a test save. If the equipped Sidearm 2 no longer fills a gap, Armory
  should still restore the remembered hand and drop the sidearm instead of
  leaving an SS slot occupied.
- **No-gap Sidearm 2 (0.11.1):** if the hand or Sidearm 1 changed and the carried
  Sidearm 2 has `no useful gap`, it must be dropped after any useful replacement
  is tried. An equipped weapon is moved to inventory first rather than dropped
  from the hand.
- **Persistent diagnostics (0.11.1):** the persistent log is on by default.
  Open **Log**, click **Log snapshot**, then **Open logs**. The session file in
  `ArmoryLogs` should contain the version/RimWorld/SS/settings header, decision
  lines, and the snapshot. The newest five session files are kept.
- **Range-gap selection:** a marksman with a sniper hand should prefer a light
  close-range Sidearm 2 (pistol/light SMG), not a second sniper. A balanced
  assault rifle often has no useful Sidearm 2.
- **Capacity/mass:** a heavy candidate must show the Simple Sidearms mass
  blocker. If no slot is free, the pawn still keeps Sidearm 1 and the UI explains
  why Sidearm 2 is empty.
- **Blocked but useful Sidearm 2 (0.12.1):** with a heavy range-gap candidate
  (for example, a carbine) and lighter weapons that add no coverage, the compact
  row and status show `No usable Sidearm 2`. The detail list must put the blocked
  carbine first with `Too heavy for a ranged sidearm` (or the SS blocker) and its
  gain, then show the ready no-gain weapons as `No useful gap`, not `Can equip`.
  Hovering the compact Sidearm 2 line must name the blocked complement and why.
- **New melee colonist with extra melee weapons (0.12.1):** load a save where a
  melee colonist joins with a hand weapon plus another melee weapon and an
  SS-remembered equippable non-weapon (for example Beer). After a planner pass,
  the extra melee weapon and the equippable non-weapon must be dropped, their SS
  memory entries gone, and the planned hand / Sidearm 1 untouched. A
  non-equippable remembered item must stay in inventory and only be forgotten
  from SS; work tools and fire extinguishers must not be dropped.
- **Pick Up And Haul cargo (0.12.2):** with Pick Up And Haul active, start a
  hauling job that puts several weapons in a pawn's inventory (or mark a test
  weapon with `CompHauledToInventory.RegisterHauledItem`). Armory must not count
  those items as carried weapons, must not remember them, and must not drop them.
  Check the Log tab for no `Drop extra sidearm` entry for the hauled items.
  After the cargo is unloaded, the pawn's real carried sidearm must still be
  planned normally.
- **Missing SS sidearm memory (0.12.2):** load a save where a ranged colonist
  carries a melee sidearm in inventory but SS's remembered list lacks it. After
  one planner pass, Armory records `Remember SS sidearm`, and the next snapshot
  sees the weapon as remembered. The pawn's inventory must be unchanged.
- **Post-drop blocker (0.12.3):** with full SS slots and a high-coverage weapon
  that also exceeds the per-type mass cap, the detail row must show the mass
  blocker, not `Upgrade, replaces current`. The old sidearm must remain carried
  and no drop/equip decision should be issued for that candidate. Rathat's 3 kg
  excellent Carbine versus Love's SMG is the regression case.
- **No drop/remember loop (0.12.4):** run the current save 3600 frames at
  Ultrafast with planner/scan 60. After any `Drop extra sidearm`, the same
  instance must never get `Remember SS sidearm` or be picked up again. Expected on
  the 28 November save: Grant drops Charge SMG once, Hashoytt Battle rifle once.
- **Automation still runs (0.12.4):** drop a colonist's Sidearm 1 through SS at
  test start; a `Queue Sidearm 1` decision must follow. Zero decisions in a run
  where something is clearly needed means the planner is starved.
- **Manual pause covers sidearms (0.12.4):** manually equip another weapon; no
  sidearm drop/add/memory change for that colonist until the pause expires.
- **Unreachable replacement (0.12.4):** wall off a better sidearm; the old
  sidearm must stay carried and the row must show the path/reservation blocker.
- **Tools (0.12.4):** a carried fire extinguisher must not count as a sidearm
  and must not cause a real sidearm to be dropped; it is never auto-dropped.
- **Redundant Sidearm 2 cleanup (0.12.3, superseded by 0.12.4 keeper policy):** carry a ranged hand, a different best
  carried ranged hand candidate, and a third ranged Sidearm 2 beyond the loadout.
  Cleanup must drop one redundant sidearm while preserving the equipped and best
  carried hand candidates. It must not repeatedly record DropBackup followed by
  SkipUpgrade because another protected extra keeps SS full. Hashoytt's Sniper /
  Battle rifle / Bolt-action rifle set is the regression case.
- **Pacifist:** a colonist incapable of violence is not managed for hand or
  sidearm weapons. Candidate blockers may be shown for reference, but no equip
  or drop job should be issued.
- **Upgrades:** the Slot column fits `Sidearm 1` and `Sidearm 2` without
  ellipsizing, and Sidearm 2 demand rows appear when a useful complement is
  craftable or buyable.

### Testing SS hand alignment (0.12.0)

Use the isolated save with Simple Sidearms enabled and **Align Simple Sidearms
hand preference** on.

- **Default/preferred weapon:** pick a colonist whose current SS default is a
  sidearm but whose Armory Hand slot plans another carried weapon. After a
  planner pass, the detail line `Simple Sidearms - Default ranged weapon: ...`
  must name the Armory hand, and the pawn must hold it. The old sidearm stays in
  the bag when it still covers a gap.
- **White dots and icon order:** open the SS gizmo. The two white dots must be on
  the Armory hand. Because the hand is equipped, it is the first icon; the other
  icons follow SS's equipped-first/value sort. Armory does not reorder icons.
- **Unremembered hand:** choose a hand that SS shows with the diagonal temporary
  marker. After alignment it must be in SS's remembered list, the diagonal marker
  must disappear, and it must remain equipped through a later planner pass.
- **Melee pawn:** a melee colonist's `Preferred melee weapon` must be the Armory
  hand (for example a persona monosword), not a stale ranged default.
- **Alignment off:** turn the setting off and repeat. No `Align SS hand` log
  entries should appear; SS's default and the equipped weapon must remain
  unchanged.
- **Forced states:** force a weapon or force unarmed in the SS gizmo, run several
  planner passes, and verify Armory changes neither the default nor the forced
  state. Remove the force and verify alignment resumes.
- **No hand-chasing:** after alignment, watch for several planner intervals. The
  hand, SS default and Armory Hand line must stay on the same weapon; there must
  be no alternating align/equip cycle.

### Testing the hand type and auto-align (0.10.0)

Run with `-Set autoEquipEnabled=True` (the player's own value is used otherwise).

With Simple Sidearms removed from `ModsConfig.xml`:

- a clear shooter holding a melee weapon should resolve `ranged` with
  `mismatch yes`, and the planner should log
  `Switching hand type from melee to ranged`;
- a pawn with a bonded melee weapon, `Brawler`, a ranged-blocking shield belt or
  higher melee passion should resolve `melee`;
- use **Change type** on a pawn, set **Melee**, and verify the role changes to
  `melee (manual hand type)`, the ranged switch is not queued, and the choice
  survives save/load;
- close and reopen the tab after changing the type; the snapshot must rebuild
  immediately rather than keeping the old type for one planner pass.

Without Simple Sidearms, the Colonists list should show only the Hand line and
the pawn detail should say `Sidearm slots: require Simple Sidearms.` The default
hand limit is 15. With Simple Sidearms loaded, the Sidearm 1 and Sidearm 2 lines
return and the automatic limits are 5 hand / 5 sidearm. Both Settings sliders use
the same 1-50 range; uncheck **Automatic ... candidate limit** to set an explicit
value.

With Simple Sidearms enabled and respected, every pawn should resolve
`(Simple Sidearms mode)`, the Armory hand-type override should be ignored, and
sidearm jobs should still queue.

### Testing comparison, materials, role filters and value (0.10.4-0.11.x)

- **Weapons:** the list shows DPS, DPSA, AP, separate percentage
  `aC`/`aS`/`aM`/`aL` columns, Range, Best colonist and Best use. Click each
  header to sort; the active header shows `v`/`^`. DPSA is the generic four-band score, not the
  colonist-fit score. Switch the role buttons to Line/Marksman and confirm the
  Best column shows that role's pawn and score. Open a ranged weapon and confirm
  the right detail header shows complete Aim and Cooldown values without
  clipping.
- **Upgrades:** stuffable weapons appear once per material. Hover a Cost cell for
  the full ingredients, current stock and total for the needed copies. Each
  ingredient is shown as an icon with an `x` count; an orange count means stock
  cannot cover all needed copies. Select a role and verify the list is limited to
  rows with wants from that role and the Score column changes to that role's
  score. Turn on Show owned and confirm the Owned section lists actual
  quality/material copies with no cost.
- **Material bills:** click Craft on a specific material row and verify the bill's
  ingredient filter allows only that stuff (plus fixed ingredients), with
  `limitToAllowedStuff` set. Verify the bill is named `Armory: <material item>`
  (or `Armory <material item>` when the 28-character rename limit requires it)
  instead of the generic recipe name. The bill should still be queueable when
  the material is short.
- **Upgrades layout (0.10.5):** the first explanatory line must not be clipped at
  its bottom, Wanted by/Owned should be compact, and normal bench names in Source
  should fit without a redundant shortage suffix.
- **Market value (0.10.9–0.10.10):** `Value` is the second column in both tables.
  The Weapons `Value` matches the item's market value and changes with quality
  and material; click the header to sort. Amounts such as `$4,300` must not be
  ellipsized. The Upgrades `Value` shows a normal-quality per-copy value for
  Craft, Research and Buy rows; with Show owned, Owned rows use the actual best
  copy. Tooltips must say the value is before negotiator skill and buy/sell
  multipliers.
- **Weapons detail pane (0.10.10-0.11.x):** at the normal window size the
  `Score = ...` formula is fully visible with no clipped bottom. A blocked best
  hand or sidearm fit shows a short headline and an indented `Reason: ...` line
  that fits the narrower pane. When both hand and sidearm fits are blocked, no
  extra blank line appears between the hand reason and the sidearm headline.
- **Pending pickup jobs (0.10.8-0.11.x):** put a colonist who needs a sidearm in
  bed or otherwise busy for several planner cycles. The pawn must have at most
  one `EquipSecondary` job in `pawn.jobs.jobQueue` at any time; Armory should add
  no further pickup jobs while it is queued. Wake the pawn and verify exactly one
  sidearm is added. A save that already contains duplicate queued jobs should
  drain without Armory adding more; Armory now also removes surviving extras
  through Simple Sidearms' intentional-drop API.
- **No-SS test:** the Weapons and Upgrades comparisons still work without Simple
  Sidearms; sidearm-only rows may disappear, as expected.

### Testing double-click map jumps (0.10.3)

Double-click a spawned colonist row in **Colonists** and a loose weapon row in
**Weapons**. Armory should close, the camera should center on that pawn or item,
and the inspect pane should show it selected. The first click still selects the
row normally. A despawned colonist (pod, casket, caravan, another map) does not
jump because there is no spawned thing to select; that is intentional. The live
harness can call `MainTabWindow_Armory.JumpToThing` through reflection to verify
the camera and selection, but it does not synthesize the double-click itself.

---

## Pitfalls (learned the hard way)

- **Never load from the entry scene.** Calling
  `SavedGameLoaderNow.LoadGameFromSaveFileNow` while the main menu is up produced
  `InvalidCastException` in `Game.LoadGame`, `WorldGrid` index errors from Colony
  Manager Redux, and a map with **0 colonists**. Loading from the play scene,
  after `-quicktest` has initialised a map, works.
- **The built-in autostart is unreliable.** `SaveGameFilesUtility.GetAutostartSaveFile()`
  returns `Prefs.DevMode ? AllSavedGameFiles.FirstOrDefault() : null`, but it
  returned `null` on the isolated quicktest even with DevMode on and exactly one
  save present. Do not depend on it.
- `LoadGameFromSaveFileNow` takes the **name without `.rws`**;
  `GenFilePaths.FilePathForSavedGame` appends the extension.
- **Wait for the quicktest map before queuing the load.** The quicktest map
  initialises the world grid; queueing earlier reintroduces the 0-colonist load.
- **Do not key load completion on `Map.uniqueID` changing.** A save's first map
  can also have id `0`, the same id the quicktest map receives; that looked like
  "still loading" and timed out. Wait for
  `LongEventHandler.AnyEventNowOrWaiting` to become false instead.
- Dev mode auto-opens the **debug log window**; close `Dialog_Debug` before the
  screenshot (`Find.WindowStack.TryRemove`).
- The user's mod list may print an "incompatible version" warning (in this setup,
  `PatientSomeone.StorageTypeCategories`); `-quicktest` still proceeds.
- The isolated save is a **copy**. Dropping/equipping in automation affects only
  the copy.
- Do not force-close the user's running game. The script refuses without
  `-Force`.
- Remove the scaffold and rebuild before committing; `Assemblies/*.dll` is
  gitignored, but leaving a test hook in source is not acceptable.

---

## UI interaction

The scaffold can open the Armory tab and select Upgrades programmatically, but it
does not click arbitrary UI. For a clicked row or a different tab, set the
relevant private field by reflection in the scaffold:

- `MainTabWindow_Armory.view` — `ArmoryView` (`Colonists`, `Weapons`, `Upgrades`, `Log`).
- `MainTabWindow_Armory.expandedDemandDef` — `ThingDef` to expand an Upgrades row.

Avoid `SendInput`/key emulation; it steals focus and can interfere with the user.
Unity's `ScreenCapture` and the reflection hooks are sufficient for unattended
checks.
