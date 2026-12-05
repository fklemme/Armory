using System.Collections.Generic;
using Armory.Compatibility;
using RimWorld;
using Verse;
using Verse.AI;

namespace Armory
{
    /// <summary>
    /// Upkeep outside the plan: watching held weapons for manual changes, reclaiming
    /// weapons dropped when downed, and keeping Simple Sidearms' memory and hand preference
    /// in line.
    /// </summary>
    public static partial class ArmoryPlanner
    {
        // ---- observation: manual changes and weapons lost when downed ------------------

        /// <summary>
        /// Compares what the colonist holds with the previous pass. A new hand weapon is a
        /// manual change only when it comes from the map and Armory did not order it;
        /// Simple Sidearms switching between carried weapons (combat draws, recovery after
        /// a downing, the gizmo) is not. Runs for drafted colonists too, so an equip order
        /// during a fight is still recognised.
        /// </summary>
        private static void Observe(Pawn pawn, ArmorySettings settings, int now)
        {
            if (pawn == null || pawn.equipment == null)
            {
                return;
            }
            int pawnId = pawn.thingIDNumber;
            ThingWithComps primary = pawn.equipment.Primary;
            int primaryId = primary == null ? 0 : primary.thingIDNumber;
            List<ThingWithComps> held = HeldWeapons(pawn);

            Observation observation;
            if (!observations.TryGetValue(pawnId, out observation))
            {
                observation = new Observation { Primary = primaryId, Held = held };
                MarkHeld(observation, held, now);
                observations[pawnId] = observation;
                return;
            }

            if (pawn.Downed)
            {
                if (!observation.Downed)
                {
                    observation.Downed = true;
                    List<ThingWithComps> lost = new List<ThingWithComps>();
                    for (int i = 0; i < observation.Held.Count; i++)
                    {
                        if (!held.Contains(observation.Held[i]))
                        {
                            lost.Add(observation.Held[i]);
                        }
                    }
                    observation.LostWhenDowned = lost.Count == 0 ? null : lost;
                    observation.LostTick = now;
                }
            }
            else
            {
                observation.Downed = false;
                if (primary != null && primaryId != observation.Primary)
                {
                    int issued;
                    bool ours = lastIssuedWeapon.TryGetValue(pawnId, out issued) && issued == primaryId;
                    if (ours)
                    {
                        manualUntil.Remove(pawnId);
                        lastIssuedWeapon.Remove(pawnId);
                        lastIssuedTick.Remove(pawnId);
                    }
                    else if (settings.respectManualEquip &&
                             !WasRecentlyHeld(observation, primaryId, now))
                    {
                        manualUntil[pawnId] = now + settings.manualCooldownTicks;
                        ArmoryGameComponent.Record(now, pawn, primary, DecisionKind.ManualPause,
                            string.Format("Equipped without Armory; pausing {0:0.#} h",
                                settings.manualCooldownTicks / 2500f));
                    }
                }
            }
            observation.Primary = primaryId;
            observation.Held = held;
            MarkHeld(observation, held, now);
        }

        private static List<ThingWithComps> HeldWeapons(Pawn pawn)
        {
            List<ThingWithComps> held = new List<ThingWithComps>();
            if (pawn.equipment.Primary != null)
            {
                held.Add(pawn.equipment.Primary);
            }
            if (pawn.inventory != null && pawn.inventory.innerContainer != null)
            {
                for (int i = 0; i < pawn.inventory.innerContainer.Count; i++)
                {
                    ThingWithComps thing = pawn.inventory.innerContainer[i] as ThingWithComps;
                    if (thing != null && thing.def != null && thing.def.IsWeapon)
                    {
                        held.Add(thing);
                    }
                }
            }
            return held;
        }

        private static void MarkHeld(Observation observation, List<ThingWithComps> held, int now)
        {
            for (int i = 0; i < held.Count; i++)
            {
                observation.RecentlyHeld[held[i].thingIDNumber] = now;
            }
        }

        private static bool WasRecentlyHeld(Observation observation, int thingId, int now)
        {
            int tick;
            return observation.RecentlyHeld.TryGetValue(thingId, out tick) &&
                   now - tick <= RecentlyHeldTicks;
        }

        /// <summary>
        /// A downed colonist drops its weapons and the game forbids them, so neither SS nor
        /// Armory would pick them up again. Once the colonist can act and the map is calm,
        /// unforbid exactly those weapons (if still lying on this map).
        /// </summary>
        private static void TryReclaimDroppedWeapons(Pawn pawn, ArmorySettings settings, int now)
        {
            Observation observation;
            if (pawn == null || !observations.TryGetValue(pawn.thingIDNumber, out observation) ||
                observation.LostWhenDowned == null)
            {
                return;
            }
            if (!settings.reclaimDroppedWeapons || now - observation.LostTick > ReclaimWindowTicks)
            {
                observation.LostWhenDowned = null;
                return;
            }
            if (pawn.Downed || pawn.Drafted || pawn.InMentalState || pawn.Map == null ||
                pawn.Map.dangerWatcher.DangerRating == StoryDanger.High)
            {
                return;
            }
            for (int i = 0; i < observation.LostWhenDowned.Count; i++)
            {
                ThingWithComps weapon = observation.LostWhenDowned[i];
                if (weapon != null && weapon.Spawned && weapon.Map == pawn.Map &&
                    weapon.IsForbidden(Faction.OfPlayer))
                {
                    weapon.SetForbidden(false, false);
                    ArmoryGameComponent.Record(now, pawn, weapon, DecisionKind.ReclaimDropped,
                        "Dropped when downed; unforbidden so it can be picked up again");
                }
            }
            observation.LostWhenDowned = null;
        }

        // ---- Simple Sidearms memory upkeep -------------------------------------------

        private static bool CleanStaleSidearms(PawnAnalysis analysis, int now)
        {
            Pawn pawn = analysis.Pawn;
            if (pawn == null || pawn.inventory == null ||
                pawn.inventory.innerContainer == null ||
                PickUpAndHaulAdapter.CargoStateUnknown(pawn))
            {
                return false;
            }

            HashSet<Thing> hauled = PickUpAndHaulAdapter.GetHauledItems(pawn);
            for (int i = pawn.inventory.innerContainer.Count - 1; i >= 0; i--)
            {
                ThingWithComps thing = pawn.inventory.innerContainer[i] as ThingWithComps;
                if (thing == null || thing.def == null ||
                    (hauled != null && hauled.Contains(thing)) ||
                    WeaponFilter.IsWeaponDef(thing.def) ||
                    Eligibility.IsWorkTool(thing.def) ||
                    !SimpleSidearmsAdapter.IsRemembered(pawn, thing))
                {
                    continue;
                }

                bool equippable = (thing.def.IsMeleeWeapon || thing.def.IsRangedWeapon) &&
                                  !thing.def.destroyOnDrop &&
                                  thing.GetComp<CompBladelinkWeapon>() == null;
                if (equippable)
                {
                    // SS's gizmo lists every carried melee/ranged item, remembered or
                    // not. Drop the one SS is holding as a sidearm so it disappears
                    // from that set; this also clears the memory entry.
                    return TryDropNonWeaponSidearm(pawn, thing, now);
                }

                if (!SimpleSidearmsAdapter.CanForgetSidearmMemory ||
                    !SimpleSidearmsAdapter.ForgetRememberedSidearm(pawn, thing) ||
                    SimpleSidearmsAdapter.IsRemembered(pawn, thing))
                {
                    continue;
                }
                lastSidearm[pawn.thingIDNumber] = now;
                ArmoryGameComponent.Record(now, pawn, thing,
                    DecisionKind.ForgetSidearmMemory,
                    "Not an Armory weapon; removed from SS memory");
                return true;
            }
            return false;
        }

        /// <summary>
        /// Forgets Simple Sidearms memory entries whose weapon the pawn no longer holds
        /// (sold, destroyed, lost while downed, left behind). SS shows them as faded
        /// gizmo icons and keeps trying to retrieve a matching weapon, which competes
        /// with the Armory loadout. Armory re-plans sidearms from the map itself, so a
        /// remembered-but-missing entry has no job left. A grace period leaves SS time
        /// for its own short retrievals; forced / default / preferred pairs are never
        /// touched (see <see cref="SimpleSidearmsAdapter.GetMissingRememberedWeapons"/>).
        /// One entry per pass, through SS's own ForgetSidearmMemory.
        /// </summary>
        private static bool ForgetPhantomSidearms(PawnAnalysis analysis, int now)
        {
            Pawn pawn = analysis.Pawn;
            if (pawn == null || pawn.Drafted || !SimpleSidearmsAdapter.CanForgetSidearmMemory)
            {
                return false;
            }
            int pawnId = pawn.thingIDNumber;
            List<SimpleSidearmsAdapter.MissingMemory> missing =
                SimpleSidearmsAdapter.GetMissingRememberedWeapons(pawn);
            if (missing.Count == 0)
            {
                phantomWatch.Remove(pawnId);
                return false;
            }

            PhantomWatch watch;
            if (!phantomWatch.TryGetValue(pawnId, out watch) ||
                now < watch.First || now - watch.Last > PhantomWatchGapTicks)
            {
                // Start (or restart after a long unobserved gap) the grace period.
                watch.First = now;
            }
            watch.Last = now;
            phantomWatch[pawnId] = watch;
            if (now - watch.First < PhantomGraceTicks)
            {
                return false;
            }

            SimpleSidearmsAdapter.MissingMemory entry = missing[0];
            int before = SimpleSidearmsAdapter.CountRemembered(pawn, entry.Def, entry.Stuff);
            if (!SimpleSidearmsAdapter.ForgetRememberedPair(pawn, entry.Def, entry.Stuff) ||
                SimpleSidearmsAdapter.CountRemembered(pawn, entry.Def, entry.Stuff) >= before)
            {
                return false;
            }
            lastSidearm[pawnId] = now;
            ArmoryGameComponent.Record(now, pawn, entry.Label,
                DecisionKind.ForgetSidearmMemory,
                "Remembered by SS but no longer carried");
            if (ArmoryMod.Settings != null && ArmoryMod.Settings.debugLogging)
            {
                Log.Message(string.Format("[Armory] forgot missing SS sidearm {0} for {1}",
                    entry.Label, pawn.LabelShort));
            }
            return true;
        }

        private static bool RepairSidearmMemory(PawnAnalysis analysis, int now,
            ArmorySettings settings)
        {
            if (settings == null || !SimpleSidearmsAdapter.CanRememberSidearm ||
                analysis.DrawnSidearm)
            {
                return false;
            }

            if (RememberCarriedSidearm(analysis, analysis.BestCarriedSidearmOne, now))
            {
                return true;
            }
            return analysis.BestCarriedSidearmTwo != null &&
                   analysis.IsCarriedSidearmTwoUseful(settings.upgradeThreshold) &&
                   RememberCarriedSidearm(analysis, analysis.BestCarriedSidearmTwo, now);
        }

        private static bool RememberCarriedSidearm(PawnAnalysis analysis,
            ThingWithComps weapon, int now)
        {
            Pawn pawn = analysis.Pawn;
            if (pawn == null || pawn.inventory == null ||
                pawn.inventory.innerContainer == null || weapon == null ||
                weapon.def == null ||
                weapon.holdingOwner != pawn.inventory.innerContainer ||
                !pawn.inventory.innerContainer.Contains(weapon) ||
                Eligibility.IsWorkTool(weapon.def) ||
                PickUpAndHaulAdapter.IsHauled(pawn, weapon) ||
                SimpleSidearmsAdapter.IsRemembered(pawn, weapon))
            {
                return false;
            }
            if (!SimpleSidearmsAdapter.RememberSidearm(pawn, weapon))
            {
                return false;
            }
            lastSidearm[pawn.thingIDNumber] = now;
            ArmoryGameComponent.Record(now, pawn, weapon, DecisionKind.RememberSidearm,
                "Carried sidearm was missing from SS memory");
            return true;
        }

        private static bool TryDropNonWeaponSidearm(Pawn pawn, ThingWithComps weapon, int now)
        {
            if (pawn == null || weapon == null || pawn.inventory == null ||
                pawn.inventory.innerContainer == null ||
                !pawn.inventory.innerContainer.Contains(weapon) ||
                PickUpAndHaulAdapter.CargoStateUnknown(pawn))
            {
                return false;
            }
            if (PickUpAndHaulAdapter.IsHauled(pawn, weapon))
            {
                return false;
            }
            if (!SimpleSidearmsAdapter.CanForgetSidearmMemory)
            {
                return false;
            }

            long key = FailedDropKey(pawn, weapon);
            int until;
            if (failedDropUntil.TryGetValue(key, out until) && until > now)
            {
                return false;
            }
            if (pawn.IsQuestLodger())
            {
                failedDropUntil[key] = now + FailedDropMemoryTicks;
                ArmoryGameComponent.Record(now, pawn, weapon, DecisionKind.DropFailed,
                    "Quest lodger items cannot be dropped");
                return false;
            }

            Thing dropped;
            if (!pawn.inventory.innerContainer.TryDrop(weapon, pawn.Position, pawn.Map,
                    ThingPlaceMode.Near, out dropped))
            {
                failedDropUntil[key] = now + FailedDropMemoryTicks;
                ArmoryGameComponent.Record(now, pawn, weapon, DecisionKind.DropFailed,
                    "Could not drop non-weapon sidearm");
                return false;
            }

            bool forgotten = SimpleSidearmsAdapter.ForgetRememberedSidearm(pawn, weapon) &&
                             !SimpleSidearmsAdapter.IsRemembered(pawn, weapon);
            lastSidearm[pawn.thingIDNumber] = now;
            claims.Remove(weapon.thingIDNumber);
            ArmoryGameComponent.Record(now, pawn, weapon,
                forgotten ? DecisionKind.DropExtraSidearm : DecisionKind.DropFailed,
                forgotten
                    ? "Non-weapon sidearm"
                    : "Dropped, but removing its SS memory failed");
            return true;
        }

        // ---- Simple Sidearms hand alignment --------------------------------------------

        /// <summary>
        /// Makes Armory's chosen hand also Simple Sidearms' default ranged / preferred melee
        /// weapon, and remembers it through SS's own API. This keeps the white default dots
        /// and SS's automatic hand restoration on the same weapon Armory displays.
        /// </summary>
        private static void TryAlignSimpleSidearmsHand(PawnAnalysis analysis, int now,
            ThingWithComps hand)
        {
            Pawn pawn = analysis.Pawn;
            if (!SimpleSidearmsAdapter.CanAlignHand || pawn == null || pawn.Drafted ||
                hand == null || hand.def == null || !analysis.IsHandType(hand.def) ||
                Eligibility.IsWorkTool(hand.def) || !Eligibility.CanUseCarriedWeapon(pawn, hand))
            {
                return;
            }
            bool changed;
            bool addedToMemory;
            if (SimpleSidearmsAdapter.TryAlignHand(pawn, hand, analysis.RoleIsRanged == true,
                    out changed, out addedToMemory) && changed)
            {
                ArmoryGameComponent.Record(now, pawn, hand, DecisionKind.AlignSimpleSidearms,
                    addedToMemory ? "Remembered and set as SS primary" : "Set as SS primary preference");
            }
        }
    }
}
