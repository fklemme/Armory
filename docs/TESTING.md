# Testing Armory

Three levels of testing:

1. **Scenario suite** — the regression suite. Every scenario builds a small colony
   from scratch (named colonists with set skills and traits, weapons in given states)
   on a quicktest map, runs it and checks the plan and the outcome. It runs in three
   mod profiles: no Simple Sidearms, with Simple Sidearms, and with Simple Sidearms
   plus Pick Up And Haul. Run it before every release.
2. **Quick harness** — Core (+ optionally Simple Sidearms), a generated 3-colonist
   map. Good for a quick look at the catalog, Upgrades rows and exceptions.
3. **Live save** — a copy of a real colony with the full mod list, loaded in an
   isolated save-data folder. Slower, but it exercises real weapons, modded defs,
   long-lived Simple Sidearms state, and the actual Upgrades tab.

No level touches the user's save or config, and none uses keystrokes or
window focus. All share the game's `Player.log`, so a test run pushes the log of your
last real session to `Player-prev.log`. On RimWorld 1.7 the log is in
`%USERPROFILE%\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Logs\`
(1.6 wrote it directly to that folder), and every line carries a short stack trace.

## API check after a game update

```powershell
dotnet build Source/Armory/Armory.csproj -c Release
dotnet run --project tools/ApiCheck -c Release
```

`tools/ApiCheck` reads `Assemblies/Armory.dll` and checks that every game and Unity
type and member it uses (by name and parameter count) still exists in the installed
game's `Assembly-CSharp.dll` and `UnityStubs.dll`. Armory builds against the 1.6
reference package, so this is how a new game version is checked before release. It
needs RimWorld 1.7 or later (1.6 has no `UnityStubs.dll`).

---

## Scenario suite

```powershell
.\tools\Test-ArmorySuite.ps1 -Build                      # all scenarios, all profiles
.\tools\Test-ArmorySuite.ps1 -Profile ss -Filter sidearms/  # one file, one profile
.\tools\Test-ArmorySuite.ps1 -Profile vanilla -Filter drafted,manual
```

Scenarios live in `tests/scenarios/*.txt`, one file per topic. For each profile the
script builds `%TEMP%\armory-suite-<profile>` (a copy of your Config with only that
profile's mods plus your active DLCs, default Armory settings, and the marker
`armory-test.txt` with `suite=...`), starts RimWorld with `-quicktest` and prints one
line per scenario as it finishes. RimWorld quits on its own at the end. The report
is `armory-test-report.txt` in that folder, next to a copy of `Player.log`. The
script exits with 1 when any profile failed.

| Profile | Mods (plus Core, your DLCs and Armory) |
|---|---|
| `vanilla` | none |
| `ss` | Harmony, Simple Sidearms |
| `ss-puah` | Harmony, Simple Sidearms, Pick Up And Haul |

A scenario takes a few seconds per 2,500 ticks at Ultrafast; one profile of the
current suite takes a few minutes.

### What a scenario run does

Once per game: incidents are switched off, every non-colony pawn is removed and an
anchor cell next to the starting colonists is chosen. Per scenario:

1. Armory settings are reset to the defaults, then the scenario's `set` lines apply.
   Planner state and the decision log are cleared.
2. All loose weapons and the previous colonists are removed. The scenario's colonists
   are generated (seeded by the scenario name, so they are the same on every run):
   age 30, baseliner, no traits, no injuries, no apparel, all skills 4 without
   passion, food and recreation full. Then the scenario's skills, passions, traits,
   apparel and role or hand-type overrides apply.
3. Weapons are created and placed: on the floor in a row near the colonists, in a
   hand, carried as a sidearm (remembered by Simple Sidearms unless `unremembered`),
   as Pick Up And Haul cargo, far away, or enclosed by walls.
4. The script runs. `expect` lines are checked on a freshly built snapshot; a failed
   expectation is reported and the script continues.
5. The invariant checks of the live-save driver run (FAIL findings fail the
   scenario), and any Armory error in the log fails it. On a failure the report
   lists the colonist state and every decision of the scenario.

### Scenario format

```text
requires ss                         # file level: applies to every scenario below

scenario sidearm-upgrade
  about A carried club is replaced by a loose steel gladius.
  requires royalty                  # ss, no-ss, puah, royalty, ideology, biotech
  set upgradeThreshold=0.2          # any public ArmorySettings field
  pawn Ann shooting=12 melee=6+     # + minor, ++ major passion
  weapon rifle Gun_AssaultRifle hand=Ann
  weapon club MeleeWeapon_Club stuff=WoodLog carry=Ann
  weapon gladius MeleeWeapon_Gladius stuff=Steel quality=Good
  expect Ann step UpgradeSidearm gladius   # before any run: the initial plan
  run 5000
  expect Ann carries gladius
  expect club floor
```

**Pawn options:** `<skill>=N[+|++]`, `trait=Def[:degree]`, `age=N`,
`wear=ApparelDef`, `role=Cqb|Assault|Line|Marksman`, `type=Ranged|Melee`, and the
flags `drafted`, `asleep`, `downed`.

**Weapon options:** `stuff=`, `quality=`, `hp=N` (percent), `forbidden`,
`biocoded=Pawn`, and one placement: `hand=Pawn`, `carry=Pawn` (with
`unremembered`), `cargo=Pawn`, `far`, `walled` or the default floor row.

**Steps:**

- `run N` — unpause for N ticks.
- `do VERB ...` — `draft`, `undraft`, `sleep`, `wake`, `down`, `heal` (PAWN);
  `equip PAWN WEAPON` (a player-ordered equip, which triggers the manual pause);
  `forbid`, `unforbid`, `destroy` (WEAPON); `set name=value`; `dump` (writes the
  state and decisions to the report); and the live-save verbs `draw-sidearm`,
  `drop-sidearm`, `destroy-sidearm` (PAWN [melee|ranged]).
- `expect PAWN ...` — `hand W|none`, `carries W`, `holds W`, `lacks W`,
  `weapons [op]N`, `hold CODE|none`, `next ACTION|none [W]`, `step ACTION [W]`,
  `waits`, `waits-not`, `slot SLOT W|empty`, `blocked SLOT CODE|none`,
  `reason W CODE|none`, `role ROLE|melee`, `decisions [op]N [KIND]`, `quiet` (no
  decision during the last run).
- `expect WEAPON floor|gone|forbidden|allowed`.

`W` is a weapon id from the scenario (that exact weapon) or a ThingDef name (any
weapon of that def). `CODE` is a `ReasonCode`, `ACTION` a `PlanAction`, `KIND` a
`DecisionKind`, `SLOT` is `Hand`, `Sidearm1` or `Sidearm2`. `op` is `=`, `<=`,
`>=`, `<` or `>`.

### Writing scenarios

- Add a scenario for every bug before fixing it, and for every new behaviour.
- Check the plan before the first `run` (it is deterministic), then the outcome
  after a run long enough for the colonist to walk there (2,500-5,000 ticks).
- Let Armory see a colonist (`run 300`) before changing its weapons from the
  script; otherwise the first observation already contains the change.
- Prefer clear-cut cases (skill 12 against 2, assault rifle against revolver).
  Expectations on close score differences break when the scoring is tuned.
- The game itself re-equips a colonist's own weapon after it was downed and healed.

## Quick harness

```powershell
.\tools\Quicktest-Armory.ps1
.\tools\Quicktest-Armory.ps1 -IncludeSimpleSidearms
```

It creates an isolated `Config/ModsConfig.xml` under
`%TEMP%\armory-quicktest`, launches RimWorld with `-quicktest`, prints
`[Armory]` lines, and closes only that instance. The generated map is enough to
verify the weapon catalog, Upgrades rows, and exceptions.

Armory settings for the isolated game live in
`%TEMP%\armory-quicktest\Config\Mod_Armory_ArmoryMod.xml`.

---

## Live save (scripted test driver)

Armory ships a test driver in `Source/Armory/Testing/`. It is compiled into the
normal DLL but does nothing unless the active save-data folder contains
`armory-test.txt`, which only `tools/Test-Armory.ps1` creates (in an isolated
folder).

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
| `-Capture View[:Colonist]` | Screenshot an Armory view; views: Colonists, Weapons, Upgrades, Readiness, Log; waits for lazily built content |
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
| `STUCK` | WARN | The plan has a step, no hold and no wait, but nothing happened for 6000 ticks |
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
& "C:\Program Files (x86)\Steam\steamapps\common\RimWorld\RimWorld.exe" -quicktest -savedatafolder="$env:TEMP\armory-test"
```

The marker is still in place, so the driver runs again with the same settings.

---

## Manual checks

The driver covers loading, ticking, the plan, decisions, invariants and screenshots.
These need a person in the game (or a `-KeepOpen` run). Run the ones that touch what
changed.

**Colonists tab**

- At 1920x1080 / UI 1.0 and 3440x1440 / UI 1.25: no clipped text, rules exactly one
  pixel, the header counters do not move while `updated ...` ticks.
- Click each slot card; the table below switches. `[+] Cannot equip` expands.
- **Type** and **Range** menus change the colonist's hand type / ranged role
  immediately and survive save/load. With Simple Sidearms respected the hand type
  says `(from Simple Sidearms)` and the override is ignored.
- Without Simple Sidearms: only the hand column and card; the sidearm cards say
  `Needs Simple Sidearms`.
- Double-click a colonist row (and a Weapons row): Armory closes, the camera centres
  on the pawn/weapon and selects it. Despawned colonists do not jump.

**Simple Sidearms behaviour**

- SS gizmo: the two white dots and the first icon are on the Armory hand; a hand
  with SS's diagonal marker becomes remembered.
- Force a weapon / force unarmed in the gizmo: the banner says why Armory is not
  acting, nothing changes; remove the force and Armory resumes.
- A drawn sidearm while drafted: nothing changes; after undrafting the hand is
  restored, no `Manual change: pause` in the Log.
- A colonist asleep with a pending sidearm: at most one `EquipSecondary` in its job
  queue; exactly one sidearm is added after waking.
- A heavy range-gap candidate shows SS's mass blocker; the old sidearm stays.
- Pick Up And Haul: weapons hauled in a pawn's inventory are never counted, remembered
  or dropped (no `Drop extra sidearm` for them in the Log).
- Fire extinguishers and work tools are never dropped.

**Weapons and Upgrades tabs**

- Every header sorts (`v`/`^`); role filters change the Best column and the
  Upgrades scores. On narrow windows the accuracy columns move into the DPSA tooltip.
- Upgrades: one row per material; Cost tooltip lists ingredients and stock; orange
  counts mean stock is short; **Show owned** adds the Owned section.
- **Craft** queues one bill at the shown bench, restricted to the row's material and
  named `Armory: <item>`.
- Leave Upgrades open through several refreshes: rows stay visible (no flashing
  `Calculating...`); **Refresh** does not duplicate rows.

**Performance**

- At Ultrafast with the tab closed, snapshots rebuild at most once per real-time
  floor; no stalls. With automation off and the tab closed, nothing rebuilds.

**Diagnostics**

- Log tab: **Log snapshot**, then **Open logs**; the session file in `ArmoryLogs` has
  the version/settings header, decisions and the snapshot. Five sessions are kept.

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
- Test hooks belong in `Source/Armory/Testing` behind the marker, nowhere else.

---

## UI interaction

The driver opens views and selects colonists itself (`-Capture View:Colonist`,
through `MainTabWindow_Armory.ShowForCapture`). It does not click arbitrary UI.
Avoid `SendInput`/key emulation; it steals focus and can interfere with the user.
Unity's `ScreenCapture` is enough for unattended checks.
