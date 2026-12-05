using System;
using System.Collections.Generic;
using Armory.Compatibility;
using RimWorld;
using UnityEngine;
using Verse;

namespace Armory
{
    /// <summary>Caches the current map's analysis and rebuilds it on a timer.</summary>
    public class ArmoryMapComponent : MapComponent
    {
        private ArmorySnapshot snapshot;
        private ArmorySnapshotBuilder.SnapshotBuildJob snapshotJob;
        private ArmorySnapshotBuilder.UpgradeBuildJob demandJob;
        private ArmorySnapshotBuilder.ReadinessBuildJob readinessJob;
        private ReadinessReport lastReadiness;
        private bool startupDiagnosticDone;
        private float lastSnapshotRealtime = -1000f;

        private const float MinSnapshotRealtimeSeconds = 1f;
        private const float BuildStepBudgetSeconds = 0.002f;

        public ArmoryMapComponent(Map map) : base(map)
        {
        }

        /// <summary>True while a new combat snapshot is being assembled over frames.</summary>
        public bool SnapshotUpdating
        {
            get { return snapshotJob != null; }
        }

        /// <summary>True while the current snapshot's demand is being assembled.</summary>
        public bool UpgradesUpdating
        {
            get
            {
                return demandJob != null && ReferenceEquals(demandJob.Snapshot, snapshot);
            }
        }

        public override void MapComponentUpdate()
        {
            StepSnapshotBuild();
            StepUpgradeBuild();
            StepReadinessBuild();
        }

        public override void MapComponentTick()
        {
            if (!startupDiagnosticDone)
            {
                startupDiagnosticDone = true;
                if (ArmoryMod.Settings != null &&
                    (ArmoryMod.Settings.debugLogging || ArmoryMod.Settings.diagnosticLogging))
                {
                    LogSnapshot(GetSnapshot(true), "map load");
                }
            }

            ArmorySettings settings = ArmoryMod.Settings;
            if (settings == null || !settings.autoEquipEnabled || !ArmoryMod.AutomationActive)
            {
                return;
            }
            int interval = settings.plannerIntervalTicks < 60 ? 60 : settings.plannerIntervalTicks;
            if (Find.TickManager.TicksGame % interval != 0)
            {
                return;
            }
            ArmoryPlanner.Run(map);
        }

        /// <summary>
        /// The current published snapshot without starting a refresh (except the first,
        /// synchronous build). The planner uses this so that requesting a refresh can
        /// never make it skip its own pass.
        /// </summary>
        public ArmorySnapshot PeekSnapshot()
        {
            if (snapshot == null)
            {
                BuildSnapshotSynchronous(Time.realtimeSinceStartup);
            }
            return snapshot;
        }

        public ArmorySnapshot GetSnapshot(bool force = false)
        {
            int now = Find.TickManager.TicksGame;
            int interval = ArmoryMod.Settings == null ? 120 : ArmoryMod.Settings.scanIntervalTicks;
            float realNow = Time.realtimeSinceStartup;
            float minRealtime = Mathf.Max(MinSnapshotRealtimeSeconds, interval / 60f);

            if (snapshot == null)
            {
                // First access (map load, a fresh game, or after Invalidate) is synchronous.
                // Later rebuilds are amortized by MapComponentUpdate.
                BuildSnapshotSynchronous(realNow);
                return snapshot;
            }

            if (snapshotJob != null)
            {
                return snapshot;
            }

            bool tickDue = now - snapshot.BuiltTick >= interval;
            bool realDue = realNow - lastSnapshotRealtime >= minRealtime;
            if (force || (tickDue && realDue))
            {
                lastSnapshotRealtime = realNow;
                CancelUpgradeBuild();
                try
                {
                    snapshotJob = new ArmorySnapshotBuilder.SnapshotBuildJob(map);
                }
                catch (Exception exception)
                {
                    snapshotJob = null;
                    Log.Error("[Armory] Failed to start snapshot build: " + exception);
                }
            }

            return snapshot;
        }

        /// <summary>
        /// Rebuilds immediately. Used for the first snapshot and by the debug actions,
        /// which need fresh data in the same call rather than an amortized rebuild.
        /// </summary>
        public ArmorySnapshot RebuildSnapshotNow()
        {
            snapshotJob = null;
            BuildSnapshotSynchronous(Time.realtimeSinceStartup);
            return snapshot;
        }

        private void BuildSnapshotSynchronous(float realNow)
        {
            int now = Find.TickManager.TicksGame;
            lastSnapshotRealtime = realNow;
            try
            {
                snapshot = ArmorySnapshotBuilder.Build(map);
            }
            catch (Exception exception)
            {
                Log.Error("[Armory] Failed to build snapshot: " + exception);
                if (snapshot == null)
                {
                    snapshot = new ArmorySnapshot
                    {
                        Map = map,
                        BuiltTick = now,
                        StartedTick = now,
                        BuiltRealtime = realNow
                    };
                }
            }
            CancelUpgradeBuild();
        }

        private void StepSnapshotBuild()
        {
            if (snapshotJob == null)
            {
                return;
            }
            try
            {
                if (!snapshotJob.Step(BuildStepBudgetSeconds))
                {
                    return;
                }
                ArmorySnapshot previous = snapshot;
                snapshot = snapshotJob.Snapshot;
                if (previous != null && previous.Upgrades.Count > 0 &&
                    snapshot.Upgrades.Count == 0 && !snapshot.UpgradesBuilt)
                {
                    // Keep showing the previous complete demand while the new demand is
                    // assembled. Without this the Upgrades rows vanish for the few frames
                    // between snapshot publication and demand completion.
                    snapshot.Upgrades.AddRange(previous.Upgrades);
                }
                snapshotJob = null;
                lastSnapshotRealtime = Time.realtimeSinceStartup;
                CancelUpgradeBuild();
            }
            catch (Exception exception)
            {
                snapshotJob = null;
                // Do not retry every frame; keep the previous good snapshot and wait for
                // the normal refresh interval.
                lastSnapshotRealtime = Time.realtimeSinceStartup;
                Log.Error("[Armory] Failed to build snapshot incrementally: " + exception);
            }
        }

        /// <summary>
        /// Starts the Upgrades build on first use. It is deliberately separate
        /// from the combat snapshot: it is expensive, only the Upgrades tab reads it, and
        /// the planner does not need it.
        /// </summary>
        public void EnsureUpgrades(ArmorySnapshot snapshot)
        {
            if (snapshot == null || snapshot.UpgradesBuilt || snapshotJob != null ||
                !ReferenceEquals(snapshot, this.snapshot))
            {
                return;
            }
            if (demandJob != null)
            {
                if (ReferenceEquals(demandJob.Snapshot, snapshot))
                {
                    return;
                }
                demandJob = null;
            }
            try
            {
                demandJob = new ArmorySnapshotBuilder.UpgradeBuildJob(snapshot);
            }
            catch (Exception exception)
            {
                snapshot.Upgrades.Clear();
                snapshot.UpgradesBuilt = true;
                Log.Error("[Armory] Failed to start demand build: " + exception);
            }
        }

        private void StepUpgradeBuild()
        {
            if (demandJob == null)
            {
                return;
            }
            if (!ReferenceEquals(demandJob.Snapshot, snapshot))
            {
                demandJob = null;
                return;
            }
            try
            {
                if (demandJob.Step(BuildStepBudgetSeconds))
                {
                    demandJob = null;
                }
            }
            catch (Exception exception)
            {
                ArmorySnapshot failed = demandJob.Snapshot;
                demandJob = null;
                if (failed != null)
                {
                    failed.Upgrades.Clear();
                    failed.UpgradesBuilt = true;
                }
                Log.Error("[Armory] Failed to build upgrade demand incrementally: " + exception);
            }
        }

        private void CancelUpgradeBuild()
        {
            demandJob = null;
            readinessJob = null;
        }

        /// <summary>
        /// The newest complete readiness report, possibly from an older snapshot. The tab
        /// keeps showing it while the next one is built, so the cards do not flicker.
        /// </summary>
        public ReadinessReport LastReadiness
        {
            get { return lastReadiness; }
        }

        /// <summary>True while the current snapshot's readiness is being assembled.</summary>
        public bool ReadinessUpdating
        {
            get
            {
                return readinessJob != null && ReferenceEquals(readinessJob.Snapshot, snapshot);
            }
        }

        /// <summary>
        /// Starts the Readiness build on first use. Like the Upgrades list it scores every
        /// craftable weapon for every colonist, so only the Readiness tab asks for it.
        /// </summary>
        public void EnsureReadiness(ArmorySnapshot snapshot)
        {
            if (snapshot == null || snapshot.Readiness != null || snapshotJob != null ||
                !ReferenceEquals(snapshot, this.snapshot))
            {
                return;
            }
            if (readinessJob != null && ReferenceEquals(readinessJob.Snapshot, snapshot))
            {
                return;
            }
            readinessJob = new ArmorySnapshotBuilder.ReadinessBuildJob(snapshot);
        }

        private void StepReadinessBuild()
        {
            if (readinessJob == null)
            {
                return;
            }
            if (!ReferenceEquals(readinessJob.Snapshot, snapshot))
            {
                readinessJob = null;
                return;
            }
            try
            {
                if (readinessJob.Step(BuildStepBudgetSeconds))
                {
                    lastReadiness = readinessJob.Snapshot.Readiness;
                    readinessJob = null;
                }
            }
            catch (Exception exception)
            {
                ArmorySnapshot failed = readinessJob.Snapshot;
                readinessJob = null;
                if (failed != null)
                {
                    failed.Readiness = new ReadinessReport();
                }
                Log.Error("[Armory] Failed to build readiness: " + exception);
            }
        }

        public void Invalidate()
        {
            snapshot = null;
            snapshotJob = null;
            demandJob = null;
            readinessJob = null;
            lastReadiness = null;
            lastSnapshotRealtime = -1000f;
        }

        public static void LogSnapshot(ArmorySnapshot snapshot, string source)
        {
            if (snapshot == null)
            {
                return;
            }
            if (!snapshot.UpgradesBuilt)
            {
                try
                {
                    ArmorySnapshotBuilder.BuildUpgrades(snapshot);
                }
                catch (Exception exception)
                {
                    snapshot.Upgrades.Clear();
                    snapshot.UpgradesBuilt = true;
                    Log.Error("[Armory] Failed to build demand for the snapshot log: " +
                              exception);
                }
            }
            SnapshotLog(string.Format(
                "[Armory] {0} (world {1}): {2} colonists, {3} loose weapons, {4} demand rows at tick {5}",
                source, ArmoryDiagnostics.CurrentWorldName, snapshot.Pawns.Count,
                snapshot.Weapons.Count, snapshot.Upgrades.Count, snapshot.BuiltTick));
            SnapshotLog("[Armory]   Simple Sidearms integration: " +
                        (SimpleSidearmsAdapter.Active ? "active" : "inactive") +
                        ", respect setting: " +
                        (SimpleSidearmsAdapter.RespectEnabled ? "on" : "off"));
            for (int i = 0; i < snapshot.Pawns.Count && i < 30; i++)
            {
                PawnAnalysis pawn = snapshot.Pawns[i];
                Candidate top = pawn.TopOverall;
                Candidate ready = pawn.TopReady;
                SnapshotLog(string.Format(
                    "[Armory]   {0}: role {1}; combat {2} ({3}, prefers {4}); current {5}; logical hand {6}; best hand {7} ({8:0}) [{9}]; ready {10}; hand ranked {11}, incompatible {12}; hold {13}; next {15}; hand locked {14}",
                    pawn.Pawn.LabelShort,
                    pawn.HasRole
                        ? ((pawn.RoleIsRanged.Value ? "ranged" : "melee") + " (" + pawn.RoleSource + ")")
                        : "none",
                    pawn.RoleIsRanged == true ? CombatScoring.Label(pawn.CombatRole) : "n/a",
                    pawn.RoleOverridden ? "override" : "auto",
                    pawn.RoleIsRanged == true ? pawn.PreferredRange + "t" : "n/a",
                    pawn.Current == null ? "unarmed" : pawn.Current.LabelCap,
                    pawn.LogicalHand == null ? "none" : pawn.LogicalHand.LabelCap,
                    top == null ? "none" : top.Weapon.Label,
                    top == null ? 0f : top.Score,
                    top == null ? "n/a" : top.Ready ? "ready" : top.Blocker,
                    ready == null ? "none" : ready.Weapon.Label,
                    pawn.Ranked.Count,
                    pawn.Incompatible.Count,
                    pawn.Plan == null || pawn.Plan.Hold == null ? "none" : pawn.Plan.Hold.Text,
                    pawn.HandLocked ? "yes" : "no",
                    pawn.Plan == null || pawn.Plan.Next == null ? "none" : pawn.Plan.Next.Describe()));
                for (int j = 0; j < pawn.Ranked.Count && j < 4; j++)
                {
                    Candidate candidate = pawn.Ranked[j];
                    SnapshotLog(string.Format("[Armory]     hand {0}: score {1:0}, {2}",
                        candidate.Weapon.Label,
                        candidate.Score,
                        candidate.Ready ? "ready" : candidate.Blocker));
                }
                if (pawn.SidearmState != null)
                {
                    SnapshotLog("[Armory]     SS: " + pawn.SidearmState.Summary() +
                                "; carried weapons: " + pawn.SidearmText);
                }
                if (pawn.SidearmState != null)
                {
                    SnapshotLog(string.Format(
                        "[Armory]     Sidearm 1 ({0}): carried {1}; score {2:0}; candidates {3}",
                        pawn.RoleIsRanged.Value ? "melee" : "ranged",
                        pawn.BestCarriedSidearmOne == null ? "none" : pawn.BestCarriedSidearmOne.LabelCap,
                        pawn.BestCarriedSidearmOneScore,
                        pawn.SidearmCandidates.Count));
                    for (int j = 0; j < pawn.SidearmCandidates.Count && j < 3; j++)
                    {
                        SidearmCandidate sidearm = pawn.SidearmCandidates[j];
                        SnapshotLog(string.Format("[Armory]       Sidearm 1 {0}: score {1:0}, {2}{3}",
                            sidearm.Weapon.Label,
                            sidearm.SlotScore,
                            sidearm.Ready ? "ready" : sidearm.Blocker,
                            sidearm.UpgradeAfterDrop ? " [drop-first]" : string.Empty));
                    }

                    SnapshotLog(string.Format(
                        "[Armory]     Sidearm 2 (ranged): carried {0}; coverage {1:0.0}; gain {2:0}%; band {3}; candidates {4}; held {5}; sidearm remembered {6}; hand remembered {7}",
                        pawn.BestCarriedSidearmTwo == null
                            ? "none"
                            : pawn.BestCarriedSidearmTwo.LabelCap,
                        pawn.CarriedSidearmTwoCoverage,
                        pawn.CarriedSidearmTwoGain * 100f,
                        pawn.CarriedSidearmTwoBand.HasValue
                            ? pawn.CarriedSidearmTwoBand.Value.ToString()
                            : "none",
                        pawn.SidearmTwoCandidates.Count,
                        pawn.DrawnSidearm ? pawn.DrawnSidearmName : "no",
                        pawn.CurrentSidearmRemembered ? "yes" : "no",
                        pawn.PlannedHandRemembered ? "yes" : "no"));
                    for (int j = 0; j < pawn.SidearmTwoCandidates.Count && j < 3; j++)
                    {
                        SidearmCandidate sidearm = pawn.SidearmTwoCandidates[j];
                        SnapshotLog(string.Format(
                            "[Armory]       Sidearm 2 {0}: coverage {1:0.0}, gain {2:0}%, {3}{4}",
                            sidearm.Weapon.Label,
                            sidearm.SlotScore,
                            sidearm.ComplementGain * 100f,
                            sidearm.Ready ? "ready" : sidearm.Blocker,
                            sidearm.UpgradeAfterDrop ? " [drop-first]" : string.Empty));
                    }
                }
            }

            List<WeaponSource> catalog = WeaponCatalog.All;
            int obtainable = 0;
            for (int i = 0; i < catalog.Count; i++)
            {
                if (catalog[i].Obtainable)
                {
                    obtainable++;
                }
            }
            SnapshotLog(string.Format(
                "[Armory]   weapon catalog: {0} defs, {1} obtainable (craft/buy/research)",
                catalog.Count, obtainable));
            for (int i = 0; i < snapshot.Upgrades.Count && i < 10; i++)
            {
                UpgradeRow row = snapshot.Upgrades[i];
                string gain = row.NewCount == row.Wants.Count
                    ? "new"
                    : row.AverageGain.ToString("0%");
                SnapshotLog(string.Format(
                    "[Armory]   demand {0}: {1} | score {2:0} | power {3:0} | range {4:0.0} | wanted {5} (best {6}) | owned {7} ({8} forbidden) | needed {9} | gain {10} | {11} | {12} | can craft {13} | bench {14}",
                    i + 1,
                    row.Label,
                    row.TotalScore,
                    row.Power,
                    row.Range,
                    row.Uses,
                    row.BestCount,
                    row.Owned,
                    row.Forbidden,
                    row.Need,
                    gain,
                    row.Section,
                    row.Section == UpgradeSection.Owned
                        ? "owned"
                        : row.Section == UpgradeSection.Research
                            ? (row.MissingResearch ?? "locked")
                            : row.CraftableNow
                                ? "craft " + row.BenchLabel
                                : "buy",
                    row.CanCraft ? "yes" : "no",
                    row.BenchLabel ?? "-"));
            }
        }

        /// <summary>
        /// The snapshot always goes to the persistent Armory log; Player.log only gets it
        /// with "Also write the verbose snapshot to Player.log" on. RimWorld 1.7 adds a
        /// stack trace to every Player.log line, so this matters there.
        /// </summary>
        private static void SnapshotLog(string message)
        {
            if (ArmoryMod.Settings != null && ArmoryMod.Settings.debugLogging)
            {
                Log.Message(message);
            }
            ArmoryDiagnostics.Write("Snapshot", message);
        }
    }
}





