# Architecture

How Armory is put together, and the rules in the code that are easy to break. The
README describes what the mod does for players. `docs/SIDEARMS.md` describes the
sidearm design and the Simple Sidearms boundary.

Slot names: the code says Hand, Sidearm 1 and Sidearm 2 (`WeaponSlot`); the UI says
Primary, Backup and Situational, and "primary type" for the hand type.

## Data flow

```
ArmoryMapComponent (per map)
  │  ticks: snapshot cadence + planner cadence
  ▼
ArmorySnapshotBuilder.SnapshotBuildJob   (time-sliced over frames)
  │  colonists → PawnAnalysis (hand type, role, ranked hand candidates,
  │              carried sidearms, Sidearm 1/2 candidates)
  │  loose weapons → WeaponAnalysis
  ▼
PlanBuilder.BuildAll(snapshot)           (once per finished snapshot)
  │  every colonist → PawnPlan: Hold reason, ordered Steps, per-slot SlotPlan
  ▼
ArmorySnapshot  ──────────────┬──────────────┬─────────────────┐
  ▼                           ▼              ▼                 ▼
ArmoryPlanner.Run        MainTabWindow   ArmoryStateDump   ArmoryDiagnostics
(execute ≤1 step per     (Colonists,     (test driver,     (persistent log)
 colonist, live checks)   Weapons, ...)   debug action)
```

Two parts of the snapshot are not on this path:

- The **Upgrades** list (`ArmorySnapshotBuilder.Upgrades.cs`). It is expensive and
  only the Upgrades tab reads it. `ArmoryMapComponent.EnsureUpgrades` builds it
  lazily while the tab is open, also time-sliced. The planner never needs it.
- The **Readiness** report (`ArmorySnapshotBuilder.Readiness.cs`), built the same
  way by `ArmoryMapComponent.EnsureReadiness` for the Readiness tab only. The tab
  keeps showing the last complete report while the next one is built.
- **Session state** that a snapshot cannot hold lives in `ArmoryPlanner`'s static
  dictionaries. This covers:
  - claims;
  - the time of the last hand and sidearm action;
  - manual pauses;
  - failed drops;
  - recently held weapons;
  - phantom timers.

  `ArmoryGameComponent` resets this state when a game loads. The game component also
  holds the session decision log and saves the per-colonist role and hand-type
  overrides.

## Source map

| Path | Contents |
|---|---|
| `ArmoryMod.cs` | Mod entry, settings, competitor detection (`AutomationActive`) |
| `ArmorySettings.cs` | Settings fields and the scrolling settings page |
| `ArmoryMapComponent.cs` | Snapshot cache, real-time throttle, planner tick, Upgrades and Readiness builds |
| `ArmoryGameComponent.cs` | `DecisionKind`, session decision log, saved per-colonist overrides |
| `ArmoryDiagnostics.cs` | Persistent rolling log in `ArmoryLogs` |
| `ArmorySnapshotBuilder.cs` | Pawn analysis, unavailable/pod lookup, hand type and role |
| `ArmorySnapshotBuilder.Incremental.cs` | Time-sliced snapshot and Upgrades build jobs |
| `ArmorySnapshotBuilder.Sidearms.cs` | Carried sidearms, Sidearm 1/2 keepers and candidates, drawn sidearm |
| `ArmorySnapshotBuilder.Upgrades.cs` | Upgrades rows: ideal loadout against owned copies |
| `ArmorySnapshotBuilder.Readiness.cs` | Readiness: each slot against the best craftable now and after research, squad firepower, roles |
| `Planning/ArmoryPlan.cs` | `PawnPlan`, `SlotPlan`, `PlanStep`, `PlanAction` |
| `Planning/PlanBuilder.cs` | The only place that decides what Armory wants |
| `ArmoryPlanner.cs` | Run loop, session state, claims, hard blocks, pruning |
| `ArmoryPlanner.Execute.cs` | One plan step turned into a job, with live checks |
| `ArmoryPlanner.Upkeep.cs` | Manual-change observation, reclaiming, SS memory upkeep, hand alignment |
| `Model/ArmoryModels.cs` | Snapshot, `PawnAnalysis`, candidates, Upgrades rows |
| `Model/ReadinessModels.cs` | `ReadinessReport`, `PawnReadiness`, `SlotReadiness`, firepower profiles |
| `Model/Reason.cs` | `ReasonCode` + `Reason`; code decides on codes, the UI shows the text |
| `Scoring/*` | Weapon power, pawn fit, range profile and roles, catalog and probes, variants, eligibility |
| `Compatibility/SimpleSidearmsAdapter*.cs` | Reflection bridge: binding and state, `.Rules` (read-only), `.Memory` (the only state changes) |
| `Compatibility/PickUpAndHaulAdapter.cs` | Reads PUAH cargo through reflection |
| `UpgradeCrafting.cs` | Queues one bill from an Upgrades row |
| `WeaponFilter.cs` | The one definition of "a real weapon" |
| `UI/ArmoryStyle.cs` | Palette, one-pixel rules, section bars, cards, labels |
| `UI/MainTabWindow_Armory*.cs` | Window shell plus one partial file per tab; Colonists also has `ColonistDetail` and `CandidateTables` |
| `Testing/*` | Marker-armed test driver, scenario suite (parser, colony builder, runner), save-test actions, state dump, invariants |
| `DebugActions_Armory.cs` | Dev-mode actions |

## Rules that are easy to break

### Game integration

- **`ArmoryGameComponent(Game game)`** must not call `: base(game)`. The base class
  only has an implicit parameterless constructor, and RimWorld creates the component
  with `Activator.CreateInstance(type, game)`.
- **Use `FreeColonists`, not `FreeColonistsSpawned`**, for the snapshot, so that
  colonists in pods and caskets are listed (greyed out). The planner uses the
  spawned list.
- **Pod lookup:** the holder chain first, then the player's buildings and their
  `IThingHolder` comps. If a pod still says `Not on the map`, inspect that
  container's holder type and add a targeted check.
- **Weapon filter:** `Item && !IsStuff && !IsDrug && !IsIngestible && !IsMedicine &&
  !IsApparel && !IsShell`. Beer, meals, medicine and shells are not weapons.
- **Jobs:**
  - Hand equips and sidearm adds use `TryTakeOrderedJob(job, JobTag.Misc,
    requestQueueing: true)`, so the colonist finishes the current work first.
  - The pickup after a drop-first upgrade uses `requestQueueing: false`. The slot is
    already empty, so the colonist goes now. It only happens when
    `CanInterruptNow` allows it.
- **Vanilla `Equip` drops the old primary** through `MakeRoomFor`; there is no
  custom swap job.
- **`EquipSecondary` is resolved through `DefDatabase<JobDef>`** and never referenced
  by type.
- **Competitor guard:** if Auto Arm (`snues.autoarm`) or Equipment Manager
  (`lordkuper.equipmentmanager`) is loaded, `AutomationActive` is false unless
  `overrideCompetitor` is set.
- **Settings page** has its own scroll view and measures `Listing_Standard.CurHeight`.

### Plan and planner

- **`PlanBuilder` decides; the planner only executes.** Do not add "should we?" logic
  to `ArmoryPlanner.Execute*`. Add it to the plan, so the UI, the Log and the test
  dump show it too. The executor may only refuse because of live state:
  - reachability and reservations;
  - duplicates;
  - jobs that are running;
  - SS refusing the weapon.
- **Live re-check before acting.** A plan describes the world when the snapshot
  started. The planner skips a colonist when any of these holds:
  - its plan has a hold;
  - its weapons changed since the snapshot (`LoadoutChanged`);
  - the snapshot started before Armory's last action for it (`IsStaleForPawn`);
  - `PlanBuilder.HoldReason` returns a reason with live state.

  Do not gate the planner on "a snapshot is updating". That starves automation.
  The planner uses `PeekSnapshot` and requests a refresh.
- **At most one step per colonist per pass.** The hand and sidearm cooldowns are
  separate (`swapCooldownTicks`). Simple Sidearms memory upkeep (clean, forget,
  repair) counts as the step.
- **Planning order:** colonists with the largest ready hand gain plan first
  (`PlanningOrder`), so the best weapon goes to whoever gains most from it.
  Weapons are reserved across colonists in that order. A colonist on hold does not
  reserve.
- **Expensive checks** (paths, reservations) run in the builder, at most six per slot
  (`MaxDeepChecks`). The UI reads the plan and never re-checks per frame.
- **Claims** last while the pickup job exists, plus 900 ticks.
- **Failed drop-first attempts** are remembered per colonist and weapon for 60,000
  ticks (`failedDropUntil`, session only).
- **Manual change:** only a hand weapon taken from the map that Armory did not order
  counts. Weapons held within the last day (`RecentlyHeldTicks`) are the colonist's
  own, so Simple Sidearms switching to a carried weapon is not a manual change.
- **No general auto-unforbid.** Only weapons a colonist dropped when downed are
  unforbidden: within a day, while the map is calm, and only with
  `reclaimDroppedWeapons` on.
- **Bonded weapon:** the hand is locked (`HandLocked`) only while the bonded weapon is
  equipped. An unbonded persona weapon is never auto-equipped, because bonding is
  permanent.

### Slots and scoring

- **Hand and sidearm typing uses strict `IsRangedWeapon` / `IsMeleeWeapon`**, not SS's
  broader "melee-capable" rule. A gun with a stock bash is a ranged weapon.
- **Ranged and melee are never ranked together.** Upgrades are same-type only. Armory
  never drops one slot to fill another.
- **Shared replacement baselines:**
  - Sidearm 1: `PawnAnalysis.TryGetSidearmOneReplacement`;
  - Sidearm 2: the carried coverage keeper (`BestCarriedSidearmTwo`);
  - Hand: `HandBaselineScore`.

  The planner, the Upgrades tab and the UI must use the same values.
- **Drop targets** exclude persona weapons, `destroyOnDrop` items, work tools, stacks
  and PUAH cargo (`Eligibility.IsDroppableSidearm`). Cleanup keepers are:
  - the current hand and the logical hand;
  - Sidearm 1 and Sidearm 2.

  When every extra is a keeper, cleanup waits.
- **Hypothetical weapons** (Upgrades) are normal quality with default or chosen stuff.
  Probes are unspawned `ThingWithComps`, created once per def. Never spawn them and
  never save them.
- **The Upgrades tab ignores transient state.** `IsUpgradeEligible` applies only
  permanent gates: on the map, alive, age, violence, manipulation and job tracker. A
  drafted or sleeping colonist still counts.
- **Research before buying** in the Upgrades sections. Most vanilla weapons are
  tradeable, so "buyable" cannot exclude a def that research locks.
- **Owned defs join the catalog** before it is read. Otherwise a colony holding a
  forbidden rifle would be told to craft a knife.

### Simple Sidearms and Pick Up And Haul

- **Reflection only.** Armory must load in a Core-only game. Every entry point checks
  `Active`. Any reflection failure disables the integration for the session, with
  one logged warning.
- **State changes only through SS's own API.** Calls that change SS state live in
  `SimpleSidearmsAdapter.Memory.cs`:
  - `DropSidearm`, with `intentionalDrop` and `unmemorise`;
  - `InformOfAddedPrimary` and `InformOfAddedSidearm`;
  - `ForgetSidearmMemory`;
  - setting the default and preferred weapon;
  - `equipSpecificWeaponFromInventory`.

  Never edit `rememberedWeapons` directly.
- **Live ownership** is required for every change to memory or inventory. The item
  must be in the colonist's own inventory and must not be PUAH cargo. When PUAH is
  loaded but its state cannot be read, inventory changes are blocked.
- **`isValidSidearm` ignores `RelativeWeight`.** Use
  `SimpleSidearmsAdapter.IsValidSidearmForPawn`, which adds the relative mass check
  and the pacifist tool rule. A 2 kg Monosword passes `isValidSidearm` but fails the
  real check.
- **Only an SS slot-count blocker can be solved by a drop**
  (`SlotBlockerResolvedByDrop`). Mass and free-space blockers cannot.
- **SS forced states** are an automation veto:
  - drafted and forced unarmed;
  - drafted and forced weapon;
  - forced unarmed;
  - forced weapon;
  - prefer unarmed.
- **SS jobs:** skip a colonist that is running or has queued `EquipSecondary`,
  `ReequipSecondary` or `ReequipSecondaryCombat`.

### UI

- **Rich text** (Quality Colors) renders when it fits. When it does not fit, the
  plain text is cut with an ellipsis; markup never leaks. Measure after stripping
  tags (`TextUtil`).
- **Headers use the row width** (scrollbar-aware), not the full pane.
- **Lines** go through `ArmoryStyle.HLine` / `VLine`, which snap to physical pixels.
  At UI scale 1.25, a raw 1-unit rule is drawn one or two pixels thick depending on
  where it lands.
- **Colours** come from `ArmoryStyle` and keep their meaning:
  - green: ok;
  - blue: planned action;
  - amber: waiting or blocked;
  - red: cannot;
  - grey: unavailable.
- Check layouts at 1920x1080 with UI scale 1.0 (Workshop users) and at 3440x1440 with
  UI scale 1.25 (the author).

### Testing hooks

- `Source/Armory/Testing` ships in the DLL but does nothing without the
  `armory-test.txt` marker, which only `tools/Test-Armory.ps1` and
  `tools/Test-ArmorySuite.ps1` write, into an isolated folder. Do not add test hooks anywhere else.
- Never force-close the user's running game. The test scripts refuse to start while
  RimWorld runs.
