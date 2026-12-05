# Changelog

Newest first. One entry per version. The long per-version notes written up to 0.15.0
(root causes, live-test results, screenshots) are kept in git history:
`git show ea492a5:docs/HANDOFF.md`. The tag `v0.6.7-stable` marks the last build
before the Upgrades (then "Demand") rework.

## 0.18.0 - Readiness tab

- New **Readiness** tab: one card per colonist with a thick Primary bar and thin
  Backup and Situational bars. Each bar spans the best normal-quality weapon the
  colony could craft at all (after research, or in a material not in stock), with a
  tick at the best weapon craftable now
  (100%), the current weapon solid, what crafting could add hatched, and anything
  above 100% (quality, unique or persona weapons) in gold. Click a name to open the
  colonist.
- The Readiness tab also shows the squad's firepower by range (hit-chance-weighted
  DPS from 3 to 45 tiles, weak ranges in amber) and the role distribution.
- The readiness data is built lazily and time-sliced, like the Upgrades list.
- Test driver: captures wait until lazily built tab content is complete.

## 0.17.2 - player-facing slot names

- The weapon slots have player-friendly names: **Primary**, **Backup** and
  **Situational** instead of Hand, Sidearm 1 and Sidearm 2, and the hand type is now
  the primary type. This covers every tab, status, tooltip, the settings page, the
  README and the Workshop text. The code keeps the old names (`WeaponSlot`).
- The grey "No useful Sidearm 2" status is now "No situational needed", and the
  orange "No usable Sidearm 2" is "Situational blocked", so the two no longer look
  alike.

## 0.17.1 - scenario regression suite

- New regression suite: `tools/Test-ArmorySuite.ps1` runs the scenarios in
  `tests/scenarios`. Each scenario builds a small colony from scratch on a quicktest
  map, with set skills, traits and apparel, and weapons on the floor, in hand,
  carried, as Pick Up And Haul cargo, forbidden, biocoded or walled off. It then runs
  a script of `run`, `do` and `expect` steps and the invariant checks. The suite
  runs in three mod profiles: without Simple Sidearms, with it, and with Simple
  Sidearms plus Pick Up And Haul. Format and usage: `docs/TESTING.md`.
- Fixed: a colonist incapable of violence made RimWorld log "Attempted to calculate
  value for disabled stat ShootingAccuracyPawn" while Armory scored it. Found by the
  suite.
- The `STUCK` invariant ignores colonists in a swap cooldown or manual pause.

## 0.17.0 - RimWorld 1.7

- Supports RimWorld 1.6 and 1.7 with the same DLL. 1.7 replaces Unity with Ludeon's
  own engine on .NET 10 but still runs `net472` mods, and every game and Unity member
  Armory uses exists in 1.7. `About.xml` lists `1.7`, so the mod list no longer marks
  Armory "incompatible version".
- The map-load snapshot goes to `Player.log` only with "Also write the verbose
  snapshot to Player.log" on, as the setting says. It is still written to the Armory
  log. Before, it always went to `Player.log`, which on 1.7 adds a stack trace to
  each of its several hundred lines.
- Steps that act on the spot (putting the hand weapon back, a drop-first sidearm
  upgrade) wait while the colonist is asleep, resting, on an ordered job or on a job
  that must not be interrupted, and the plan now says so: `Waiting (asleep). Next:
  ...` in the banner and `Waiting: asleep` in the list. Before, the plan showed only
  `Next: ...` and nothing happened. Queued pickups behind a waiting step go ahead.
- Tools: the test scripts start `RimWorld.exe` and read the 1.7 log location. The new
  `tools/ApiCheck` checks Armory.dll against an installed game.
- Banner footer: "RimWorld 1.6 / 1.7".

## 0.16.1 - full candidate tables

- Colonists tab: the candidate table of the selected slot lists every candidate. The
  detail pane scrolls, so the 5/15-row limit, its two settings and the "N more" line
  were removed. The `[+] Cannot equip` list is no longer capped at 40.
- The factor ledger of a hand candidate is computed only when its row is opened.

## 0.16.0 - docs and code cleanup (quality round, phase 3)

- Docs: this changelog replaces the per-version sections of `docs/HANDOFF.md`, which
  is now a short handoff. The new `docs/ARCHITECTURE.md` covers the data flow and the
  rules that are easy to break. `docs/SIDEARMS.md` describes the current design
  without version history. The per-version manual checks in `docs/TESTING.md` were
  folded into one checklist, and the README was brought up to date.
- Code: removed unused members. Internal names now match the UI: "Demand" is now
  "Upgrades" (`UpgradeRow`, `UpgradeCrafting`, ...) and "Backup" is now "Sidearm 1"
  (`BestCarriedSidearmOne`, `DecisionKind.EquipSidearmOne`, ...).
- Code: the planner re-checks a colonist with the same `PlanBuilder.HoldReason`
  that built the plan.
- Code: the large files were split into partial classes:
  - `SimpleSidearmsAdapter`: binding, `.Rules` and `.Memory`;
  - `ArmorySnapshotBuilder`: core, `.Incremental`, `.Sidearms` and `.Upgrades`;
  - `ArmoryPlanner`: core, `.Execute` and `.Upkeep`;
  - the Colonists tab: list, `ColonistDetail` and `CandidateTables`.
- No behaviour changes.

## 0.15.0 - GUI redesign (quality round, phase 2)

- The window grows with the screen: 70% x 72%, at least 1280x720, at most 2200x1000.
- `MainTabWindow_Armory` is split into one partial file per tab.
- `UI/ArmoryStyle.cs` holds one palette with fixed meanings:
  - green: ok;
  - blue: planned action;
  - amber: waiting or blocked;
  - red: cannot;
  - grey: unavailable.

  It also provides one-pixel rules snapped to the pixel grid, section bars, cards and
  banners.
- Colonists tab:
  - one line per colonist, with short labels and a status dot;
  - the detail shows a plan banner (the next step, or why nothing happens), notes
    only when something needs attention, three clickable slot cards, and the
    candidate table of the selected slot ("Cannot equip" collapsed).
- Weapons tab:
  - accuracy columns appear only on wide tables; otherwise they are in the DPSA
    tooltip;
  - repeated reasons under "Colonists by score" collapse to "same as above".

## 0.14.0 - one plan per colonist, correctness pass (quality round, phase 1)

- Every blocker is a coded `Reason` (`Model/Reason.cs`) instead of free text.
- `PlanBuilder` (`Planning/`) gives every colonist one `PawnPlan` per snapshot:
  - a hold reason, the ordered steps, and per slot the step or the blocked best
    option;
  - the planner executes it, and the UI, the Log and the test dump show the same
    plan;
  - weapons are reserved across colonists in planning order.
- A manual change is now only a hand weapon taken from the map that Armory did not
  order. Simple Sidearms switching to a carried weapon no longer pauses the
  colonist.
- Weapons a colonist dropped when downed are unforbidden once it can act again,
  within a day and while the map is calm (setting **Reclaim weapons dropped when
  downed**).
- When Simple Sidearms remembers a lost weapon that lies on the map, SS gets the
  phantom grace period to fetch it before Armory fills the slot.
- Drop-first upgrades:
  - happen only when the colonist can start the pickup now;
  - with a free SS slot, an upgrade is added first, so the slot is never empty.
- Claims last as long as the pickup job, plus 900 ticks.
- Removed:
  - the settings `equipDrafted` and `alignSimpleSidearms` (alignment is always on);
  - the SS QuickSwitch hand baseline;
  - the combat-draw code paths.
- Any reflection failure disables the Simple Sidearms integration once, with a
  logged reason.
- Test driver: scenario presets, and the `STUCK`, `MANUAL_PAUSE` and
  `PENDING_PICKUPS` checks.

## 0.13.0 - scripted save test driver (quality round, phase 0)

- The throwaway live-test scaffold is replaced by a permanent driver in
  `Source/Armory/Testing`. It stays inert unless `tools/Test-Armory.ps1` arms it.
- The driver loads a copy of a save, dumps the state of every colonist, runs N ticks,
  lists the decisions, runs invariant checks and captures screenshots of any view at
  any resolution.
- Dev-mode debug action **Dump colonist state**.

## 0.12.5

- Phantom Simple Sidearms memory (a remembered weapon the colonist no longer holds) is
  forgotten through SS's own `ForgetSidearmMemory`, after a one-hour grace period.

## 0.12.4 - management safety and consistency pass

- Armory never acts on analysis older than the colonist's last Armory action.
- Changes to SS memory and hand restores require live ownership of the weapon and
  must not touch Pick Up And Haul cargo.
- The manual pause now also covers sidearms.
- Adapter failures fail closed.
- Sidearm 2 is selected by coverage.
- Replacement baselines and the Upgrades tab are consistent.
- UI and log wording is accurate.

## 0.12.3

- The Sidearm 2 detail shows the real Simple Sidearms blocker that remains after a
  drop, instead of a false upgrade promise.
- Extra-sidearm cleanup can drop a redundant Sidearm 2.

## 0.12.2

- Pick Up And Haul cargo is excluded from loadout scoring and from every drop path.
- A carried sidearm that Simple Sidearms has forgotten is remembered again.

## 0.12.1

- Blocked Sidearm 2 complements are listed first, with their blocker.
- Weapons that close no range gap are labelled `No useful gap`.
- Extra melee weapons are dropped from melee colonists.
- SS memories that point at equippable items that are not weapons are cleaned up.

## 0.12.0 - Simple Sidearms hand alignment

- SS's default ranged / preferred melee weapon follows the Armory hand, and the hand
  is remembered through SS's API.
- A remembered sidearm left in hand is restored after alignment.
- Weapons with stat offsets no longer count as work tools.
- Performance:
  - snapshots are built incrementally and throttled in real time;
  - the Upgrades list is only built while its tab is open.

## 0.11.1

- Outside combat, the remembered hand is restored for an unremembered sidearm or a
  Sidearm 2 that closes no range gap.
- Remembered sidearms that still fill a gap are left to Simple Sidearms.
- Persistent rolling diagnostic log in `ArmoryLogs`, with **Log snapshot** and
  **Open logs** buttons.

## 0.11.0 - sidearm loadouts

- Hand, Sidearm 1 and Sidearm 2 slots.
- Sidearm 2 is scored by the range gap it closes.
- The carried set is reconciled: duplicates are cleaned up and a drawn sidearm is
  handled.
- Multi-line Colonists rows.
- Sidearm 2 rows in Upgrades.

## 0.10.x

- 0.10.11: removed an extra gap after a blocked hand reason.
- 0.10.10: Value is the second column, and the Weapons detail pane was polished.
- 0.10.9: sortable base market value columns in Weapons and Upgrades.
- 0.10.8: current and queued Equip/EquipSecondary jobs count as busy, so resting
  colonists cannot pile up pickup jobs.
- 0.10.7: Upgrades bills are named `Armory: <item>`.
- 0.10.6: accuracy is shown as percentages, and costs as icon/count groups.
- 0.10.5: sortable accuracy columns and wider tables.
- 0.10.4: weapon comparison columns, role filters and Best by role, Upgrades rows per
  material with material-locked bills, and the Owned section.
- 0.10.3: double-click a row to jump to the colonist or weapon on the map.
- 0.10.2: drop-first backup upgrades, a biocoded-owner guard, and unusable backups are
  excluded from baselines.
- 0.10.1: UI and list-limit polish.
- 0.10.0:
  - a typed hand without Simple Sidearms;
  - passion-first role assignment;
  - Brawler, shield and bonded-weapon handling;
  - automatic hand-type alignment and a per-colonist hand-type override.

## 0.9.x

- 0.9.2:
  - refreshed icon and banner;
  - `Best vs current` column;
  - release staging (`tools/Publish-Armory.ps1`).
- 0.9.1: the Colonists list follows the colonist bar order.
- 0.9.0:
  - release text and banner;
  - automatic equipping and sidearm management are on by default.

## 0.8.x

- 0.8.6: simpler crossed-weapons icon without a background.
- 0.8.5: Armory seal icon, `About/ModIcon.png`, tab order 25.
- 0.8.4: Pawns/Demand renamed to Colonists/Upgrades.
- 0.8.3: interface wording pass.
- 0.8.2: Source column encoding fix.
- 0.8.1: unbonded persona weapons are manual-only.
- 0.8.0: range-aware combat scores, automatic and override roles, squad variety, and
  a Range column.

## 0.7.x - Demand becomes a build plan (now the Upgrades tab)

- 0.7.11: separate list limits for hand and backup.
- 0.7.10: two-line pawn detail.
- 0.7.9: bills use `RecipeDef.MakeNewBill()`, so bills with an unfinished thing work.
- 0.7.8: shows the best built bench, and adds a Craft button.
- 0.7.7: Score column, aligned detail rows.
- 0.7.6: gold star on the best rows.
- 0.7.5: ordered by expected strength.
- 0.7.4: no duplicate backup weapon defs.
- 0.7.3: main-tab icon.
- 0.7.2: the best option stays visible when it is already covered.
- 0.7.1: options for Craft, Research and Buy.
- 0.7.0: ideal loadout against owned copies, over all obtainable defs.

## 0.6.x - typed hand and backup slots

- 0.6.7: shorter weight blocker, numbered lists, section headers.
- 0.6.6: wider reason columns.
- 0.6.5: SS capacity blockers explained.
- 0.6.4: clearer decision log.
- 0.6.3: the hand is locked only while a bonded weapon is equipped.
- 0.6.2: reasons why automation is not acting.
- 0.6.1: drop-first pre-check fix (`isValidSidearm` ignores relative weight), and
  failed drops are remembered.
- 0.6.0:
  - typed hand and backup slots;
  - same-type-only upgrades;
  - add-first or drop-first depending on SS slots.

## 0.5.x

- 0.5.1: explicit SS role blockers.
- 0.5.0: sidearm upgrades, sidearm status in Weapons.

## 0.4.x - Simple Sidearms sidearm assignment

- 0.4.2: settings column fix, SS role clarity.
- 0.4.1: an over-strict SS preference block was fixed.
- 0.4.0: add-only sidearm assignment through `EquipSecondary`.

## 0.3.0 - Simple Sidearms coexistence

- Reflection adapter, forced states, primary mode, carried-primary baseline and SS
  job guard.

## 0.2.x - planner

- 0.2.3: pod lookup fallback, column fixes, beer/drug filter.
- 0.2.2: default minimum age 3, tab size 1280x720.
- 0.2.1: the settings page scrolls, and unavailable colonists are greyed out.
- 0.2.0:
  - optional planner, with claims, cooldown and a decision log;
  - Log tab.

## 0.1.x - inspector

- 0.1.1: rich-text-safe cells.
- 0.1.0: read-only inspector with Pawns, Weapons and Demand tabs.
