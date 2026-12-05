using System.Collections.Generic;
using Armory.Compatibility;
using RimWorld;
using Verse;
using Verse.AI;

namespace Armory
{
    /// <summary>
    /// Carrying out one plan step: equip the hand, add a sidearm, drop-first upgrades, and
    /// the live checks right before a job is queued.
    /// </summary>
    public static partial class ArmoryPlanner
    {
        private static void ExecutePawn(PawnAnalysis analysis, ArmorySettings settings, int now)
        {
            Pawn pawn = analysis.Pawn;
            bool handCooldown = now - LastSwap(pawn, now) < settings.swapCooldownTicks;
            bool sidearmCooldown = now - LastSidearm(pawn, now) < settings.swapCooldownTicks;

            // Keep Simple Sidearms' default ranged / preferred melee weapon on the Armory
            // hand, so SS's own switching and the gizmo's default dots agree with Armory.
            if (!handCooldown && settings.respectSimpleSidearms && analysis.SidearmState != null)
            {
                TryAlignSimpleSidearmsHand(analysis, now,
                    analysis.HandLocked ? analysis.Current : analysis.LogicalHand);
            }

            // Simple Sidearms memory upkeep. One mutation per pass; the next snapshot verifies it.
            if (!sidearmCooldown && settings.manageSidearms && analysis.HasRole &&
                analysis.SidearmState != null && !analysis.DrawnSidearm &&
                SimpleSidearmsAdapter.CanCheckSidearms &&
                (CleanStaleSidearms(analysis, now) || ForgetPhantomSidearms(analysis, now) ||
                 RepairSidearmMemory(analysis, now, settings)))
            {
                return;
            }

            List<PlanStep> steps = analysis.Plan.Steps;
            for (int i = 0; i < steps.Count; i++)
            {
                PlanStep step = steps[i];
                if (step.IsHandStep ? handCooldown : sidearmCooldown)
                {
                    continue;
                }
                // A step that acts on the spot waits until the colonist can be interrupted;
                // queued pickups behind it may still go ahead.
                if (step.NeedsColonistNow && InterruptBlock(pawn) != null)
                {
                    continue;
                }
                // Executed or refused by a live check: either way the next snapshot replans.
                Execute(analysis, step, settings, now);
                return;
            }
        }

        private static bool Execute(PawnAnalysis analysis, PlanStep step, ArmorySettings settings,
            int now)
        {
            Pawn pawn = analysis.Pawn;
            switch (step.Action)
            {
                case PlanAction.RestoreHand:
                    return ExecuteRestoreHand(pawn, step, now);
                case PlanAction.EquipHand:
                    return ExecuteEquipHand(pawn, step, settings, now);
                case PlanAction.DropSidearm:
                    return TryDropSidearmThing(pawn, step.Drop, now, step.Kind, step.Detail);
                case PlanAction.AddSidearm:
                    return ExecuteAddSidearm(pawn, step, now);
                case PlanAction.UpgradeSidearm:
                    // With a free SS slot the new weapon is simply added; the old one becomes
                    // an extra and is dropped on a later pass, so the slot is never empty.
                    return step.DropFirst
                        ? ExecuteDropFirstUpgrade(pawn, step, now)
                        : ExecuteAddSidearm(pawn, step, now);
                default:
                    return false;
            }
        }

        private static bool ExecuteRestoreHand(Pawn pawn, PlanStep step, int now)
        {
            ThingWithComps hand = step.Target;
            if (pawn.Drafted || hand == null || hand.Destroyed ||
                !SimpleSidearmsAdapter.EquipFromInventory(pawn, hand))
            {
                return false;
            }
            lastSwap[pawn.thingIDNumber] = now;
            Issued(pawn, hand, now);
            ArmoryGameComponent.Record(now, pawn, hand, step.Kind, step.Detail);
            DebugLog("restored {0} as {1}'s primary", hand, pawn);
            return true;
        }

        private static bool ExecuteEquipHand(Pawn pawn, PlanStep step, ArmorySettings settings, int now)
        {
            ThingWithComps weapon = step.Target;
            Reason reason;
            bool hard;
            if (weapon == null || !weapon.Spawned || weapon.Map != pawn.Map ||
                ClaimantOf(weapon, pawn, now) != null ||
                !Eligibility.Check(pawn, weapon, true, out reason, out hard))
            {
                return false;
            }
            Job job = JobMaker.MakeJob(JobDefOf.Equip, weapon);
            if (!pawn.jobs.TryTakeOrderedJob(job, JobTag.Misc, true))
            {
                DebugLog("{1} rejected an Equip job for {0}", weapon, pawn);
                return false;
            }
            lastSwap[pawn.thingIDNumber] = now;
            Issued(pawn, weapon, now);
            ClaimFor(weapon, pawn, now);
            ArmoryGameComponent.Record(now, pawn, weapon, step.Kind, step.Detail);
            DebugLog("queued {0} for {1}", weapon, pawn);
            ForgetSupersededMemory(pawn, weapon, now);
            return true;
        }

        private static bool ExecuteAddSidearm(Pawn pawn, PlanStep step, int now)
        {
            JobDef jobDef = GetEquipSecondaryJobDef();
            ThingWithComps weapon = step.Target;
            if (jobDef == null || PlanBuilder.CanQueueSidearm(pawn, weapon, now, null) != null)
            {
                return false;
            }
            Job job = JobMaker.MakeJob(jobDef, weapon);
            if (!pawn.jobs.TryTakeOrderedJob(job, JobTag.Misc, true))
            {
                DebugLog("{1} rejected an EquipSecondary job for {0}", weapon, pawn);
                return false;
            }
            lastSidearm[pawn.thingIDNumber] = now;
            ClaimFor(weapon, pawn, now);
            ArmoryGameComponent.Record(now, pawn, weapon, step.Kind, step.Detail);
            DebugLog("queued sidearm {0} for {1}", weapon, pawn);
            ForgetSupersededMemory(pawn, weapon, now);
            return true;
        }

        /// <summary>
        /// Simple Sidearms has no free slot, so the old sidearm must go first. To avoid a
        /// long empty slot, this only happens when the colonist can start the pickup right
        /// away; the pickup interrupts the current casual job instead of waiting in the queue.
        /// </summary>
        private static bool ExecuteDropFirstUpgrade(Pawn pawn, PlanStep step, int now)
        {
            JobDef jobDef = GetEquipSecondaryJobDef();
            ThingWithComps weapon = step.Target;
            ThingWithComps current = step.Drop;
            long key = FailedDropKey(pawn, weapon);
            int until;
            if (jobDef == null || current == null || !CanInterruptNow(pawn) ||
                failedDropUntil.TryGetValue(key, out until) && until > now ||
                PlanBuilder.CanReplaceWithSidearm(pawn, weapon, now, null) != null)
            {
                return false;
            }
            if (!TryDropSidearmThing(pawn, current, now, DecisionKind.DropForUpgrade,
                    "Replaced by " + weapon.LabelCap.StripTags()))
            {
                failedDropUntil[key] = now + FailedDropMemoryTicks;
                return false;
            }

            Reason postReason;
            bool postHard;
            if (!Eligibility.CheckSidearmRules(pawn, weapon, out postReason, out postHard))
            {
                failedDropUntil[key] = now + FailedDropMemoryTicks;
                QueuePickup(pawn, current, jobDef, now);
                ArmoryGameComponent.Record(now, pawn, weapon, DecisionKind.SkipUpgrade,
                    "Simple Sidearms refused it after the drop: " + postReason);
                return true;
            }

            Job job = JobMaker.MakeJob(jobDef, weapon);
            if (!pawn.jobs.TryTakeOrderedJob(job, JobTag.Misc, false))
            {
                failedDropUntil[key] = now + FailedDropMemoryTicks;
                if (QueuePickup(pawn, current, jobDef, now))
                {
                    ArmoryGameComponent.Record(now, pawn, current, DecisionKind.RestoreSidearm,
                        "Upgrade job could not be started");
                }
                return true;
            }
            lastSidearm[pawn.thingIDNumber] = now;
            ClaimFor(weapon, pawn, now);
            ArmoryGameComponent.Record(now, pawn, weapon, step.Kind, step.Detail);
            return true;
        }

        /// <summary>
        /// Why Armory may not interrupt the colonist right now, or null when it may: asleep,
        /// in bed, on a player-ordered job, or on a job the game marks as not casually
        /// interruptible.
        /// </summary>
        public static Reason InterruptBlock(Pawn pawn)
        {
            Job current = pawn == null || pawn.jobs == null ? null : pawn.CurJob;
            if (current == null)
            {
                return null;
            }
            if (pawn.jobs.curDriver != null && pawn.jobs.curDriver.asleep)
            {
                return new Reason(ReasonCode.PawnBusy, "Asleep");
            }
            if (pawn.InBed() || current.def == JobDefOf.LayDown)
            {
                return new Reason(ReasonCode.PawnBusy, "Resting");
            }
            if (current.playerForced)
            {
                return new Reason(ReasonCode.PawnBusy, "On an ordered job");
            }
            if (current.def != null && !current.def.casualInterruptible)
            {
                return new Reason(ReasonCode.PawnBusy, string.IsNullOrEmpty(current.def.label)
                    ? "Busy with a job that cannot be interrupted"
                    : "Busy: " + current.def.label);
            }
            return null;
        }

        private static bool CanInterruptNow(Pawn pawn)
        {
            return InterruptBlock(pawn) == null;
        }

        private static bool QueuePickup(Pawn pawn, ThingWithComps weapon, JobDef jobDef, int now)
        {
            if (weapon == null || weapon.Destroyed || !weapon.Spawned)
            {
                return false;
            }
            if (!pawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(jobDef, weapon), JobTag.Misc, true))
            {
                Log.Warning("[Armory] " + pawn.LabelShort + " could not pick up " + weapon.LabelCap +
                            " again after a failed upgrade");
                return false;
            }
            lastSidearm[pawn.thingIDNumber] = now;
            ClaimFor(weapon, pawn, now);
            return true;
        }

        /// <summary>
        /// After Armory filled a slot with a different weapon, SS may still remember a lost
        /// weapon of the same kind and would fetch it later, creating an extra. Forget it,
        /// unless its item is still available on the map (then SS or Armory can still use it).
        /// </summary>
        private static void ForgetSupersededMemory(Pawn pawn, ThingWithComps added, int now)
        {
            if (!SimpleSidearmsAdapter.CanForgetSidearmMemory || added == null || added.def == null)
            {
                return;
            }
            List<SimpleSidearmsAdapter.MissingMemory> missing =
                SimpleSidearmsAdapter.GetMissingRememberedWeapons(pawn);
            for (int i = 0; i < missing.Count; i++)
            {
                SimpleSidearmsAdapter.MissingMemory entry = missing[i];
                if (entry.Def.IsMeleeWeapon != added.def.IsMeleeWeapon ||
                    entry.Def == added.def && entry.Stuff == added.Stuff ||
                    PlanBuilder.IsAvailableOnMap(pawn, entry.Def, entry.Stuff))
                {
                    continue;
                }
                if (SimpleSidearmsAdapter.ForgetRememberedPair(pawn, entry.Def, entry.Stuff))
                {
                    ArmoryGameComponent.Record(now, pawn, entry.Label,
                        DecisionKind.ForgetSidearmMemory,
                        "Replaced by " + added.LabelCap.StripTags() + "; the old one is gone");
                }
                return;
            }
        }

        // ---- drops ----------------------------------------------------------------------

        private static bool TryDropSidearmThing(Pawn pawn, ThingWithComps weapon, int now,
            DecisionKind kind, string reason)
        {
            if (weapon == null || pawn == null || pawn.inventory == null ||
                pawn.inventory.innerContainer == null ||
                !pawn.inventory.innerContainer.Contains(weapon) ||
                PickUpAndHaulAdapter.CargoStateUnknown(pawn) ||
                PickUpAndHaulAdapter.IsHauled(pawn, weapon) ||
                !Eligibility.IsDroppableSidearm(weapon))
            {
                return false;
            }
            long key = FailedDropKey(pawn, weapon);
            int until;
            if (failedDropUntil.TryGetValue(key, out until) && until > now)
            {
                return false;
            }
            if (pawn.IsQuestLodger() || !SimpleSidearmsAdapter.CanDropSidearms)
            {
                failedDropUntil[key] = now + FailedDropMemoryTicks;
                ArmoryGameComponent.Record(now, pawn, weapon, DecisionKind.DropFailed,
                    pawn.IsQuestLodger()
                        ? "Quest lodger weapons cannot be dropped"
                        : "Simple Sidearms drop unavailable");
                return false;
            }

            SimpleSidearmsAdapter.DropSidearm(pawn, weapon, true, true);
            if (pawn.inventory.innerContainer.Contains(weapon))
            {
                failedDropUntil[key] = now + FailedDropMemoryTicks;
                ArmoryGameComponent.Record(now, pawn, weapon, DecisionKind.DropFailed,
                    "Simple Sidearms did not drop it");
                return false;
            }

            // Reconcile the actual post-state: a reflected void API can drop the item
            // and then throw during its memory notification.
            lastSidearm[pawn.thingIDNumber] = now;
            claims.Remove(weapon.thingIDNumber);
            ArmoryGameComponent.Record(now, pawn, weapon, kind, reason);
            return true;
        }
    }
}
