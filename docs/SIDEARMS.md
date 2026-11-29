# Sidearm Loadouts and Simple Sidearms Hand Alignment (0.11.x-0.12.4)

Design and decision record for Armory's sidearm management.

## Goal

Armory owns the full carried weapon plan for each managed colonist:

| Slot | Type | Rule |
|---|---|---|
| **Hand** | Hand type | Best hand weapon, existing rules |
| **Sidearm 1** | Opposite type | Best valid Simple Sidearms sidearm |
| **Sidearm 2** | Ranged | Optional complement that covers a real range gap |

Priority is Hand, then Sidearm 1, then Sidearm 2. Armory never drops Sidearm 1
to make room for Sidearm 2.

For a ranged hand, Sidearm 1 is melee and Sidearm 2 is another ranged weapon.
For a melee hand, both sidearms are ranged.

## Why duplicates happened

Simple Sidearms stores remembered weapons as a list of def + material pairs.
The list is not a set and can contain the same weapon twice. When a pawn is
downed, Simple Sidearms deliberately keeps that memory so the pawn can recover
weapons afterwards. On recovery `JobGiver_RetrieveWeapon` retrieves one weapon
per remembered entry, including duplicates.

Armory's 0.10.8 guard only stopped Armory from adding another sidearm. It could
not stop Simple Sidearms from retrieving one independently. `Multiple backups`
was a safety report, not a repair. Armory now reconciles the carried set and
repairs extras instead of refusing to act.

## Simple Sidearms boundary

Armory does **not** edit Simple Sidearms' `rememberedWeapons` list directly.

- Armory may call Simple Sidearms' own `DropSidearm` for a weapon it
  intentionally drops.
- The drop uses `intentionalDrop: true` and `unmemorise: true`. This is the
  sanctioned way to say "this drop was deliberate, do not retrieve it again".
  It is not a direct edit of the memory list.
- Since 0.12.0, Armory also calls SS's `InformOfAddedPrimary`,
  `SetRangedWeaponTypeAsDefault` and `SetMeleeWeaponTypeAsPreferred` to make the
  Armory hand the remembered, default hand. This uses SS's own API, not direct
  field/list edits.
- If Simple Sidearms still retrieves a weapon that is beyond the plan, Armory
  drops it on a later scan and restores the planned weapon if needed.
- Since 0.12.5 Armory forgets **phantom** memory entries (remembered by SS but
  not held by the pawn) through SS's own `ForgetSidearmMemory`, the same call as
  the gizmo's right-click "forget", after a one-hour grace so a short SS
  retrieval after a downing can still finish. It never edits the list directly
  and never touches the forced weapon. See the 0.12.5 section below.

### Recommended Simple Sidearms setting

Disabling Simple Sidearms' automatic re-equip is **no longer required for hand
consistency** since 0.12.0 aligns the hand preference. It still gives Armory
full control of sidearm restoration. Armory must remain correct when Simple
Sidearms' retrieval is enabled.

### Gizmo order and the white dots

SS's gizmo sorts **carried** weapons by equipped first, then market value. The
order is not a stable slot order, and editing it would require a Harmony patch.
The two white dots mark SS's `DefaultRangedWeapon`.

Armory therefore does not reorder icons. It aligns the default/preferred weapon
to the Armory hand. The hand is then both the equipped weapon and the default,
so it appears first and carries the white dots. The remaining sidearms follow
SS's value sort.

## Sidearm 2 selection

Sidearm 2 is not chosen by raw combat score. It is chosen by **range gap
coverage**:

1. Build a per-distance expected-DPS profile for the Hand and Sidearm 1 using
   the pawn's real aim curve, weapon hit chance, armor penetration, fit and
   support penalties.
2. For each distance, find the best result achievable by a valid ranged
   candidate.
3. A candidate gets credit only for improving distances where the current
   Hand + Sidearm 1 combination is weak. Improvements in already-strong bands
   receive little or no credit.
4. Require at least one weak band to improve by the normal upgrade threshold
   (10% by default). If no real gap exists, leave Sidearm 2 empty.
5. Explain the choice in the UI by band, for example:
   `Sidearm 2: Heavy SMG, covers close range (3-12), +38% there`.

The band names and centers follow the existing combat roles:

| Band | Distance |
|---|---|
| Close | 3-12 tiles |
| Short | 13-22 tiles |
| Medium | 23-30 tiles |
| Long | 31-40 tiles |

Examples:

- Sniper hand + melee sidearm: pistol or light SMG for close range.
- Shotgun or SMG hand + melee sidearm: rifle or sniper for long range.
- Assault rifle hand: often no useful second sidearm.
- Melee hand + rifle sidearm: pistol or light SMG for close range.
- Melee hand + sniper sidearm: pistol or light SMG for close range.

Armory excludes manual-use weapons, grenades and EMP-only items, unbonded
persona weapons, non-droppable weapons, and duplicate defs from automatic
Sidearm 2 selection. A weapon that Simple Sidearms rejects for mass or slot
limits remains visible with the Simple Sidearms reason.

## Full reconciliation

Every planner pass, for each managed colonist:

1. Wait while a Simple Sidearms sidearm or equip job is running. Do not act
   while downed, drafted, or in a mental state.
2. Count all carried combat weapons, including the equipped weapon. Simple
   Sidearms can temporarily draw a sidearm, so physical equipment/inventory
   location is not the same as the logical slot.
3. Choose keepers:
   - best carried copy for each planned slot;
   - one usable fallback of a missing type until a legal replacement exists;
   - do not drop bonded persona weapons, quest-lodger weapons, tools with stat
     offsets, or destroy-on-drop weapons.
4. Drop duplicates and weapons beyond the plan with Simple Sidearms'
   `DropSidearm`.
5. Add missing planned sidearms in priority order, after Simple Sidearms'
   own capacity and legality checks.
6. Record every drop, addition and failure in the Log tab.

The existing `Multiple backups` status becomes a transient cleanup state.
Hashoytt's two steel gladiuses become one gladius plus a legal ranged sidearm
when capacity allows; if no legal ranged sidearm exists, one gladius is kept
and Sidearm 2 reports why it is empty.

### Fallback rule

Armory drops duplicates and extras immediately. It keeps one usable
wrong-type sidearm until a legal replacement is ready, so it never weakens a
pawn just to match the ideal plan. There is no opt-out setting.

### Overriding Simple Sidearms preferences

Simple Sidearms' default ranged weapon and preferred melee weapon are treated
as automatic bookkeeping, not player intent. Armory ignores them when choosing
the plan and may replace those weapons. Forced weapon and forced unarmed states
remain hard vetoes, as before.

### Drawn-sidearm guard

Simple Sidearms can temporarily draw Sidearm 2 as the primary. Armory must not
interpret that as a missing sidearm or a hand downgrade:

- sidearm counts come from the carried set, not inventory alone;
- drafted colonists are never acted on;
- once undrafted, Armory aligns Simple Sidearms' default with the planned hand and
  puts that hand back through Simple Sidearms' own inventory-equip helper (since
  0.14.0 alignment is always on while Simple Sidearms is respected). A no-gap
  Sidearm 2 is removed afterwards;
- the switch to a sidearm is never treated as a manual change, because the
  weapon came from the colonist's own inventory;
- the UI may show the currently held sidearm on the Hand line in the meantime,
  marked `(sidearm in hand)`, while the planned hand is shown in the detail.

## UI

The Colonists list uses multi-line rows:

```text
Hashoytt                 Hand       Marksman rifle (good)          Fully equipped     -16%
                         Sidearm 1  Steel gladius (excellent)
                         Sidearm 2  Heavy SMG (normal)             covers close
```

- Name on the left, slot lines to the right.
- Status and `Best vs current` on the first line, right-aligned.
- `Hand` green, `Sidearm 1/2` blue, multiple slots cyan, blocked orange.
- Variable row height: one line without Simple Sidearms, three with it.
- Empty Sidearm 2 shows `no useful gap`, `no free slot`, or the Simple
  Sidearms reason.
- The whole block is selectable and double-click still jumps to the colonist.

The detail pane gets separate `Hand slot`, `Sidearm 1` and `Sidearm 2`
sections. Sidearm 2 shows its coverage band and gain, not only the generic
combat score.

The Weapons tab uses `Sidearm 1` and `Sidearm 2` best-use statuses. The Upgrades
tab uses `Hand`, `Sidearm 1`, `Sidearm 2` and `Both` (cyan), and includes
Sidearm 2 demand.

All user-facing `Backup` text becomes `Sidearm`. Internal names are renamed
where safe; serialized settings field names stay unchanged.

## Capacity

Armory uses the installed Simple Sidearms limits. The current test configuration
has three total slots including the hand, separate melee/ranged allowances, and
relative-mass caps per sidearm. That permits hand plus two sidearms, but often
requires a pistol-sized Sidearm 2. If Simple Sidearms allows only one sidearm,
Sidearm 2 remains empty with the Simple Sidearms reason.

## Version

This is **0.11.x-0.12.4**, the sidearm-loadout and SS hand-alignment milestone.
0.11.0 shipped reconciliation, rename, multi-line UI, Sidearm 2 selection and
demands together. 0.11.1 fixed a sidearm left in hand outside combat and a stale
Sidearm 2 whose range gap disappeared. 0.12.0 aligns SS's per-pawn default
ranged / preferred melee weapon with the Armory hand. 0.12.1 clarifies blocked
Sidearm 2 candidates and cleans extra melee / non-weapon SS sidearms. 0.12.2
excludes Pick Up And Haul cargo and repairs missing SS sidearm memory. 0.12.3
shows the real post-drop SS blocker and fixes redundant Sidearm 2 cleanup.

## Decisions

- Sidearm 2 is added only when it closes a real range gap.
- Melee pawns get two ranged sidearms.
- Extras and duplicates are dropped; one usable fallback is kept until a
  replacement is ready; no opt-out.
- Armory does not edit SS memory directly. It uses SS's own `DropSidearm`,
  `InformOfAddedPrimary`, `SetRangedWeaponTypeAsDefault` and
  `SetMeleeWeaponTypeAsPreferred` methods.
- Simple Sidearms' default/preferred hand is aligned with Armory's assignment by
  default, with an opt-out; forced states are always respected.
- Gizmo icon order is SS's equipped-first/value sort and is not patched. The hand
  appears first because it is equipped and default.
- Colonist rows are multi-line; labels are `Sidearm 1` and `Sidearm 2`.
- One 0.11.0 release with both implementation stages.

## 0.11.1 follow-up

During post-release testing Kruecke had an unremembered unique weapon equipped
(Simple Sidearms' diagonal marker). It was not an Armory sidearm pickup, but
Armory classified it as Sidearm 2 and its `DrawnSidearm` guard blocked every
correction outside combat.

The fix:

- A remembered sidearm that still fills a gap is Simple Sidearms' business;
  Armory leaves it alone outside combat. A sidearm in hand only pauses the
  planner while the pawn is drafted.
- An **unremembered** sidearm in hand is temporary. Outside combat Armory puts
  the remembered planned hand back through Simple Sidearms'
  `equipSpecificWeaponFromInventory` helper; the old sidearm goes to inventory.
  A remembered **no-gap Sidearm 2** is also restored and removed so the stale
  weapon does not occupy an SS slot.
- A Sidearm 2 that no longer covers a gap is dropped after trying a useful
  replacement. The UI appends `no useful gap` and shows `Cleaning up sidearms`.
- The UI distinguishes `Sidearm drawn` (combat), `Sidearm in hand` (remembered
  and useful), and `Restoring hand` (temporary or no-gap weapon being replaced).
- The persistent `ArmoryLogs` file records the decisions and snapshots needed to
  diagnose the next case.

Live test on the same save: Kruecke's Burngun was moved to inventory, Seeking
Justice was restored as the hand, and the Burngun was dropped as a no-gap
Sidearm 2. The test was repeated with the Burngun added to SS's remembered list;
it was still restored and removed. Chef and Rathat still carried remembered
sidearms that covered a gap; Armory left those to Simple Sidearms. Useful
Sidearm 2 weapons were kept. Build clean: 0 warnings, 0 errors.

## 0.11.0 implementation status

Implemented in 0.11.0. Live-tested on an isolated copy of the current save at
1600x900 with Simple Sidearms enabled:

- Hashoytt started with two steel gladiuses; Armory kept one, dropped the extra,
  and equipped a legal SMG as Sidearm 2.
- A forced downing/recovery cycle did not leave a persistent duplicate; the
  planned set was restored after Simple Sidearms retrieval.
- Sidearm 2 was equipped for Hashoytt, Trebo, Chef, Elsie and Rathat; heavy
  candidates remained visible with SS's mass blocker.
- Rathat's drawn Light SMG showed the anti-materiel rifle as the stowed hand,
  marked the SMG `(drawn)`, and did not trigger the manual-change pause.
- The Upgrades Slot column fits `Sidearm 1`/`Sidearm 2`.
- Build clean: 0 warnings, 0 errors.

Refreshed `docs/screenshots/` at 1920x1080 (16:9, UI scale 1.25) for 0.12.0.
Pending: verify in the user's normal game at their normal resolution.

0.11.1 re-tested the same save after the stale-sidearm fix. Kruecke's
unremembered Burngun was replaced by the remembered hand and dropped as a no-gap
Sidearm 2. Chef and Rathat had remembered sidearms in hand; at the time Armory
left them to Simple Sidearms. Useful Sidearm 2 weapons remained. The persistent
diagnostic log captured the restore and drop. Build clean: 0 warnings, 0 errors.

## 0.12.0 follow-up: align SS hand preference

Rathat's machine pistol kept appearing first in the SS gizmo with the two white
dots even though Armory planned the anti-materiel rifle. Root cause: SS enforces
its per-pawn `DefaultRangedWeapon` in
`equipBestWeaponFromInventoryByPreference`; Armory read SS state but never
aligned that preference. The gizmo also sorts by equipped first, then value, so
the first icon is simply the equipped weapon.

Fix: when **Respect Simple Sidearms** and **Align Simple Sidearms hand
preference** are on:

- Armory sets SS's default ranged / preferred melee weapon to the Armory hand
  through SS's own methods.
- A carried hand that is not remembered is added with `InformOfAddedPrimary`.
  This also clears the temporary diagonal marker.
- Alignment is skipped while drafted, during a manual pause, and for forced /
  forced-unarmed / prefer-unarmed pawns.
- With the preference aligned, a remembered sidearm in hand is safely restored
  and kept as a sidearm; SS no longer pulls it back over the hand.
- The hand plan uses Armory's own carried-hand score, not SS's DPS QuickSwitch,
  so hand upgrades and default alignment cannot chase each other.
- `Eligibility.IsWorkTool` no longer treats every weapon with
  `equippedStatOffsets` as a tool; real weapons such as the unique
  anti-materiel rifle remain valid hands.

Live-tested on the current save:

- Rathat: default changed from machine pistol to anti-materiel rifle; the rifle
  became the hand and the machine pistol remained a useful Sidearm 2.
- Chef: unremembered sniper was remembered, set as SS default, and restored.
- Kruecke: no-gap Burngun was restored away and dropped.
- Trebo: preferred melee weapon set to the persona monosword.
- With alignment off: no alignment writes, Rathat stayed on the machine pistol.
- Build clean: 0 warnings, 0 errors. Screenshots refreshed for 0.12.0.

## 0.12.1 follow-up: cleanup and Sidearm 2 clarity

- Sidearm 2 detail rows put gap-closing candidates first, even when Simple
  Sidearms blocks them. Ready weapons with no coverage show `No useful gap`
  instead of `Can equip`, and the compact tooltip names the best blocked
  complement and its SS blocker.
- Melee colonists now drop melee weapons beyond the hand. The best carried hand
  candidate is protected.
- Armory cleans SS memories for non-Armory items. An equippable melee/ranged item
  (for example a modded beer bottle) is dropped from the SS sidearm set and its
  memory entry cleared; a non-equippable remembered item is only forgotten and
  stays in inventory. Work tools, fire extinguishers and non-equippable
  stat-boost items remain protected.
- Live-tested on the current save: Triss lost an extra Steel knife and an
  SS-remembered Beer sidearm in one planner cycle, leaving Monosword / Dual
  Agony. Build clean: 0 warnings, 0 errors.

## 0.12.2 follow-up: Pick Up And Haul compatibility

Pick Up And Haul stores hauling cargo in the pawn's inventory and tracks it in
`CompHauledToInventory`. Armory was treating that cargo as carried sidearms,
which could drop the real remembered sidearm and interfere with hauling.

- `PickUpAndHaulAdapter` reads the PUAH comp through reflection.
- Hauled items are excluded from carried-weapon scoring, counts, best carried
  hand, UI text, SS memory repair and all drop paths.
- `SimpleSidearmsAdapter.DropSidearm` refuses hauled items as a final guard.
- If a planned carried sidearm is missing from SS memory, Armory calls
  `InformOfAddedSidearm` and records `Remember SS sidearm`.
- Verified on the current save: Grant and Jerry regained their remembered steel
  gladius; a synthetic hauled plasteel gladius was ignored and not dropped.
  Build clean: 0 warnings, 0 errors.

## 0.14.0: one plan per colonist (quality round, phase 1)

Before 0.14.0 the planner and the UI each decided on their own what should happen
(hand upgrades, sidearm adds and upgrades), and the UI ran path and reservation
checks for every row on every frame. Reasons were free text compared with
`StartsWith`. Scenario runs (`tools/Test-Armory.ps1 -Scenario ...`) also showed
four behavior bugs. All of this was reworked:

- **Reasons** (`Model/Reason.cs`): every blocker is a `Reason` with a
  `ReasonCode` and one sentence-case text. Code decides on codes (for example
  `SlotBlockerResolvedByDrop` checks `AllSlotsFull`), the UI only shows the text.
  Biocoded weapons whose owner is gone say who it was.
- **Plan** (`Planning/`): `PlanBuilder` runs once per finished snapshot and gives
  every colonist a `PawnPlan`: a hold (why nothing happens now), ordered steps
  (restore hand, equip hand, drop, add, upgrade) and per slot either the step,
  the blocked best option with its reason, or a note. Weapons are reserved across
  colonists in planning order; colonists on hold do not reserve. All expensive
  checks happen here, at most six per slot.
- **Planner** (`ArmoryPlanner`) only executes: at most one step per colonist per
  pass, re-validated live. The UI, Log and test dump show the same plan.
- **Manual changes**: only a hand weapon taken from the map that Armory did not
  order counts (weapons held within the last day are the colonist's own). Simple
  Sidearms switching to a carried sidearm, including after a downing, no longer
  pauses the colonist for six hours. Every pause is logged (`Manual change:
  pause`).
- **Downing**: weapons a colonist dropped when downed are unforbidden once it can
  act again, within a day and while the map is calm (`Reclaim dropped weapon`,
  setting **Reclaim weapons dropped when downed**).
- **Retrieval**: while Simple Sidearms remembers a lost weapon that lies available
  on the map, Armory leaves that slot to SS for the phantom grace period (one
  hour), then forgets the memory and fills the slot itself. Before, both fetched
  a weapon and one had to be dropped again. After Armory fills a slot, a
  remembered weapon of the same kind that is no longer available is forgotten.
- **Drop-first upgrades** happen only when the colonist can start the pickup now
  (not asleep, in bed, or in a non-interruptible or player-forced job), and the
  pickup interrupts the current casual job instead of waiting in the queue. With a
  free Simple Sidearms slot, an upgrade is added first and the old weapon is
  cleaned up as an extra, so the slot is never empty.
- **Claims** last while the pickup job exists (plus 900 ticks), not a fixed
  900 ticks.
- Removed: the combat-draw branches (`CombatSidearmDraw` was always false), the
  Simple Sidearms QuickSwitch hand baseline, the **Equip drafted colonists** and
  **Align Simple Sidearms hand preference** settings (alignment is always on),
  `DropBackup` and other dead code. Every Simple Sidearms reflection failure now
  disables the integration once with a logged reason
  (`SimpleSidearmsAdapter.DisabledReason`). Quest-lodger drop failures back off.

Scenario results on the current save (`-Scenario all`, 12000 ticks): the downed
colonist was healed, its dropped weapons reclaimed and re-armed without a manual
pause; destroyed, dropped and drawn sidearms settled; no `LOOP`, `STUCK`,
`MANUAL_PAUSE` or Armory errors.

## 0.12.5 follow-up: phantom sidearm memory

Simple Sidearms keeps a remembered def + material entry after the weapon is
gone (sold, destroyed, lost while downed, left behind). The gizmo shows it as a
faded icon ("Right click to forget about ..."), with the `D` marker when it is
still the default ranged weapon, and SS keeps trying to retrieve a match. Triss
remembered a unique carbine she no longer carried.

- `SimpleSidearmsAdapter.GetMissingRememberedWeapons` matches remembered entries
  against everything the pawn holds (equipment, all inventory including PUAH
  cargo, carried thing) as a multiset. Unmatched entries are phantoms. The
  forced weapon (normal or drafted) is never reported; a stale default ranged /
  preferred melee pair is, since its weapon is gone.
- The sidearm pass forgets one phantom per pawn per pass with SS's
  `ForgetSidearmMemory` (removes one entry; clears default/preferred only when
  no copy remains), after the pawn has shown a phantom for one in-game hour
  (2500 ticks). The grace restarts after 12000 unobserved ticks (downed, away).
  Skipped while drafted and under all existing sidearm gates (manual pause, SS
  forced state, sidearm jobs, cooldown). Logged as `Forget SS sidearm` /
  `Remembered by SS but no longer carried`.
- Verified on an isolated copy of the current save: 7 phantoms on 5 colonists
  (Triss's unique carbine; Banks's unique light SMG and minigun; Hashoytt's
  marksman rifle and uranium mace; Rathat's anti-materiel rifle; Grant's unique
  service rifle) were forgotten within 6000 ticks, with no other planner actions
  and no re-retrieval. Build clean: 0 warnings, 0 errors.

## 0.12.4 follow-up: safety and consistency

- Coverage: a band is weak relative to the Hand + Sidearm 1 loadout's own
  strongest band; candidates only earn credit for closing that existing gap (no
  candidate-created reference). The carried Sidearm 2 is chosen by coverage.
- Cleanup keepers: hand, logical hand, Sidearm 1, Sidearm 2; SS's QuickSwitch
  pick only while hand alignment is inactive. All-protected extras wait.
- Memory repair and restoration require the weapon to be in the pawn's own
  inventory and not PUAH cargo; a pawn is not acted on again until a snapshot
  started after its last Armory action. This removed the 0.12.3 drop/remember
  loop.
- Drop-first only for SS slot-count blockers, after deep reachability and live
  duplicate checks.

## 0.12.3 follow-up: drop-first blockers and redundant Sidearm 2 cleanup

(The cleanup part was reversed in 0.12.4.)

SS checks total slots before some per-type limits. A carbine could therefore show
`All sidearm slots are full` initially but still be too heavy after freeing a slot.
The Sidearm 2 detail row now requires `Ready || UpgradeAfterDrop` before calling
it an upgrade and displays the deeper blocker when drop-first validation fails.

Extra cleanup no longer protects BestCarriedSidearmTwo unconditionally. The
current hand, best carried hand and Sidearm 1 remain protected, but a redundant
Sidearm 2 can be dropped so it cannot keep SS full through every replacement.

Verified on an isolated current save: Rathat's 3 kg Carbine shows `Too heavy for a
ranged sidearm` and Love's SMG stays put. Hashoytt's extra Bolt-action rifle is
dropped once, his Battle rifle stays carried, and the former drop/restore loop is
gone. Build clean: 0 warnings, 0 errors.
