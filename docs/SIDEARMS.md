# Sidearms and Simple Sidearms

How Armory manages sidearms, and where its responsibility ends and Simple Sidearms'
begins. This describes the current design. The history of how it got here is in
[`CHANGELOG.md`](../CHANGELOG.md) (0.11.0 to 0.14.0).

Sidearm management needs Simple Sidearms (SS). Without it, Armory manages only the
hand weapon.

## Loadout

| Slot (UI name) | Type | Rule |
|---|---|---|
| **Hand** (Primary) | The hand type | The best hand weapon of that type |
| **Sidearm 1** (Backup) | The opposite type | The best weapon that passes SS's sidearm rules |
| **Sidearm 2** (Situational) | Ranged | Optional; only when it closes a real range gap |

- The player sees the slots as **Primary**, **Backup** and **Situational**, and the
  hand type as the primary type. The code (`WeaponSlot.Hand`, `Sidearm1`, `Sidearm2`)
  and this document keep the internal names.
- A ranged hand gets a melee Sidearm 1 and a ranged Sidearm 2.
- A melee hand gets two ranged sidearms.
- Priority is Hand, then Sidearm 1, then Sidearm 2. Armory never drops one slot to
  fill another.
- With SS active and respected, SS's per-colonist primary mode (`Ranged`, `Melee`,
  `BySkill`) sets the hand type, and Armory's hand-type override is ignored.

## Hand and logical hand

SS keeps exactly one weapon in `equipment.Primary` and the others in the inventory,
and it may draw a sidearm temporarily. Armory therefore separates two things:

- The **equipped** weapon: whatever is in hand right now.
- The **logical hand**: the best carried weapon of the hand type, scored at the
  colonist's preferred range.

The plan always works with the logical hand. A drawn sidearm does not confuse it:

- **While drafted**, nothing is changed. The UI shows the sidearm in hand.
- **Outside combat**, Armory aligns SS's default ranged / preferred melee weapon to
  the logical hand. It then puts the hand back through SS's own inventory-equip
  helper (`PlanAction.RestoreHand`), once the colonist can be interrupted (not
  asleep or resting).
- **A sidearm switch is never a manual change**, because the weapon came from the
  colonist's own inventory.

### Alignment with SS's hand preference

SS enforces its per-colonist `DefaultRangedWeapon` / `PreferredMeleeWeapon` among
carried weapons. If that preference pointed at a sidearm, SS would keep pulling it
back over Armory's hand. Armory therefore always aligns the preference with its hand,
through SS's API:

- `SetRangedWeaponTypeAsDefault` and `SetMeleeWeaponTypeAsPreferred`;
- `InformOfAddedPrimary` when the hand is not remembered. This also clears SS's
  diagonal "temporary" marker.

The SS gizmo sorts weapons with the equipped one first, then by market value. Armory
does not reorder it. Once the hand is both equipped and the default, it comes first
and carries the white default dots.

## Sidearm 2: range-gap coverage

Sidearm 2 is not chosen by raw score. Armory builds a per-distance expected-DPS
profile from:

- the colonist's real aim curve;
- each weapon's hit chance;
- armour penetration;
- fit and support penalties.

It builds this profile for the Hand + Sidearm 1 loadout, then evaluates candidates
by band:

| Band | Distance |
|---|---|
| Close | 3-12 tiles |
| Short | 13-22 tiles |
| Medium | 23-30 tiles |
| Long | 31-40 tiles |

- A band is **weak** when it is below the loadout's own strongest band.
- A candidate gets credit only for closing an existing gap.
- A candidate must improve its best weak band by the upgrade threshold (10% by
  default). Otherwise Sidearm 2 stays empty (`No useful gap`).
- A carried Sidearm 2 is chosen the same way. A new candidate replaces it only with
  clearly better coverage.

Typical results:

- A sniper hand pairs with a pistol or light SMG.
- A shotgun hand pairs with a rifle.
- An assault rifle often needs no Sidearm 2.

The detail table lists the gap-closing candidates first, including blocked ones with
their SS reason. Ready weapons that close no gap show `No useful gap`.

Excluded from automatic sidearms:

- manual-use weapons, grenades and EMP-only items;
- unbonded persona weapons;
- weapons that cannot be dropped;
- a second copy of an ordinary def the colonist already carries. Persona and unique
  weapons compare by instance.

## Reconciling the carried set

Simple Sidearms remembers weapons as a list of def + material pairs. The list can
contain duplicates, and SS retrieves every entry after a downing. Armory therefore
reconciles what is actually carried, instead of only adding weapons.

Each pass, when no SS job is running and the colonist is not on hold:

1. **Keepers** are:
   - the equipped hand and the logical hand;
   - Sidearm 1 and Sidearm 2.

   One usable weapon of a missing type is also kept until a legal replacement is
   ready. Armory never weakens a colonist just to match the plan.
2. **Extras** are dropped with SS's `DropSidearm(weapon, intentionalDrop: true,
   unmemorise: true)`. This is SS's sanctioned "this drop was deliberate, do not
   retrieve it" call. Extras are:
   - duplicates;
   - unusable sidearms;
   - weapons beyond the plan;
   - a Sidearm 2 whose gap disappeared, after a useful replacement was tried;
   - extra melee weapons on a melee colonist.

   If every extra is a keeper, cleanup waits.
3. **Missing slots** are filled, after SS's own capacity and legality checks
   (`EquipSecondary`).
4. **Upgrades** replace one slot at a time:
   - **Free SS slot:** add the new weapon first. The old one becomes an extra and is
     dropped later, so the slot is never empty.
   - **No free slot:** drop the old weapon first, immediately before the pickup. This
     happens only for an SS **slot-count** blocker, and only when the colonist can
     start the pickup now. While the colonist is asleep, resting, on an ordered job or
     on a job that must not be interrupted, the step waits and the plan says why
     (`Waiting (asleep)`). Pickups that are only queued go ahead meanwhile.

   If SS still refuses after the drop, or the job cannot start, the old weapon is
   queued again. The failure is remembered for 60,000 ticks.

Every drop, addition, memory change and failure goes to the Log tab and to the
persistent log.

Never dropped or added automatically:

- work tools and fire extinguishers;
- items that are not weapons but boost a stat;
- persona weapons;
- `destroyOnDrop` items;
- stacks;
- Pick Up And Haul cargo.

## SS memory upkeep

Armory never edits SS's remembered list directly. It uses only SS's own calls. All of
them require the weapon to be in the colonist's own inventory and not PUAH cargo.

| Situation | Action |
|---|---|
| A carried planned sidearm is missing from memory | `InformOfAddedSidearm` (`Remember SS sidearm`) |
| SS remembers an equippable non-weapon (e.g. a modded beer bottle) | The item is dropped as an extra |
| SS remembers a non-equippable item | `ForgetSidearmMemory`; the item stays in the inventory |
| SS remembers a weapon the colonist no longer holds (a "phantom") | `ForgetSidearmMemory` after a one-hour grace (`Forget SS sidearm`) |
| Armory filled a slot while SS still remembers a lost weapon of that kind | That memory entry is forgotten |

**Phantom grace:**

- While a remembered lost weapon lies available on the map, SS gets one in-game hour
  to fetch it. Armory leaves that slot alone during that time.
- The grace restarts after 12,000 ticks without observation, for example while the
  colonist is downed or away.
- The forced weapon is never treated as a phantom.

## Capacity and blockers

Armory uses the limits of the installed Simple Sidearms. With the Basic preset:

- the cap is 1.9 kg for a melee sidearm and 2.7 kg for a ranged sidearm;
- there are 3 slots in total, including the hand.

So a 2 kg Monosword is a valid melee hand but not a melee sidearm. Heavy rifles often
fail as Sidearm 2, which is therefore often a pistol.

SS's terse failures are expanded into distinct reasons:

- `All sidearm slots are full`: SS's slot **count**;
- `Can't carry (X kg, Y kg free)`: the remaining inventory **weight**;
- `Too heavy for a ranged sidearm` / `... melee sidearm`: SS's per-type mass cap.

SS's `isValidSidearm` ignores `RelativeWeight`. Armory always uses
`SimpleSidearmsAdapter.IsValidSidearmForPawn`, which adds the relative mass check and
the pacifist tool rule.

For a drop-first upgrade, Armory checks the rules SS would apply after the drop. If
the weapon would still be too heavy, the row shows that blocker instead of an upgrade.

## Vetoes

These SS states stop all automation for the colonist:

- a forced weapon or forced unarmed, normal or drafted;
- prefer unarmed;
- a running or queued `EquipSecondary` / `ReequipSecondary` / `ReequipSecondaryCombat`
  job.

Turning **Respect Simple Sidearms** off gives the hand type back to Armory's own
assignment. Sidearm management keeps running.

## Pick Up And Haul

PUAH stores hauling cargo in the colonist's inventory and tracks it in
`CompHauledToInventory`. Armory reads that set through reflection. Cargo is excluded
from:

- carried-weapon scoring and counts;
- the logical hand;
- SS memory upkeep;
- every drop path. `SimpleSidearmsAdapter.DropSidearm` refuses cargo as a final guard.

If PUAH is loaded but its state cannot be read, Armory blocks inventory changes for
that colonist.

## Recommended SS settings

None are required. Disabling SS's automatic re-equip gives Armory full control over
restoring sidearms. If SS re-equips instead, Armory drops any extra on its next pass.
