using System.Collections.Generic;
using Armory.Compatibility;
using RimWorld;
using Verse;
using Verse.AI;

namespace Armory
{
    /// <summary>
    /// Executes the colonists' <see cref="PawnPlan"/>s: at most one step per colonist per
    /// pass, each re-validated against the live game first. Also owns the state the plans
    /// depend on (claims, cooldowns, manual pauses, failed drops), observes weapon changes
    /// to tell manual changes from Simple Sidearms' own swaps, reclaims weapons a downed
    /// colonist dropped, and keeps Simple Sidearms' memory consistent with the loadout.
    /// Deliberately conservative: never steals, never bonds a persona weapon, and only
    /// unforbids weapons a colonist itself dropped when downed.
    /// </summary>
    public static class ArmoryPlanner
    {
        private const int FailedDropMemoryTicks = 60000;
        /// <summary>A claim outlives its job by this long, covering the moment before the job starts.</summary>
        private const int ClaimTicks = 900;
        /// <summary>Weapons held this recently count as the colonist's own (not a manual change).</summary>
        private const int RecentlyHeldTicks = 60000;
        private const int ReclaimWindowTicks = 60000;
        // Remembered-but-missing SS entries must stay missing this long before Armory
        // forgets them (one in-game hour), so SS's own short retrievals can finish.
        private const int PhantomGraceTicks = 2500;
        private const int PhantomWatchGapTicks = 12000;

        private sealed class Claim
        {
            public Pawn Pawn;
            public int ExpiresTick;
        }

        /// <summary>What a colonist held at the previous pass.</summary>
        private sealed class Observation
        {
            public int Primary;
            public List<ThingWithComps> Held = new List<ThingWithComps>();
            public readonly Dictionary<int, int> RecentlyHeld = new Dictionary<int, int>();
            public bool Downed;
            public List<ThingWithComps> LostWhenDowned;
            public int LostTick;
        }

        private struct PhantomWatch
        {
            public int First;
            public int Last;
        }

        private static readonly Dictionary<int, Claim> claims = new Dictionary<int, Claim>();
        private static readonly Dictionary<int, int> lastSwap = new Dictionary<int, int>();
        private static readonly Dictionary<int, int> lastSidearm = new Dictionary<int, int>();
        private static readonly Dictionary<int, int> lastIssuedWeapon = new Dictionary<int, int>();
        private static readonly Dictionary<int, int> lastIssuedTick = new Dictionary<int, int>();
        private static readonly Dictionary<int, int> manualUntil = new Dictionary<int, int>();
        private static readonly Dictionary<long, int> failedDropUntil = new Dictionary<long, int>();
        private static readonly Dictionary<int, Observation> observations =
            new Dictionary<int, Observation>();
        private static readonly Dictionary<int, PhantomWatch> phantomWatch =
            new Dictionary<int, PhantomWatch>();
        private static int lastPruneTick = -1;
        private static JobDef equipSecondaryDef;
        private static bool equipSecondaryResolved;

        public static void Reset()
        {
            claims.Clear();
            lastSwap.Clear();
            lastSidearm.Clear();
            lastIssuedWeapon.Clear();
            lastIssuedTick.Clear();
            manualUntil.Clear();
            failedDropUntil.Clear();
            observations.Clear();
            phantomWatch.Clear();
            lastPruneTick = -1;
            equipSecondaryDef = null;
            equipSecondaryResolved = false;
        }

        public static void Run(Map map)
        {
            ArmorySettings settings = ArmoryMod.Settings;
            if (settings == null || !ArmoryMod.AutomationActive || map == null)
            {
                return;
            }
            ArmoryMapComponent component = map.GetComponent<ArmoryMapComponent>();
            if (component == null)
            {
                return;
            }
            // Execute the published snapshot's plans. A refresh is requested after the
            // pass; requesting it first would make every due pass skip itself. A pawn
            // Armory acted on after this snapshot started is skipped until a snapshot
            // that observed the result is published.
            ArmorySnapshot snapshot = component.PeekSnapshot();
            if (snapshot == null)
            {
                return;
            }
            try
            {
                RunWithSnapshot(map, snapshot, settings);
            }
            finally
            {
                component.GetSnapshot(false);
            }
        }

        private static void RunWithSnapshot(Map map, ArmorySnapshot snapshot, ArmorySettings settings)
        {
            int now = Find.TickManager.TicksGame;
            Prune(now);

            List<Pawn> colonists = map.mapPawns.FreeColonistsSpawned;
            for (int i = 0; i < colonists.Count; i++)
            {
                Observe(colonists[i], settings, now);
                TryReclaimDroppedWeapons(colonists[i], settings, now);
            }

            List<PawnAnalysis> order = PlanBuilder.PlanningOrder(snapshot.Pawns);
            for (int i = 0; i < order.Count; i++)
            {
                PawnAnalysis analysis = order[i];
                Pawn pawn = analysis.Pawn;
                // A plan built while the colonist was on hold, or before its weapons changed
                // (a pickup finished, SS swapped), describes a world that no longer exists.
                if (analysis.Plan == null || analysis.Plan.Hold != null || LoadoutChanged(analysis) ||
                    GetHardBlock(pawn, map, settings) != null ||
                    IsStaleForPawn(pawn, snapshot))
                {
                    continue;
                }
                if (settings.respectSimpleSidearms && analysis.SidearmState != null &&
                    analysis.SidearmState.AutomationVeto)
                {
                    // Simple Sidearms forced weapon/unarmed: that is the player's decision.
                    continue;
                }
                if (settings.respectManualEquip && IsManualPauseActive(pawn, now))
                {
                    continue;
                }
                ExecutePawn(analysis, settings, now);
            }
        }

        /// <summary>
        /// True when this snapshot was started before Armory's latest action for the
        /// pawn, so its plan may not reflect that drop/equip/memory change.
        /// </summary>
        private static bool IsStaleForPawn(Pawn pawn, ArmorySnapshot snapshot)
        {
            int last = -999999;
            int tick;
            if (lastSwap.TryGetValue(pawn.thingIDNumber, out tick) && tick > last)
            {
                last = tick;
            }
            if (lastSidearm.TryGetValue(pawn.thingIDNumber, out tick) && tick > last)
            {
                last = tick;
            }
            return last >= snapshot.StartedTick;
        }

        /// <summary>
        /// True when the colonist's combat weapons (equipped and carried, without hauling
        /// cargo and tools) differ from what the snapshot saw.
        /// </summary>
        private static bool LoadoutChanged(PawnAnalysis analysis)
        {
            Pawn pawn = analysis.Pawn;
            if (pawn == null || pawn.equipment == null)
            {
                return true;
            }
            int live = 0;
            if (IsLoadoutWeapon(pawn.equipment.Primary))
            {
                if (!analysis.CarriedWeapons.Contains(pawn.equipment.Primary))
                {
                    return true;
                }
                live++;
            }
            if (pawn.inventory != null && pawn.inventory.innerContainer != null)
            {
                HashSet<Thing> hauled = PickUpAndHaulAdapter.GetHauledItems(pawn);
                for (int i = 0; i < pawn.inventory.innerContainer.Count; i++)
                {
                    ThingWithComps thing = pawn.inventory.innerContainer[i] as ThingWithComps;
                    if (!IsLoadoutWeapon(thing) || hauled != null && hauled.Contains(thing))
                    {
                        continue;
                    }
                    if (!analysis.CarriedWeapons.Contains(thing))
                    {
                        return true;
                    }
                    live++;
                }
            }
            return live != analysis.CarriedWeapons.Count;
        }

        private static bool IsLoadoutWeapon(ThingWithComps weapon)
        {
            return weapon != null && weapon.def != null && WeaponFilter.IsWeaponDef(weapon.def) &&
                   !Eligibility.IsWorkTool(weapon.def) &&
                   (weapon.def.IsRangedWeapon || weapon.def.IsMeleeWeapon);
        }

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
            DebugLog("restored {0} as {1}'s hand", hand, pawn);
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
            if (!TryDropSidearmThing(pawn, current, now, DecisionKind.DropBackup,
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
                    ArmoryGameComponent.Record(now, pawn, current, DecisionKind.RestoreBackup,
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
        /// True when an ordered job may replace the current one now: not asleep, not in bed,
        /// not a player-forced job and not a job the game marks as not casually interruptible.
        /// </summary>
        private static bool CanInterruptNow(Pawn pawn)
        {
            Job current = pawn.CurJob;
            if (current == null)
            {
                return true;
            }
            if (pawn.jobs.curDriver != null && pawn.jobs.curDriver.asleep)
            {
                return false;
            }
            return !current.playerForced && current.def.casualInterruptible && !pawn.InBed();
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

            if (RememberCarriedSidearm(analysis, analysis.BestCarriedBackup, now))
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
                    addedToMemory ? "Remembered and set as SS hand" : "Set as SS hand preference");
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


        /// <summary>
        /// True while Simple Sidearms still has time to retrieve a remembered weapon the
        /// colonist lost: from the first pass that saw the missing entry until the phantom
        /// grace has passed (then Armory forgets it and takes over the slot).
        /// </summary>
        public static bool IsRetrievalGraceActive(Pawn pawn, int now)
        {
            PhantomWatch watch;
            if (pawn == null || !phantomWatch.TryGetValue(pawn.thingIDNumber, out watch) ||
                now < watch.First || now - watch.Last > PhantomWatchGapTicks)
            {
                return true;
            }
            return now - watch.First < PhantomGraceTicks;
        }
        /// <summary>Read-only query for a recent failed drop-first replacement.</summary>
        public static bool IsUpgradeSuppressed(Pawn pawn, ThingWithComps weapon)
        {
            return IsDropSuppressed(pawn, weapon);
        }

        /// <summary>True while a failed drop/replacement involving this weapon is backed off.</summary>
        public static bool IsDropSuppressed(Pawn pawn, ThingWithComps weapon)
        {
            if (pawn == null || weapon == null || Find.TickManager == null)
            {
                return false;
            }
            int until;
            return failedDropUntil.TryGetValue(FailedDropKey(pawn, weapon), out until) &&
                   until > Find.TickManager.TicksGame;
        }

        private static long FailedDropKey(Pawn pawn, ThingWithComps weapon)
        {
            return ((long)pawn.thingIDNumber << 32) ^ (uint)weapon.thingIDNumber;
        }

        // ---- claims ---------------------------------------------------------------------

        private static void ClaimFor(ThingWithComps weapon, Pawn pawn, int now)
        {
            claims[weapon.thingIDNumber] = new Claim { Pawn = pawn, ExpiresTick = now + ClaimTicks };
        }

        private static void Issued(Pawn pawn, ThingWithComps weapon, int now)
        {
            lastIssuedWeapon[pawn.thingIDNumber] = weapon.thingIDNumber;
            lastIssuedTick[pawn.thingIDNumber] = now;
        }

        /// <summary>
        /// The colonist another weapon pickup of Armory's is reserved for, or null. A claim
        /// lasts as long as its pickup job is current or queued, plus a short grace period.
        /// </summary>
        public static string ClaimantOf(ThingWithComps weapon, Pawn pawn, int now)
        {
            Claim claim;
            if (weapon == null || !claims.TryGetValue(weapon.thingIDNumber, out claim) ||
                claim.Pawn == pawn || !IsClaimActive(claim, weapon.thingIDNumber, now))
            {
                return null;
            }
            return claim.Pawn.LabelShort;
        }

        private static bool IsClaimActive(Claim claim, int thingId, int now)
        {
            return claim.Pawn != null && !claim.Pawn.Destroyed &&
                   (claim.ExpiresTick > now || HasJobTargeting(claim.Pawn, thingId));
        }

        private static bool HasJobTargeting(Pawn pawn, int thingId)
        {
            if (pawn.jobs == null)
            {
                return false;
            }
            if (JobTargets(pawn.jobs.curJob, thingId))
            {
                return true;
            }
            if (pawn.jobs.jobQueue != null)
            {
                for (int i = 0; i < pawn.jobs.jobQueue.Count; i++)
                {
                    QueuedJob queued = pawn.jobs.jobQueue[i];
                    if (queued != null && JobTargets(queued.job, thingId))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool JobTargets(Job job, int thingId)
        {
            return job != null && job.targetA.Thing != null && job.targetA.Thing.thingIDNumber == thingId;
        }

        private static bool HasCurrentOrQueuedJob(Pawn pawn, JobDef def)
        {
            if (pawn == null || pawn.jobs == null || def == null)
            {
                return false;
            }
            if (pawn.jobs.curJob != null && pawn.jobs.curJob.def == def)
            {
                return true;
            }
            if (pawn.jobs.jobQueue != null)
            {
                for (int i = 0; i < pawn.jobs.jobQueue.Count; i++)
                {
                    QueuedJob queued = pawn.jobs.jobQueue[i];
                    if (queued != null && queued.job != null && queued.job.def == def)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static JobDef GetEquipSecondaryJobDef()
        {
            if (!equipSecondaryResolved)
            {
                equipSecondaryResolved = true;
                equipSecondaryDef = DefDatabase<JobDef>.GetNamedSilentFail("EquipSecondary");
            }
            return equipSecondaryDef;
        }

        // ---- gates ----------------------------------------------------------------------

        /// <summary>
        /// Gates that prevent any automation for this colonist right now, with a readable
        /// reason. Cooldowns and manual pauses are separate (see <see cref="GetManualPause"/>).
        /// </summary>
        public static Reason GetHardBlock(Pawn pawn, Map map, ArmorySettings settings)
        {
            if (settings == null)
            {
                return Unavailable("Settings not loaded");
            }
            if (pawn == null || !pawn.Spawned || pawn.Map != map)
            {
                return Unavailable("Not on the map");
            }
            if (!pawn.IsColonist || pawn.IsSlave || pawn.IsPrisoner)
            {
                return Unavailable("Not a free colonist");
            }
            if (pawn.Dead)
            {
                return Unavailable("Dead");
            }
            if (pawn.Downed)
            {
                return Unavailable("Downed");
            }
            if (pawn.InMentalState)
            {
                return Unavailable("In a mental state");
            }
            if (pawn.ageTracker == null || pawn.ageTracker.AgeBiologicalYears < settings.minimumAge)
            {
                return Unavailable("Under the minimum age");
            }
            if (pawn.WorkTagIsDisabled(WorkTags.Violent))
            {
                return Unavailable("Incapable of violence");
            }
            if (pawn.health == null || !pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation))
            {
                return Unavailable("Cannot manipulate");
            }
            if (pawn.Drafted)
            {
                return new Reason(ReasonCode.Drafted, "Drafted");
            }
            if (pawn.jobs == null || pawn.equipment == null)
            {
                return Unavailable("No job or equipment tracker");
            }
            if (HasCurrentOrQueuedJob(pawn, JobDefOf.Equip))
            {
                return new Reason(ReasonCode.PawnBusy, "Equipping a weapon");
            }
            if (SimpleSidearmsAdapter.IsSidearmJobRunning(pawn))
            {
                return new Reason(ReasonCode.PawnBusy, "Picking up a sidearm");
            }
            return null;
        }

        private static Reason Unavailable(string text)
        {
            return new Reason(ReasonCode.PawnUnavailable, text);
        }

        /// <summary>The manual-change pause, or null when none is active.</summary>
        public static Reason GetManualPause(Pawn pawn, ArmorySettings settings, int now)
        {
            int until;
            if (pawn == null || settings == null || !settings.respectManualEquip ||
                !manualUntil.TryGetValue(pawn.thingIDNumber, out until) || now >= until)
            {
                return null;
            }
            return new Reason(ReasonCode.ManualPause, string.Format(
                "Paused after a manual weapon change ({0:0.#} h left)", (until - now) / 2500f));
        }

        /// <summary>Short live note for the UI: hard block, manual pause or swap cooldown.</summary>
        public static string GetAutomationNote(Pawn pawn, Map map, ArmorySettings settings,
            int now, out bool hard)
        {
            hard = false;
            Reason block = GetHardBlock(pawn, map, settings);
            if (block != null)
            {
                hard = true;
                return block.Text;
            }
            Reason pause = GetManualPause(pawn, settings, now);
            if (pause != null)
            {
                return pause.Text;
            }
            int elapsed = now - LastSwap(pawn, now);
            if (elapsed < settings.swapCooldownTicks)
            {
                return string.Format("Cooldown ({0:0.#} h left)",
                    (settings.swapCooldownTicks - elapsed) / 2500f);
            }
            return null;
        }

        private static bool IsManualPauseActive(Pawn pawn, int now)
        {
            int until;
            return pawn != null && manualUntil.TryGetValue(pawn.thingIDNumber, out until) && now < until;
        }

        private static int LastSwap(Pawn pawn, int now)
        {
            int tick;
            return lastSwap.TryGetValue(pawn.thingIDNumber, out tick) && tick <= now ? tick : -999999;
        }

        private static int LastSidearm(Pawn pawn, int now)
        {
            int tick;
            return lastSidearm.TryGetValue(pawn.thingIDNumber, out tick) && tick <= now ? tick : -999999;
        }

        private static void DebugLog(string format, ThingWithComps weapon, Pawn pawn)
        {
            if (ArmoryMod.Settings != null && ArmoryMod.Settings.debugLogging)
            {
                Log.Message("[Armory] " + string.Format(format,
                    weapon == null ? "?" : weapon.LabelCap.StripTags(),
                    pawn == null ? "?" : pawn.LabelShort));
            }
        }

        private static void Prune(int now)
        {
            if (lastPruneTick >= 0 && now - lastPruneTick < 2000)
            {
                return;
            }
            lastPruneTick = now;

            List<int> remove = new List<int>();
            foreach (KeyValuePair<int, Claim> pair in claims)
            {
                if (!IsClaimActive(pair.Value, pair.Key, now))
                {
                    remove.Add(pair.Key);
                }
            }
            RemoveAll(claims, remove);

            PruneTicks(lastSwap, now, 30000);
            PruneTicks(lastSidearm, now, 30000);
            PruneTicks(lastIssuedTick, now, 30000);
            foreach (int pawnId in new List<int>(lastIssuedWeapon.Keys))
            {
                if (!lastIssuedTick.ContainsKey(pawnId))
                {
                    lastIssuedWeapon.Remove(pawnId);
                }
            }

            remove.Clear();
            foreach (KeyValuePair<int, int> pair in manualUntil)
            {
                if (pair.Value <= now || now < pair.Value - 100000)
                {
                    remove.Add(pair.Key);
                }
            }
            RemoveAll(manualUntil, remove);

            List<long> removeLong = new List<long>();
            foreach (KeyValuePair<long, int> pair in failedDropUntil)
            {
                if (pair.Value <= now || now < pair.Value - 100000)
                {
                    removeLong.Add(pair.Key);
                }
            }
            for (int i = 0; i < removeLong.Count; i++)
            {
                failedDropUntil.Remove(removeLong[i]);
            }

            remove.Clear();
            foreach (KeyValuePair<int, PhantomWatch> pair in phantomWatch)
            {
                if (now < pair.Value.Last || now - pair.Value.Last > 30000)
                {
                    remove.Add(pair.Key);
                }
            }
            RemoveAll(phantomWatch, remove);

            foreach (Observation observation in observations.Values)
            {
                List<int> stale = new List<int>();
                foreach (KeyValuePair<int, int> pair in observation.RecentlyHeld)
                {
                    if (now - pair.Value > RecentlyHeldTicks || now < pair.Value)
                    {
                        stale.Add(pair.Key);
                    }
                }
                RemoveAll(observation.RecentlyHeld, stale);
            }
        }

        private static void PruneTicks(Dictionary<int, int> ticks, int now, int maxAge)
        {
            List<int> remove = new List<int>();
            foreach (KeyValuePair<int, int> pair in ticks)
            {
                if (now < pair.Value || now - pair.Value > maxAge)
                {
                    remove.Add(pair.Key);
                }
            }
            RemoveAll(ticks, remove);
        }

        private static void RemoveAll<T>(Dictionary<int, T> dictionary, List<int> keys)
        {
            for (int i = 0; i < keys.Count; i++)
            {
                dictionary.Remove(keys[i]);
            }
        }
    }
}
