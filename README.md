# Armory

**The right weapon, in the right hands.**

**Version 0.18.0** · RimWorld **1.6 and 1.7** · packageId **`kruecke.armory`**

A weapon inspector and automatic manager for RimWorld. It answers two
questions that existing managers leave opaque:

1. **What does each colonist want to carry, and why aren't they carrying it?**
2. **Who should get this new weapon, and what should I build or unforbid?**

Four tabs: **Colonists**, **Weapons**, **Upgrades**, **Log**.

---

## Quick facts

| Item | Value |
|---|---|
| Mod name | Armory |
| Author | Kruecke |
| packageId | `kruecke.armory` |
| Steam Workshop | [Armory on Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3842538224) |
| Source / issues | [github.com/fklemme/Armory](https://github.com/fklemme/Armory) |
| Game version | 1.6 and 1.7 (one DLL, built against 1.6.4871 references) |
| Dependencies | None. Simple Sidearms and Pick Up And Haul are optional and read by reflection |
| Build target | `net472` |
| Workspace | `C:\Users\mail\Projects\Rimworld Mods\Armory` |
| Game install | `C:\Program Files (x86)\Steam\steamapps\common\RimWorld` |
| Junction | `...\RimWorld\Mods\Armory` → workspace |
| Changes | [`CHANGELOG.md`](CHANGELOG.md) |

---

## What it does

### Colonists
Every free colonist, including pawns in pods and caskets (greyed out, with the
container). The list follows the **colonist bar** order; drag a portrait to reorder
both.

**List (left):** one line per colonist with the primary weapon, the backup and the situational
sidearm (with Simple Sidearms) and Armory's status: a coloured dot and a short text such as
`Fully equipped`, `Equip Charge lance` or `Situational blocked`. Hover the status for
the full plan. Double-click a row to close Armory and jump to the colonist.

**Detail (right):**

- a header with the primary type and ranged role, each with a menu to override it
  per colonist (saved with the colony);
- the **plan banner**: what Armory does next (`Next: equip ...`), why it is not acting
  (`Not acting: drafted`, a manual-change pause, a Simple Sidearms forced weapon ...),
  or `Fully equipped`;
- notes only when something needs attention (a bonded weapon not in hand, extra
  sidearms waiting for cleanup, ...);
- three **slot cards** (Primary, Backup, Situational) with the carried weapon, its
  score and what would change. Click a card to see that slot's candidates;
- the **candidate table** of the selected slot: rank, status, score and gain against
  the carried weapon. Click a row for its factor ledger. Weapons that can never be
  used (biocoded, bonded, role-restricted) are folded under `[+] Cannot equip`.

Colours keep one meaning everywhere: green ok, blue a planned action, amber waiting
or blocked, red cannot, grey unavailable.

Ranged and melee weapons are never compared in one ranking. Every colonist has a
primary type (see below); if the equipped weapon is the other type, Armory switches to
the best ready weapon of the right type. Without Simple Sidearms only the primary weapon
is managed.

### Weapons
Every loose weapon on the map with:

- base market value in silver as the second column, followed by raw DPS, generic
  DPSA, armor penetration, accuracy for Close/Short/Medium/Long (own columns on wide
  windows, otherwise in the DPSA tooltip), range and the best-ready colonist;
- sortable comparison headers for every stat, including each accuracy band and value;
- role filters for **All / Melee / CQB / Assault / Line / Marksman**, so the same
  list can answer "what is best for a line shooter?" without changing the pawns;
- a **Best by role** table in the detail pane, showing the best pawn and score for
  each role, plus the usual colonist-by-score view with deep checks (reachability,
  reservations) and separate Primary / Backup / Situational readiness;
- best use (`Primary`, `Backup`, `Situational`, their blocked variants, or
  `No colonist can use it`);
- double-click a row to close Armory, move the camera to that weapon and select it
  on the map.

The generic **DPSA** is a catalog comparison: raw DPS multiplied by the average
accuracy over the four standard range bands, with unreachable selected bands
counted as zero. It is deliberately not the recommendation. The colonist-fit
score uses the game's real hit chance at that pawn's preferred range, plus skill,
fit, support and variety. The formula is shown in the weapon detail and in the
Upgrades header.

Ranged power is scored at each pawn's preferred distance using RimWorld's real
accuracy curve. A shotgun and a sniper are not compared as if both could fire at
every range.

This tab lists **loose weapons on the map only**. A weapon that is equipped or
carried by a pawn is visible in that pawn's detail instead. Unbonded persona
weapons are listed, but Armory will not auto-equip them: bonding is permanent,
so the player chooses the pawn and equips the weapon manually.

`Primary (blocked)` means the weapon is the best primary fit for a colonist but
cannot currently be equipped (usually a Simple Sidearms primary-type block). A melee
weapon can be a `Backup` candidate for a ranged colonist even when it cannot be that
colonist's primary weapon; if Simple Sidearms' mass cap rejects it, it is
`Backup (blocked)` with the reason. `Situational` is the optional ranged sidearm;
it appears only when it closes a real range gap.

### Upgrades
The upgrade menu: every obtainable weapon **variant** that would improve a
colonist, minus what the colony already owns. It answers "what could we make,
research, or buy next?" instead of "who would pick up the leftovers on the
floor?"

This list is calculated lazily while the Upgrades tab is open. The
combat snapshot used by the planner does not build or carry it.

Stuffable weapons are split by material, so a steel knife and a plasteel knife
are separate rows with their own score, cost and owned count. This makes the
resource trade-off explicit: a plasteel knife may score higher but cost 75
plasteel per copy, while a steel one is cheaper. The `Craft` button queues the
bill for the material in that row, with the bill's ingredient filter restricted
to that stuff. Armory also names the bill `Armory: Uranium mace` (or a shorter
`Armory ...` form for long item names) so it is distinguishable from existing
“Make mace” bills; RimWorld's rename dialog caps custom bill names at 28
characters. To keep the list manageable, only materials with stock or owned
copies plus the highest-scoring material are shown; Show owned reveals owned
copies that are not upgrade candidates.

For every colonist and slot, Armory scores every weapon variant the colony could
obtain: craftable now, craftable after pending research, buyable from a trader,
or already owned. **Every** variant that beats the current weapon by the upgrade
threshold is listed. Rows are independent options, so one colonist can appear in
several of them. A gold star before the name marks the variant as the best
option in its section for at least one colonist; all weapon names are white.
Role filters (All / Melee / CQB / Assault / Line / Marksman) limit the list to
colonists of that role and re-score the rows for that role.

Research options must also beat the best currently obtainable option by the
threshold, so research never advertises a weapon that is worse than something
already buildable. Owned copies (equipped, carried, or loose) are subtracted
per material:

```
Needed = max(0, Wanted by - owned copies of that material that are not forbidden)
```

Columns:

- `Value`: base market value in silver per copy, before negotiator skill and
  buy/sell multipliers. Craft/Research/Buy rows assume normal quality; Owned rows
  use the actual best copy;
- `Power`: normal-quality base strength before range and pawn fit;
- `Range`: maximum firing range in tiles (`-` for melee);
- `Cost`: per-copy ingredients shown as item icons with `x` counts; a count is
  orange when current stockpiles cannot cover all needed copies. Hover for the
  full ingredient list, current stock and the total for the needed copies;
- `Score`: range-aware expected value for the selected role (or all roles),
  summed over the colonists who would take it; this is the main sort key;
- `Slot`: `Primary`, `Backup`, `Situational`, or `Both`, using the same
  green/blue/cyan colors as the Weapons tab; hover for the slot counts;
- `Wanted by`: colonists who would improve with this variant (may overlap other rows);
- `Owned`: copies of this material in the colony (`2 · 1 forbidden` when some are forbidden);
- `Needed`: copies still missing; `enough` (green) when the variant is the best option
  for someone but already covered;
- `Gain`: average improvement over the current weapon, assuming a newly made
  normal-quality copy of this material; `new slot` when the colonist has nothing in that slot and
  `switch type` when they hold the other primary type;
- `Source`: `craft · bench`, the research project, or `buy`. For craft rows the
  bench is the best **built** bench that can make it; if none is built, the best
  **unlocked** bench is shown instead. A craft row with missing copies and a
  built bench also gets a `Craft` button that queues one bill at that bench,
  restricted to the row's material. It does not equip the weapon.

**Show owned** adds an `Owned` section listing owned material variants for
comparison, using the best actual quality/material copy. Owned rows show no
crafting cost and appear regardless of the active role filter.

Sections follow the order of action: **Craft** (recipe unlocked now),
**Research** (a project unlocks it; `· buy` when a trader can also supply it),
**Buy** (no crafting route, trader only), then **Owned** when Show owned is on.
Within a section, rows are ordered by `Score` (the selected role's score when a
role filter is active), then total gain, best count and needed copies. This is
not pure weapon power: a weapon that suits more colonists can outrank a slightly
stronger one that helps only one. `Power` is the weapon alone; `Score` adds range,
pawn fit, role preference and a light squad-variety penalty.

Rows that are the best option for someone stay visible even when the requirement
is already covered; those show `enough` in green. A gold star before the name
marks the best option in its section for at least one colonist; all names are
white, so the star is the only distinction. Without that, an owned ideal (for
example the hatchet a colonist already carries) would disappear. Click a row to
see one detail line per contributing colonist, with their name, current weapon,
ranged role, individual `Score`, `Slot`, and `Gain` aligned under the same
columns. Variants with no gap are otherwise hidden.

### Readiness
How well the colony is armed, at a glance. One card per colonist, in colonist-bar
order, with a thick **Primary** bar and thin **Backup** and **Situational** bars (the
sidearm bars only with Simple Sidearms). Click a colonist's name to open them in the
Colonists tab.

Each bar compares the slot's weapon with normal-quality weapons this colonist could
have:

- the **full track** is the best weapon the colony could craft at all: after
  research, or in a material it has none of (the tooltip says which);
- the **white tick** is the best weapon it can craft **now**, with an unlocked recipe
  and a material in stock. That is 100%, and the percentage is measured against it;
- the **solid** part is the current weapon, and the **hatched** part is what crafting
  could add today. **Gold** past the tick means better than anything craftable, for
  example an excellent or legendary weapon, or a unique or persona weapon.

Trader-only and owned-only weapons are not part of the baseline: they depend on luck.
The Situational bar measures range coverage like the planner (how well a ranged
weapon closes the gaps of the primary and backup), so 100% there means the gap is
closed as well as a craftable weapon could. A slot shows `not needed`, `waits for the
backup`, or an amber blocker instead when that applies. Hover a bar for the weapons
behind the tick and the track.

On the right:

- **Firepower by range:** the squad's expected ranged damage per second at every
  distance from 3 to 45 tiles, using each colonist's best carried ranged weapon for
  that distance and both hit chances. Dashed lines mark the role bands; columns
  under a quarter of the peak are amber and listed below the chart. Hover a column
  for the biggest contributors.
- **Roles:** how many armed colonists are CQB, Assault, Line, Marksman or melee.

Like the Upgrades list, the readiness data is built only while the tab is open.

### Primary type, range and ranged roles

Every colonist has a **primary type**: `ranged` or `melee`. Armory resolves it in
this order:

1. the player's per-pawn **Primary type** override (`Auto`, `Ranged`, `Melee`);
2. a bonded persona weapon currently in hand (its type wins, and the primary stays
   locked);
3. a worn shield belt that blocks ranged fire (`melee`);
4. the `Brawler` trait (`melee`);
5. the higher Shooting/Melee **passion** (`Major` beats `Minor`, `Minor` beats
   `None`);
6. skill: melee is chosen only when Melee is at least **3 levels higher** than
   Shooting; otherwise ranged is the default. Close skills therefore keep the
   ranged default rather than flipping to melee on a one-point difference.

Only weapons of the chosen primary type are ranked. If the colonist is holding the
other type, the planner automatically equips the best ready weapon of the chosen
type; if none is ready, the current weapon is kept and the detail shows a
mismatch warning. The per-pawn override is saved with the colony and survives
save/load. With Simple Sidearms active and respected, SS's own primary mode owns
the primary type instead; the override is ignored while SS is in control.

RimWorld's hit chance is a per-tile shooting-accuracy curve multiplied by the
weapon's accuracy at that distance. Armory samples that curve over a band around
each pawn's preferred distance, so a chain shotgun and a sniper rifle are never
compared as if both could fire at every range.

The preferred distance is automatic by default:

- the pawn's effective reach is the farthest distance where aim is still half
  of its 10-tile value;
- preferred distance is that reach minus 8 tiles, clamped to 8–34;
- low skill and the Biotech `Nearsighted` gene therefore produce a short-range
  role; high skill with normal long-range accuracy produces a marksman;
- `CQB` is 12 tiles or less, `Assault` 13–22, `Line` 23–30 and `Marksman` 31+.

The colonist detail has a **Range** menu for a per-colonist ranged-role override.
Overrides are saved with the colony (not the mod settings) and survive save/load.
`Auto` returns to the derived role. The **Type** menu next to it controls the
ranged/melee primary type.

A small deterministic personal preference and a sequential duplicate penalty
keep equal pawns from becoming clones. Both are controlled by **Squad variety**
in settings; set it to 0% to disable them. The duplicate penalty applies to
upgrade rows and to the optional primary planner. LMGs and miniguns are treated as
support weapons and receive a 0.75 support penalty so their raw burst DPS does
not make every pawn want one.

`Owned` includes forbidden copies; `Needed` only counts usable ones, and its
tooltip shows how many unforbidding would cover. A research-locked def you
already own shows `more: <project>` when only extra copies need the research.
A pawn is never offered a second copy of an ordinary weapon def they already
carry as a sidearm; primary swaps of the same def are still allowed for quality
upgrades, and persona/unique weapons compare by instance. The same duplicate
check runs against the pawn's live inventory, equipped weapon and queued jobs
immediately before a pickup is ordered, not only against the cached snapshot.

Unlike the planner, the Upgrades tab ignores transient state: a drafted, asleep, or
full-bagged colonist still counts, because the plan is about what the colony
should own, not what a job can do this second. Only permanent gates (age,
violence incapability, manipulation) remove a colonist. Manual-use ranged
weapons (such as a Molotov) are not offered as sidearms; biocoding and bonds do
not apply to hypothetical new copies.

### Log
Session decision log for the planner: time, colonist, action, weapon, and the
reason the action was taken. Actions are `Equip primary weapon`, `Queue backup`,
`Queue situational`, `Drop sidearm`, `Drop extra sidearm`, `Skip upgrade`,
`Drop failed`, `Queue sidearm restore`, `Remember SS sidearm`, `Forget SS sidearm`,
`Align SS primary`, `Manual change: pause` and `Reclaim dropped weapon`. Sidearm pickups are logged when the job is queued, not when
it completes. Routine candidate and cooldown skips are not logged. Newest first,
clearable.

The same decisions, plus full snapshots on map load and on demand, are written
to a persistent rolling log in `ArmoryLogs` next to the save data. **Log
snapshot** captures the current state for a bug report; **Open logs** opens the
folder. The newest five sessions are kept.

---

## Build

```
dotnet build Source/Armory/Armory.csproj -c Release
```

Output: `Armory\Assemblies\Armory.dll`.

NuGet references:

- `Krafs.Rimworld.Ref` `1.6.4871` — reference-only game assemblies. The same DLL
  runs on 1.7; `dotnet run --project tools/ApiCheck -c Release` checks it against
  the installed game (see `docs/TESTING.md`);
- `Microsoft.NETFramework.ReferenceAssemblies` `1.0.3` — lets `dotnet build`
  target `net472` without Visual Studio.

No Harmony dependency yet. No XML patches beyond `MainButtonDef`.

---

## Install for testing

The workspace is junctioned into the game, so building is enough:

```
cmd /c mklink /J "C:\Program Files (x86)\Steam\steamapps\common\RimWorld\Mods\Armory" "C:\Users\mail\Projects\Rimworld Mods\Armory"
```

In RimWorld: enable **Armory** in the mod list, restart, open the **Armory** tab.

> Close RimWorld before rebuilding. Windows locks the loaded `Armory.dll`.

### Publishing to Steam Workshop

`tools/Publish-Armory.ps1 -Prepare` builds a clean release copy and swaps it
into `RimWorld/Mods/Armory`; upload from RimWorld's Mods screen in Dev Mode.
`-Restore` removes the release copy and recreates the development junction.
The full checklist, release-folder contents and Workshop page copy are in
[`docs/WORKSHOP.md`](docs/WORKSHOP.md). The current Workshop item is
[Armory on Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3842538224).

---

## Design principles

### Blockers are status, not exclusion

Map-generated weapons start forbidden. Hiding them would produce "nothing
available" on a fresh map. Instead every usable-in-principle weapon is ranked:

- `Can equip` — can be picked up now;
- `Forbidden`, `Outside allowed area`, `No path to weapon`, `Reserved by another
  job` — soft blockers the player can fix;
- biocoded/bonded/role restrictions — hard blockers, shown under `Cannot equip`.

When the highest-scoring weapon is blocked, the slot card and the candidate table
show it with its blocker, while Armory still acts on the best weapon that is ready.

### What counts as a weapon

`ThingRequestGroup.Weapon` is broader than it sounds: `ThingDef.IsWeapon` is
`category == Item && (verbs or tools) && !IsApparel`. Wood inherits
`ResourceVerbBase`, beer and meals have ingestible verbs.

Armory excludes:

- `IsStuff` resources (wood, steel, …);
- drugs (`IsDrug`), ingestibles (`IsIngestible`), medicine, apparel, shells.

### Scoring

`score = expected range-aware DPS × fit × (1 + AP) × support × variety × 10`

- **Expected DPS** uses the game's real hit chance at each distance around the
  pawn's preferred range, so skill, genes, traits, weapon accuracy and range all
  matter. A generic four-band `DPSA` is shown in the Weapons comparison for
  catalog purposes only.
- **Power** from vanilla StatDefs and VerbProperties: melee DPS/AP; ranged
  DPS × burst/cycle, sustained fire, blended accuracy, armour penetration.
  Modded and Combat Extended weapons use their own numbers.
- Explosive/incendiary/EMP/smoke weapons get a **0.35× situational penalty**.
- Burst weapons of 6+ shots get a **0.75× support penalty** in the per-pawn score.
- **Fit**: relevant skill, melee-vs-ranged mismatch, Brawler, ranged accuracy
  and aim speed, melee hit chance, ideoligion noble/despised disposition,
  optional global ranged/melee preference.
- Hard blockers never become score penalties.
- Factor ledgers are computed lazily only for rows shown in the UI.

### Unavailable colonists

`MapPawns.FreeColonists` is used, not `FreeColonistsSpawned`, so pod/casket
occupants appear. `DescribeUnavailable` walks `ThingOwner → ThingComp →
Building`, and if that fails it searches player buildings and their
`IThingHolder` comps for the pawn. Rows are grey with a reason such as
`In a biosculpter pod`. Their preferences are shown for reference, but they are
excluded from the upgrade plan, best-fit, and automation.

### Ages

Vanilla has **no weapon-specific age gate**. `EquipmentUtility.CanEquip`
applies developmental-stage filtering only to apparel; `Violent` work tags come
from backstory/traits/genes/kind, not age. Children can equip weapons.

Default minimum age is **3**, slider range **0–18**.

### Automation

Automation is on by default. While enabled:

- only weapons that can be equipped now are used; Armory never unforbids anything
  except the weapons a colonist itself dropped when it was downed (setting
  **Reclaim weapons dropped when downed**, on by default);
- every colonist gets one **plan** per snapshot (`Source/Armory/Planning`): what
  happens next in each slot, or the coded reason why not. The planner executes it
  (one step per colonist per pass, re-checked live) and the UI shows the same plan;
- largest upgrades first, then next-best fallback if the top choice is claimed
  or unreachable;
- one claim per weapon instance, held while the pickup job exists (plus 900
  ticks), per-pawn swap cooldown;
- minimum upgrade gain gate;
- equip jobs are queued with `requestQueueing: true`, so work is not
  interrupted; a pawn with a current or queued Armory job is skipped, so a
  resting pawn cannot accumulate duplicate pickup jobs that all run later;
- a manual weapon change (equipping a weapon from the map that Armory did not
  order) pauses that pawn for a configurable period and is logged; Simple
  Sidearms switching between carried weapons is not a manual change;
- skips pacifists, prisoners, slaves, downed/mental pawns, under-age pawns, and
  drafted pawns;
- for a bonded persona weapon, locks the primary only while the bonded weapon is
  equipped; if it is in the bag or on the ground, the primary can still be managed,
  with a warning that another weapon may trigger the persona mood penalty;
- if Auto Arm or Equipment Manager is loaded, automation stays paused unless
  `overrideCompetitor` is enabled.

Every primary and sidearm action, with its reason, goes to the **Log** tab.

### Simple Sidearms coexistence

Simple Sidearms (SS) is optional and read **entirely through reflection**, so Armory
loads in a Core-only game, in any load order, and survives SS updates. Any
reflection failure switches the integration off for the session with one warning.

With SS, every colonist gets three logical slots: **Primary** (SS's primary mode decides
ranged or melee), **Backup** (a sidearm of the opposite type) and an optional
ranged **Situational** sidearm that is only added when it closes a real range gap. Armory:

- respects SS's forced weapon, forced unarmed and prefer-unarmed states and leaves
  those colonists alone;
- aligns SS's default ranged / preferred melee weapon with Armory's primary, so SS's
  white default dots and the first gizmo icon follow the Primary slot;
- validates every candidate with SS's own rules (slots, mass, selection, pacifist
  tools, biocoding) and explains SS's blockers (`All sidearm slots are full`,
  `Can't carry (...)`, `Too heavy for a ranged sidearm`);
- reconciles the carried set: duplicates, unusable sidearms and weapons beyond the
  plan are dropped with SS's intentional-drop API; one usable fallback is kept until
  a replacement is ready;
- changes SS memory only through SS's own API (never by editing its list), for
  example to forget a remembered weapon the colonist no longer has.

SS's primary mode is **per colonist**; changing SS's global default only affects new
colonists. Use the SS gizmo on a colonist to switch it. Turning **Respect Simple
Sidearms** off hands the primary type back to Armory's own assignment.

**Pick Up And Haul** cargo in a colonist's inventory is never counted, remembered or
dropped. If PUAH is loaded but unreadable, Armory leaves that inventory alone.

Full design, rules and examples: [`docs/SIDEARMS.md`](docs/SIDEARMS.md).

---

## Settings reference

All settings are under **Options → Mod settings → Armory**. The page scrolls.

| Setting | Default | Range | Meaning |
|---|---:|---:|---|
| Enable automatic equipping | on | — | Master switch for the planner |
| Run anyway while another manager is loaded | off | — | Bypasses the competitor guard |
| Upgrade check interval | 250 ticks | 120–600 | How often Armory checks for upgrades |
| Wait after a weapon swap | 2500 ticks (~42 s) | 600–10000 | Wait after a weapon swap, per colonist |
| Minimum colonist age | 3 | 0–18 | Vanilla has no weapon age gate |
| Respect manual weapon changes | on | — | Pause after a player/other-mod change |
| Pause after a manual weapon change | 6 h (15000 ticks) | 1–12 h | Length of that pause |
| Reclaim weapons dropped when downed | on | — | Unforbid a recovered colonist's own dropped weapons (within a day, map calm) |
| Respect Simple Sidearms | on | - | SS primary mode owns the primary type; respect forced states, logical primary and sidearm jobs |
| Manage sidearms | on | - | Keep an opposite-type backup and an optional ranged situational sidearm; reconcile extras (Simple Sidearms only) |
| Upgrade sidearms | on | - | Replace the backup or situational sidearm when a better valid option exists |
| Minimum upgrade gain | 10% | 0–50% | Required improvement to recommend or equip a weapon |
| Ranged score weight | ×1.00 | 0.5–2.0 | Global scoring bias |
| Melee score weight | ×1.00 | 0.5–2.0 | Global scoring bias |
| Combat distance bias | 0 tiles | -5–+5 | Shift all preferred ranges closer (negative) or longer (positive) |
| Squad variety | 50% | 0–100% | Per-colonist weapon affinity and duplicate top-choice penalty; 0% disables both |
| Show blocked candidates by default | on | — | Include candidates that cannot be equipped now |
| Snapshot refresh interval | 120 ticks | 30-600 | How often the combat lists recalculate; rebuilds are capped to one per the same number of real seconds, so game speed cannot multiply the cost. The Upgrades list is only calculated while that tab is open |
| Write a persistent diagnostic log | on | — | Rolling per-session log in `ArmoryLogs`; newest five kept |
| Also write the verbose snapshot to `Player.log` | off | — | Map-load snapshot also in `Player.log`; it always goes to the Armory log |

There are no settings migrations: before 1.0, a renamed or removed setting simply
falls back to its default. Per-colonist ranged-role and primary-type overrides are saved
in the colony, not in mod settings.

Snapshot rebuilding is deliberately throttled in real time as well as game
ticks. The combat snapshot is small enough to rebuild while playing, and both it
and the expensive Upgrades list are built incrementally over frames, so
the previous complete snapshot and its Upgrades rows stay visible while the
header shows `updating`. The Upgrades tab shows a calculating message
only when it has no previous rows to display. The header age is shown in real
seconds.

---

## Layout

```
Armory/
  About/                       About.xml, Preview.png (banner), ModIcon.png
  Defs/MainButtonDefs.xml      the Armory main tab (order 25)
  Textures/UI/                 tab glyph, Upgrades best-option star
  Assemblies/Armory.dll        build output
  Source/Armory/               the mod (file map: docs/ARCHITECTURE.md)
    Planning/                  one plan per colonist: what happens next, or why not
    Scoring/                   weapon power, pawn fit, range roles, catalog, blockers
    Compatibility/             Simple Sidearms and Pick Up And Haul, by reflection
    Model/                     snapshot models and coded reasons
    UI/                        the window, one partial file per tab, shared style
    Testing/                   marker-armed test driver and scenario runner (inert in normal play)
  tests/scenarios/             regression scenarios for the suite
  CHANGELOG.md                 what changed per version
  docs/HANDOFF.md              current state, decisions, next steps
  docs/ARCHITECTURE.md         data flow and rules that are easy to break
  docs/SIDEARMS.md             sidearm design and the Simple Sidearms boundary
  docs/RANGE_AND_ROLES.md      range/role research and the shipped model
  docs/RESEARCH.md             API and reference-mod findings
  docs/TESTING.md              test driver, manual checks, pitfalls
  docs/WORKSHOP.md             release copy and upload checklist
  docs/screenshots/            Workshop gallery images
  tools/Test-ArmorySuite.ps1   scenario regression suite in three mod profiles
  tools/Test-Armory.ps1        scripted test on an isolated copy of a real save
  tools/Quicktest-Armory.ps1   quick test on a generated colony
  tools/Publish-Armory.ps1     stages a clean Workshop copy
  tools/Generate-Armory*.ps1   regenerate the icon and banner
```

---

## Diagnostics

- **Persistent diagnostic log** (on by default): one file per session in
  `ArmoryLogs`, next to the save data. It contains the armory version, RimWorld
  version, active Simple Sidearms state, settings summary, every automatic
  decision and full map-load snapshots. The newest five sessions are kept.
  Use **Open logs** in the Log tab or **Open Armory log folder** in settings.
- **Log snapshot** in the Log tab writes the current plan and loaded weapons to
  `Player.log` and to the persistent log. It is the best thing to attach to a
  bug report.
- Enable **Also write the verbose snapshot to Player.log** to get the same
  summary in `Player.log` on every map load.
- Dev mode actions:
  - **Armory → Log weapon snapshot**
  - **Armory → Dump colonist state** (the test driver's dump and checks)
  - **Armory → Unforbid loose weapons**
  - **Armory → Run planner now**
- RimWorld log:
  `%USERPROFILE%\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Logs\Player.log` (1.7; directly in that folder on 1.6)
- Armory logs:
  `%USERPROFILE%\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\ArmoryLogs\`

### Testing

- `tools/Test-ArmorySuite.ps1` runs the regression suite: every scenario in
  `tests/scenarios` builds a small colony from scratch on a quicktest map (colonists
  with set skills and traits, weapons on the floor, in hand, carried, forbidden,
  walled off...), runs it and checks Armory's plan and the outcome. It runs once
  without Simple Sidearms, once with it, and once with Simple Sidearms and Pick Up
  And Haul.
- `tools/Test-Armory.ps1` copies a real save and its config to an isolated folder,
  loads it with the full mod list and lets Armory's built-in driver
  (`Source/Armory/Testing`, inert without its marker file) dump every colonist, run
  ticks and scenarios, check invariants and capture screenshots. The report ends with
  `ARMORY TEST DONE result=PASS|FAIL`.
- `tools/Quicktest-Armory.ps1` starts a generated colony (Core + Armory, optionally
  Simple Sidearms) in `%TEMP%\armory-quicktest`.

The real save, config and mod list are never modified. Full procedure:
[`docs/TESTING.md`](docs/TESTING.md).

---

## Known limitations

- **Sidearm slots are one opposite-type sidearm plus one optional ranged
  complement.** Armory does not add a second weapon of the same slot. It does not
  compute exact mass/weight budgets itself; SS's `CanPickupSidearmInstance` is
  checked per candidate. Remembered weapons the pawn no longer carries are not
  used as loose candidates.
- **Duplicate ordinary defs are not added, and existing extras are removed.**
  The planner and the Upgrades tab skip an ordinary sidearm def the pawn already
  carries in the hand or bag, so a gladius is never followed by a second gladius.
  Persona and unique weapons compare by instance. Duplicates, unusable sidearms,
  and weapons beyond the plan are dropped automatically with Simple Sidearms'
  intentional-drop API. One usable fallback is kept until a replacement is ready.
- **Sidearm replacements can have a brief gap.** With a free Simple Sidearms slot the
  new sidearm is added first. Without one, Armory drops the old sidearm right before
  the colonist walks to the new one. Before dropping it checks
  reachability, reservations, duplicates and SS's per-weapon rules, and only treats
  an SS *slot-count* blocker as solvable by the drop; free-space and total-mass
  blockers are not attempted. If SS still refuses or the job cannot be queued, the
  old weapon is queued for pickup again; a pickup that fails later is not tracked.
  Retries for the same pawn+weapon are suppressed for about 17 minutes after a
  failure, and the detail row shows `Recent upgrade failed`.
- **Simple Sidearms can still re-retrieve a dropped weapon after a downing.**
  Armory does not edit SS's remembered list directly. It drops an unwanted
  retrieval on a later pass and restores the planned sidearm. Disabling SS's
  automatic re-equip gives the cleanest result.
- **Container scanning** is limited to loose/spawned weapons plus ordinary
  shelves/stockpiles. Weapons inside transport pods or pawn inventory are not
  offered as primary candidates; pod occupants are still listed as unavailable
  pawns.
- **The Upgrades tab assumes normal quality for new copies.** Each material variant is
  scored as a normal-quality copy made from that stuff, so a high-skill crafter's
  excellent or masterwork output can beat the estimate. Owned copies are counted
  per material; their individual quality only affects each colonist's current
  baseline, so owning one awful copy also hides the need to craft a better copy of
  the same material. The optional Owned section uses the best actual copy's
  quality/material label for comparison.
- **The Upgrades tab is per def + material, not per item.** Every upgrade variant is
  listed, so wants overlap: a colonist can appear in several rows for the same
  slot. `Need` describes what one row alone would require, not a combined
  shopping list.
- **The Upgrades tab does not buy anything or queue bills automatically.** `buy` comes from the def's
  `tradeability`; it does not know whether a suitable trader is currently
  available. The **Craft** button queues one bill only when clicked, and only
  for a row whose missing copies can be made at a built bench. The **Buy**
  section is usually empty in vanilla because most weapon defs have recipes; it
  is for modded or quest weapons with no crafting route. Research-locked defs
  stay under Research even when a trader could also supply them.
- **Weapons carried by colonists in caravans** are not part of owned supply,
  because the snapshot only sees the current map.
- **Combat Extended** ammo state is not scored beyond its stat effects.
- **Other mods' forced weapons** are not read. Simple Sidearms forced states are;
  a manual change is a primary weapon from the map that Armory did not order.
- **No general auto-unforbid**, by design; only a downed colonist's own weapons.
- **Dropped weapons** stay on the ground; no auto-haul yet.
- **No raid behaviour** yet (e.g., arm everyone when a raid starts).
- **The in-game decision list is session-only** and records primary/sidearm equips,
  drops, and aborted upgrades, not every skip. The persistent `ArmoryLogs` files
  keep the same decisions plus snapshots across sessions. Pawn automation
  pauses/blocks are shown in the Colonists tab and pawn detail.
- **English strings are hardcoded**; localization not started.

---

## Roadmap

Features are considered complete; the 0.13-0.16 quality round (test driver,
correctness, GUI, docs and code) is done. Open ideas, none scheduled:

- explain the Upgrades star and Score vs Gain in the tab itself;
- weapons in transport pods and other containers as candidates;
- optional auto-haul of dropped weapons;
- arm everyone from ready stock when a raid starts;
- localization.

---

## Docs

- [`CHANGELOG.md`](CHANGELOG.md) - what changed in each version.
- [`docs/HANDOFF.md`](docs/HANDOFF.md) - current state, decisions, next steps.
- [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md) - data flow, file map and the
  rules that are easy to break.
- [`docs/SIDEARMS.md`](docs/SIDEARMS.md) - sidearm design and the Simple Sidearms
  boundary.
- [`docs/RANGE_AND_ROLES.md`](docs/RANGE_AND_ROLES.md) - range/role research and the
  shipped scoring model.
- [`docs/RESEARCH.md`](docs/RESEARCH.md) - Auto Arm / Equipment Manager / Simple
  Sidearms internals and vanilla API notes.
- [`docs/TESTING.md`](docs/TESTING.md) - test driver, manual checks and pitfalls.
- [`docs/WORKSHOP.md`](docs/WORKSHOP.md) - release contents, upload checklist and
  Workshop page copy.
