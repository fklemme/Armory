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
    /// Parts: .Execute (one plan step to a job), .Upkeep (observation, reclaiming and
    /// Simple Sidearms memory upkeep).
    /// </summary>
    public static partial class ArmoryPlanner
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
                    IsStaleForPawn(pawn, snapshot) ||
                    PlanBuilder.HoldReason(map, analysis, settings, now) != null)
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
