using System.Collections.Generic;
using System.Diagnostics;
using Armory.Compatibility;
using RimWorld;
using UnityEngine;
using Verse;

namespace Armory
{
    /// <summary>
    /// The Readiness tab: how well each colonist's slots are filled compared with the best
    /// normal-quality weapon the colony can craft now and at best, plus the squad's
    /// firepower by distance and its roles.
    /// </summary>
    public static partial class ArmorySnapshotBuilder
    {
        /// <summary>
        /// Incremental readiness build. Runs only while the Readiness tab asks for it and
        /// publishes into the snapshot when every colonist has been scored.
        /// </summary>
        public sealed class ReadinessBuildJob
        {
            private readonly List<WeaponVariant> nowVariants = new List<WeaponVariant>();
            private readonly List<WeaponVariant> allVariants = new List<WeaponVariant>();
            private readonly HashSet<WeaponVariant> craftableNow = new HashSet<WeaponVariant>();
            private readonly ReadinessReport report = new ReadinessReport();
            private float threshold;
            private int minimumAge;
            private bool prepared;
            private bool complete;
            private int pawnIndex;

            public ArmorySnapshot Snapshot { get; private set; }

            public ReadinessBuildJob(ArmorySnapshot snapshot)
            {
                Snapshot = snapshot;
                complete = snapshot == null;
            }

            /// <summary>Advances the build. Returns true once the report is published.</summary>
            public bool Step(float budgetSeconds)
            {
                if (complete)
                {
                    return true;
                }
                Stopwatch watch = Stopwatch.StartNew();
                if (!prepared)
                {
                    Prepare();
                    prepared = true;
                    if (watch.Elapsed.TotalSeconds >= budgetSeconds)
                    {
                        return false;
                    }
                }

                while (pawnIndex < Snapshot.Pawns.Count)
                {
                    if (watch.Elapsed.TotalSeconds >= budgetSeconds)
                    {
                        return false;
                    }
                    AddPawn(Snapshot.Pawns[pawnIndex++]);
                }

                for (int i = 0; i < report.Firepower.Count; i++)
                {
                    float[] dps = report.Firepower[i].Dps;
                    for (int d = 0; d < dps.Length; d++)
                    {
                        report.SquadDps[d] += dps[d];
                    }
                }
                Snapshot.Readiness = report;
                complete = true;
                return true;
            }

            private void Prepare()
            {
                ArmorySettings settings = ArmoryMod.Settings;
                threshold = settings == null ? 0.1f : settings.upgradeThreshold;
                minimumAge = settings == null ? 0 : settings.minimumAge;
                Map map = Snapshot.Map;
                WeaponCatalog.RefreshAvailability(map);

                // Craft routes only: what the colony can make now, and what research would
                // let it make. Trader-only and owned-only weapons (persona, quest rewards)
                // are luck, not a baseline; owning one simply scores above 100%.
                List<WeaponSource> universe = WeaponCatalog.All;
                for (int i = 0; i < universe.Count; i++)
                {
                    WeaponSource source = universe[i];
                    if (source == null || source.Def == null || source.Probe == null ||
                        source.ProbePower <= 0f ||
                        (!source.AvailableNow && source.MissingResearch == null))
                    {
                        continue;
                    }

                    List<WeaponVariant> variants = WeaponVariants.For(source, map, null);
                    for (int j = 0; j < variants.Count; j++)
                    {
                        WeaponVariant variant = variants[j];
                        if (variant == null || variant.Probe == null || variant.Power <= 0f)
                        {
                            continue;
                        }
                        allVariants.Add(variant);
                        // "Now" needs the recipe and a material the colony has in stock.
                        if (source.AvailableNow && InStock(variant))
                        {
                            nowVariants.Add(variant);
                            craftableNow.Add(variant);
                        }
                    }
                }
            }

            private bool InStock(WeaponVariant variant)
            {
                Map map = Snapshot.Map;
                return variant.Stuff == null || map == null ||
                       map.resourceCounter.GetCount(variant.Stuff) > 0;
            }

            private void AddPawn(PawnAnalysis pawn)
            {
                if (pawn == null || pawn.Pawn == null || pawn.Pawn.Dead)
                {
                    return;
                }

                PawnReadiness entry = new PawnReadiness { Analysis = pawn };
                report.Pawns.Add(entry);
                entry.RoleText = pawn.RoleIsRanged == true
                    ? CombatScoring.Label(pawn.CombatRole) + " · ranged"
                    : "Melee";

                if (!pawn.Available)
                {
                    entry.NotArmed = pawn.UnavailableReason;
                    return;
                }
                entry.NotArmed = NotArmedReason(pawn.Pawn);
                if (entry.NotArmed != null)
                {
                    return;
                }

                int role = pawn.RoleIsRanged == true
                    ? Mathf.Clamp((int)pawn.CombatRole - 1, 0, 3)
                    : ReadinessReport.RoleMelee;
                report.RoleCounts[role]++;
                report.RoleNames[role].Add(pawn.Pawn.LabelShort);

                PawnFitContext context = PawnFitContext.Create(pawn.Pawn);
                AddFirepower(pawn, context);

                SlotReadiness primary = entry.Primary;
                primary.Shown = true;
                primary.Weapon = pawn.HandBaselineWeapon;
                primary.Current = pawn.HandBaselineScore;
                FillBest(primary, pawn, context, true);

                ArmorySettings settings = ArmoryMod.Settings;
                bool sidearms = SimpleSidearmsAdapter.Active && pawn.HasRole &&
                                pawn.SidearmState != null &&
                                (settings == null || settings.manageSidearms);
                if (!sidearms)
                {
                    return;
                }
                report.AnySidearms = true;

                SlotReadiness backup = entry.Backup;
                backup.Shown = true;
                backup.Weapon = pawn.BestCarriedSidearmOne;
                backup.Current = pawn.BestCarriedSidearmOne == null
                    ? 0f
                    : pawn.BestCarriedSidearmOneScore;
                FillBest(backup, pawn, context, false);
                if (backup.Weapon == null && pawn.Plan != null &&
                    pawn.Plan.Sidearm1.Blocked != null)
                {
                    backup.Blocked = "No usable backup: " +
                                     pawn.Plan.Sidearm1.Blocked.Text.UncapitalizeFirst();
                }

                FillSituational(entry.Situational, pawn, context);
            }

            private string NotArmedReason(Pawn pawn)
            {
                if (minimumAge > 0 &&
                    (pawn.ageTracker == null || pawn.ageTracker.AgeBiologicalYears < minimumAge))
                {
                    return "Below the minimum age";
                }
                if (pawn.WorkTagIsDisabled(WorkTags.Violent))
                {
                    return "Incapable of violence";
                }
                if (pawn.health == null ||
                    !pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation))
                {
                    return "Cannot manipulate";
                }
                return null;
            }

            /// <summary>Best craft-now and best overall variant for the primary or backup slot.</summary>
            private void FillBest(SlotReadiness slot, PawnAnalysis pawn, PawnFitContext context,
                bool primary)
            {
                for (int i = 0; i < allVariants.Count; i++)
                {
                    WeaponVariant variant = allVariants[i];
                    if (!FitsSlot(pawn, variant, primary))
                    {
                        continue;
                    }
                    float score = CombatScoring.Compute(context, variant.Probe);
                    if (score <= 0f)
                    {
                        continue;
                    }
                    if (score > slot.Ceiling)
                    {
                        slot.Ceiling = score;
                        slot.CeilingLabel = variant.Label;
                        slot.CeilingResearch = variant.Source.MissingResearch == null
                            ? null
                            : variant.Source.MissingResearch.LabelCap.ToString();
                        slot.CeilingMissingStuff = InStock(variant) ? null : variant.Stuff.label;
                    }
                    if (craftableNow.Contains(variant) && score > slot.Now)
                    {
                        slot.Now = score;
                        slot.NowLabel = variant.Label;
                    }
                }
            }

            private static bool FitsSlot(PawnAnalysis pawn, WeaponVariant variant, bool primary)
            {
                ThingDef def = variant.Def;
                if (Eligibility.IsWorkTool(def) ||
                    (primary ? !pawn.IsHandType(def) : !pawn.IsSidearmOneType(def)) ||
                    Eligibility.IsUnbondedPersona(variant.Probe))
                {
                    return false;
                }
                string reason;
                if (!EquipmentUtility.CanEquip(variant.Probe, pawn.Pawn, out reason, true))
                {
                    return false;
                }
                if (primary)
                {
                    return true;
                }
                Reason ssReason;
                return IsUsableAsSidearmOne(variant.Probe) &&
                       SimpleSidearmsAdapter.CanUseSidearm(pawn.Pawn, variant.Probe, out ssReason) &&
                       SimpleSidearmsAdapter.IsValidSidearmForPawn(pawn.Pawn, variant.Probe,
                           out ssReason);
            }

            /// <summary>
            /// The situational sidearm is scored by range coverage, as in the planner: how
            /// much a ranged weapon closes the weak bands of the primary and backup.
            /// </summary>
            private void FillSituational(SlotReadiness slot, PawnAnalysis pawn,
                PawnFitContext context)
            {
                slot.Shown = true;
                slot.Weapon = pawn.BestCarriedSidearmTwo;
                if (pawn.BestCarriedSidearmOne == null && pawn.BestCarriedSidearmTwo == null)
                {
                    slot.Note = "waits for the backup";
                    return;
                }

                SidearmCoverageModel coverage = new SidearmCoverageModel();
                coverage.AddBaseline(context, pawn.RangedHand);
                coverage.AddBaseline(context, pawn.BestCarriedSidearmOne);
                SidearmCandidate carried = null;
                if (pawn.BestCarriedSidearmTwo != null)
                {
                    carried = new SidearmCandidate { Slot = WeaponSlot.Sidearm2 };
                    coverage.AddCandidate(context, carried, pawn.BestCarriedSidearmTwo);
                }

                Dictionary<SidearmCandidate, WeaponVariant> candidates =
                    new Dictionary<SidearmCandidate, WeaponVariant>();
                for (int i = 0; i < allVariants.Count; i++)
                {
                    WeaponVariant variant = allVariants[i];
                    if (!FitsSituational(pawn, variant))
                    {
                        continue;
                    }
                    SidearmCandidate candidate = new SidearmCandidate { Slot = WeaponSlot.Sidearm2 };
                    coverage.AddCandidate(context, candidate, variant.Probe);
                    candidates[candidate] = variant;
                }
                coverage.Finish();

                if (carried != null && IsUsefulSidearmTwo(carried, threshold))
                {
                    slot.Current = carried.SlotScore;
                }
                foreach (KeyValuePair<SidearmCandidate, WeaponVariant> pair in candidates)
                {
                    SidearmCandidate candidate = pair.Key;
                    if (!IsUsefulSidearmTwo(candidate, threshold))
                    {
                        continue;
                    }
                    WeaponVariant variant = pair.Value;
                    if (candidate.SlotScore > slot.Ceiling)
                    {
                        slot.Ceiling = candidate.SlotScore;
                        slot.CeilingLabel = variant.Label;
                        slot.CeilingResearch = variant.Source.MissingResearch == null
                            ? null
                            : variant.Source.MissingResearch.LabelCap.ToString();
                        slot.CeilingMissingStuff = InStock(variant) ? null : variant.Stuff.label;
                    }
                    if (craftableNow.Contains(variant) && candidate.SlotScore > slot.Now)
                    {
                        slot.Now = candidate.SlotScore;
                        slot.NowLabel = variant.Label;
                    }
                }

                if (pawn.BestCarriedSidearmTwo == null && pawn.Plan != null &&
                    pawn.Plan.Sidearm2.Blocked != null)
                {
                    slot.Blocked = "Blocked: " + pawn.Plan.Sidearm2.Blocked.Text.UncapitalizeFirst();
                }
                else if (slot.Current <= 0f && slot.Ceiling <= 0f)
                {
                    slot.Note = "not needed";
                }
            }

            private static bool FitsSituational(PawnAnalysis pawn, WeaponVariant variant)
            {
                ThingDef def = variant.Def;
                if (!def.IsRangedWeapon || def.destroyOnDrop ||
                    variant.Probe.GetComp<CompBladelinkWeapon>() != null ||
                    Eligibility.IsUnbondedPersona(variant.Probe) ||
                    !IsUsableAsSidearmOne(variant.Probe))
                {
                    return false;
                }
                Reason reason;
                return SimpleSidearmsAdapter.CanUseSidearm(pawn.Pawn, variant.Probe, out reason) &&
                       SimpleSidearmsAdapter.IsValidSidearmForPawn(pawn.Pawn, variant.Probe,
                           out reason);
            }

            /// <summary>
            /// Hit-chance-weighted DPS at each distance, using the best ranged weapon the
            /// colonist carries for that distance. No pawn-fit or armour factors: this is
            /// raw expected damage, so the squad sum means something.
            /// </summary>
            private void AddFirepower(PawnAnalysis pawn, PawnFitContext context)
            {
                FirepowerProfile profile = new FirepowerProfile { Name = pawn.Pawn.LabelShort };
                bool any = AddWeaponFirepower(profile, context, pawn.LogicalHand);
                for (int i = 0; i < pawn.Sidearms.Count; i++)
                {
                    any |= AddWeaponFirepower(profile, context, pawn.Sidearms[i]);
                }
                if (any)
                {
                    report.Firepower.Add(profile);
                }
            }

            private static bool AddWeaponFirepower(FirepowerProfile profile,
                PawnFitContext context, ThingWithComps weapon)
            {
                if (weapon == null || weapon.def == null || !weapon.def.IsRangedWeapon)
                {
                    return false;
                }
                WeaponPower.RangedMetrics metrics;
                if (!WeaponPower.TryGetRangedMetrics(weapon, out metrics) ||
                    metrics.Range < CombatScoring.MinDistance)
                {
                    return false;
                }
                float rawDps = metrics.RawDps(context.Aim);
                bool any = false;
                for (int d = CombatScoring.MinDistance; d <= CombatScoring.MaxDistance; d++)
                {
                    if (d > metrics.Range || d < metrics.MinRange)
                    {
                        continue;
                    }
                    float dps = rawDps * metrics.Verb.GetHitChanceFactor(weapon, d) *
                                context.AimAt(d);
                    if (dps > profile.Dps[d])
                    {
                        profile.Dps[d] = dps;
                        profile.Weapon[d] = weapon;
                        any = true;
                    }
                }
                return any;
            }
        }
    }
}
