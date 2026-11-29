using System;
using System.Collections.Generic;
using Armory.Compatibility;
using RimWorld;
using UnityEngine;
using Verse;

namespace Armory
{
    /// <summary>
    /// The Upgrades list: the ideal loadout of every colonist over all obtainable weapon
    /// variants, compared with the copies the colony owns.
    /// </summary>
    public static partial class ArmorySnapshotBuilder
    {
        /// <summary>
        /// Upgrades are an ideal loadout, not a snapshot of the floor: every colonist picks
        /// their best hand and sidearm weapons from all obtainable defs (craftable, buyable,
        /// or already owned), then the owned copies of that def are subtracted. That turns
        /// the tab into a build/buy/research plan instead of a leftover-stock report.
        /// </summary>
        public static void BuildUpgrades(ArmorySnapshot snapshot)
        {
            if (snapshot == null)
            {
                return;
            }
            UpgradeBuildJob job = new UpgradeBuildJob(snapshot);
            while (!job.Step(float.MaxValue))
            {
            }
        }

        /// <summary>
        /// Who counts toward the colony's ideal loadout. Transient states (drafted, downed,
        /// asleep, mid-job) do not remove a colonist; permanent inability does.
        /// </summary>
        private static bool IsUpgradeEligible(PawnAnalysis analysis, int minimumAge)
        {
            if (analysis == null || !analysis.Available || analysis.Pawn == null ||
                analysis.Pawn.Dead)
            {
                return false;
            }

            Pawn pawn = analysis.Pawn;
            if (minimumAge > 0 &&
                (pawn.ageTracker == null || pawn.ageTracker.AgeBiologicalYears < minimumAge))
            {
                return false;
            }
            if (pawn.WorkTagIsDisabled(WorkTags.Violent))
            {
                return false;
            }
            if (pawn.health == null ||
                !pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation))
            {
                return false;
            }
            return pawn.jobs != null;
        }

        /// <summary>
        /// Adds every obtainable weapon that is an upgrade for this pawn and slot. The
        /// rows are independent options, so one colonist can appear in several of them.
        /// Research options must also beat the best craft-now option by the threshold;
        /// otherwise they would only advertise something worse than what is buildable.
        /// </summary>
        private static void AddSlotWants(Dictionary<WeaponVariantKey, UpgradeRow> rows,
            PawnAnalysis pawn, PawnFitContext context, List<WeaponVariant> craftSources,
            List<WeaponVariant> researchSources, bool hand, float baseline, float threshold,
            string currentLabel, Dictionary<WeaponVariantKey, int> plannedCounts, float variety,
            HashSet<WeaponVariantKey> assignedVariants)
        {
            float required = baseline * (1f + threshold);
            float bestCraft = 0f;
            float bestResearch = 0f;
            float[] craftScores = new float[craftSources.Count];
            float[] researchScores = new float[researchSources.Count];

            // Score each variant once. The old flow scored the whole craft and research
            // lists twice to find the maximum and then emit the rows; the candidates are
            // distinct variants and the planned-count soft cap is per variant, so the
            // first-pass scores are safe to reuse.
            for (int i = 0; i < craftSources.Count; i++)
            {
                float score;
                if (TryScoreCandidate(pawn, context, craftSources[i], hand, required,
                        plannedCounts, variety, assignedVariants, out score))
                {
                    craftScores[i] = score;
                    if (score > bestCraft)
                    {
                        bestCraft = score;
                    }
                }
            }

            float researchRequired = bestCraft > 0f ? bestCraft * (1f + threshold) : required;
            for (int i = 0; i < researchSources.Count; i++)
            {
                float score;
                if (TryScoreCandidate(pawn, context, researchSources[i], hand, researchRequired,
                        plannedCounts, variety, assignedVariants, out score))
                {
                    researchScores[i] = score;
                    if (score > bestResearch)
                    {
                        bestResearch = score;
                    }
                }
            }

            for (int i = 0; i < craftSources.Count; i++)
            {
                float score = craftScores[i];
                if (score <= 0f)
                {
                    continue;
                }
                bool isTop = bestCraft > 0f && score >= bestCraft - 0.001f;
                AddWant(rows, pawn, craftSources[i], score,
                    hand ? WeaponSlot.Hand : WeaponSlot.Sidearm1, baseline, currentLabel, isTop,
                    plannedCounts, assignedVariants);
            }

            for (int i = 0; i < researchSources.Count; i++)
            {
                float score = researchScores[i];
                if (score <= 0f)
                {
                    continue;
                }
                bool isTop = bestResearch > 0f && score >= bestResearch - 0.001f;
                AddWant(rows, pawn, researchSources[i], score,
                    hand ? WeaponSlot.Hand : WeaponSlot.Sidearm1, baseline, currentLabel,
                    isTop, plannedCounts, assignedVariants);
            }
        }

        /// <summary>
        /// Adds demand for the optional ranged complement. Uses the same coverage model
        /// as the planner: only improvements in weak Hand + Sidearm 1 bands count.
        /// </summary>
        private static void AddSidearmTwoWants(Dictionary<WeaponVariantKey, UpgradeRow> rows,
            PawnAnalysis pawn, PawnFitContext context, List<WeaponVariant> craftSources,
            List<WeaponVariant> researchSources, float threshold, string currentLabel,
            Dictionary<WeaponVariantKey, int> plannedCounts,
            HashSet<WeaponVariantKey> assignedVariants)
        {
            SidearmCoverageModel coverage = new SidearmCoverageModel();
            coverage.AddBaseline(context, pawn.RangedHand);
            coverage.AddBaseline(context, pawn.BestCarriedSidearmOne);
            SidearmCandidate carried = null;
            if (pawn.BestCarriedSidearmTwo != null)
            {
                carried = new SidearmCandidate { Slot = WeaponSlot.Sidearm2 };
                coverage.AddCandidate(context, carried, pawn.BestCarriedSidearmTwo);
            }

            Dictionary<WeaponVariantKey, SidearmCandidate> candidates =
                new Dictionary<WeaponVariantKey, SidearmCandidate>();
            Dictionary<WeaponVariantKey, bool> craftKeys =
                new Dictionary<WeaponVariantKey, bool>();

            for (int pass = 0; pass < 2; pass++)
            {
                List<WeaponVariant> source = pass == 0 ? craftSources : researchSources;
                for (int i = 0; i < source.Count; i++)
                {
                    WeaponVariant variant = source[i];
                    if (assignedVariants != null && assignedVariants.Contains(variant.Key))
                    {
                        continue;
                    }
                    if (!IsSidearmTwoVariant(pawn, variant))
                    {
                        continue;
                    }

                    SidearmCandidate candidate = new SidearmCandidate
                    {
                        Slot = WeaponSlot.Sidearm2
                    };
                    coverage.AddCandidate(context, candidate, variant.Probe);
                    candidates[variant.Key] = candidate;
                    craftKeys[variant.Key] = pass == 0;
                }
            }

            if (candidates.Count == 0)
            {
                return;
            }
            coverage.Finish();

            float bestCraft = 0f;
            float bestResearch = 0f;
            foreach (KeyValuePair<WeaponVariantKey, SidearmCandidate> pair in candidates)
            {
                SidearmCandidate candidate = pair.Value;
                if (!IsSidearmTwoUpgradeCandidate(candidate, carried, threshold))
                {
                    continue;
                }
                bool craft;
                craftKeys.TryGetValue(pair.Key, out craft);
                if (craft)
                {
                    if (candidate.SlotScore > bestCraft)
                    {
                        bestCraft = candidate.SlotScore;
                    }
                }
                else if (candidate.SlotScore > bestResearch)
                {
                    bestResearch = candidate.SlotScore;
                }
            }

            float researchRequired = bestCraft > 0f
                ? bestCraft * (1f + threshold)
                : 0f;
            for (int pass = 0; pass < 2; pass++)
            {
                List<WeaponVariant> source = pass == 0 ? craftSources : researchSources;
                float best = pass == 0 ? bestCraft : bestResearch;
                for (int i = 0; i < source.Count; i++)
                {
                    WeaponVariant variant = source[i];
                    SidearmCandidate candidate;
                    if (!candidates.TryGetValue(variant.Key, out candidate) ||
                        !IsSidearmTwoUpgradeCandidate(candidate, carried, threshold))
                    {
                        continue;
                    }
                    if (pass == 1 && researchRequired > 0f &&
                        candidate.SlotScore <= researchRequired)
                    {
                        continue;
                    }

                    RangeBand band = candidate.ComplementBand ?? RangeBand.Close;
                    float score = SidearmCoverageModel.BandAverage(
                        candidate.CoverageProfile, band);
                    float baseline = carried == null
                        ? coverage.BaselineBandAverage(band)
                        : SidearmCoverageModel.BandAverage(carried.CoverageProfile, band);
                    if (carried == null && baseline > 0.01f &&
                        score <= baseline * (1f + threshold))
                    {
                        continue;
                    }

                    float gain = carried == null
                        ? 0f
                        : candidate.SlotScore / Mathf.Max(carried.SlotScore, 0.01f) - 1f;
                    bool isTop = best > 0f && candidate.SlotScore >= best - 0.001f;
                    AddWant(rows, pawn, variant, score, WeaponSlot.Sidearm2, baseline,
                        currentLabel, isTop, plannedCounts, assignedVariants, gain,
                        carried == null);
                }
            }
        }

        private static bool IsSidearmTwoVariant(PawnAnalysis pawn, WeaponVariant variant)
        {
            if (variant == null || variant.Def == null || variant.Probe == null ||
                !variant.Def.IsRangedWeapon || variant.Def.destroyOnDrop ||
                variant.Probe.GetComp<CompBladelinkWeapon>() != null ||
                pawn == null || pawn.Pawn == null ||
                pawn.AlreadyCarries(variant.Def) ||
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

        private static bool IsUsefulSidearmTwo(SidearmCandidate candidate, float threshold)
        {
            return candidate != null && candidate.ComplementBand.HasValue &&
                   candidate.SlotScore > 0.001f &&
                   candidate.ComplementGain >= threshold;
        }

        private static bool IsSidearmTwoUpgradeCandidate(SidearmCandidate candidate,
            SidearmCandidate carried, float threshold)
        {
            return IsUsefulSidearmTwo(candidate, threshold) &&
                   (carried == null || candidate.SlotScore >
                    carried.SlotScore * (1f + threshold));
        }

        /// <summary>
        /// Scores one candidate for a slot, applying def-level rules and the minimum
        /// improvement. Returns false when the weapon does not belong in that slot or
        /// would not be an upgrade.
        /// </summary>
        private static bool TryScoreCandidate(PawnAnalysis pawn, PawnFitContext context,
            WeaponVariant variant, bool hand, float requiredScore,
            Dictionary<WeaponVariantKey, int> plannedCounts, float variety,
            HashSet<WeaponVariantKey> assignedVariants, out float score)
        {
            score = 0f;
            if (variant == null || variant.Source == null || variant.Probe == null ||
                variant.Power <= 0f || !variant.Source.Obtainable)
            {
                return false;
            }

            ThingDef def = variant.Def;
            if (assignedVariants != null && assignedVariants.Contains(variant.Key))
            {
                return false;
            }
            if (Eligibility.IsWorkTool(def) ||
                (hand ? !pawn.IsHandType(def) : !pawn.IsSidearmOneType(def)))
            {
                return false;
            }

            string equipReason;
            if (!EquipmentUtility.CanEquip(variant.Probe, pawn.Pawn, out equipReason, true))
            {
                return false;
            }

            if (!hand && pawn.AlreadyCarries(def))
            {
                // Do not propose a second copy of a weapon the pawn already carries.
                return false;
            }

            if (Eligibility.IsUnbondedPersona(variant.Probe))
            {
                // A new persona weapon would bond on equip; never put that into an
                // automatic craft/buy plan, for either slot.
                return false;
            }

            if (!hand)
            {
                // Def-level rules only: a hypothetical new weapon has no biocoding,
                // bond or inventory state, and transient slot/capacity rules must not
                // suppress demand.
                Reason reason;
                if (!IsUsableAsSidearmOne(variant.Probe) ||
                    !SimpleSidearmsAdapter.CanUseSidearm(pawn.Pawn, variant.Probe, out reason) ||
                    !SimpleSidearmsAdapter.IsValidSidearmForPawn(pawn.Pawn, variant.Probe,
                        out reason))
                {
                    return false;
                }
            }

            score = CombatScoring.Compute(context, variant.Probe);
            if (variety > 0.001f && plannedCounts != null)
            {
                int count;
                if (plannedCounts.TryGetValue(variant.Key, out count) && count > 0)
                {
                    // Sequential soft cap: after one pawn is planned for a variant, the
                    // next copy is slightly less attractive, and so on. The first
                    // copy is untouched.
                    score /= 1f + variety * 0.15f * count;
                }
            }
            return score > requiredScore;
        }

        private static void AddWant(Dictionary<WeaponVariantKey, UpgradeRow> rows,
            PawnAnalysis pawn, WeaponVariant variant, float score, WeaponSlot slot,
            float baseline, string currentLabel, bool isTop,
            Dictionary<WeaponVariantKey, int> plannedCounts,
            HashSet<WeaponVariantKey> assignedVariants,
            float? gainOverride = null, bool? newSlotOverride = null)
        {
            WeaponVariantKey key = variant.Key;
            if (assignedVariants != null && !assignedVariants.Add(key))
            {
                return;
            }
            UpgradeRow row;
            if (!rows.TryGetValue(key, out row))
            {
                row = CreateUpgradeRow(variant);
                rows[key] = row;
            }

            row.TotalScore += score;

            bool hand = slot == WeaponSlot.Hand;
            bool typeSwitch = hand && pawn.HandTypeMismatch;
            bool isNew = newSlotOverride ?? (baseline <= 0.01f && !typeSwitch);
            float gain = gainOverride ?? (isNew || typeSwitch ? 0f : score / baseline - 1f);

            if (slot == WeaponSlot.Hand)
            {
                row.WantedHand++;
            }
            else if (slot == WeaponSlot.Sidearm1)
            {
                row.WantedSidearmOne++;
            }
            else
            {
                row.WantedSidearmTwo++;
            }

            row.Wants.Add(new UpgradeWant
            {
                Colonist = pawn.Pawn.LabelShort,
                Slot = slot,
                Hand = hand,
                Gain = gain,
                Score = score,
                IsNew = isNew,
                TypeSwitch = typeSwitch,
                IsTop = isTop,
                CurrentLabel = currentLabel,
                Role = pawn.RoleIsRanged == true
                    ? CombatScoring.Label(pawn.CombatRole)
                    : "Melee",
                PreferredRange = pawn.RoleIsRanged == true ? pawn.PreferredRange : 0
            });

            if (isTop)
            {
                row.BestCount++;
                if (plannedCounts != null)
                {
                    int count;
                    plannedCounts.TryGetValue(key, out count);
                    plannedCounts[key] = count + 1;
                }
            }
            row.KnownCount += isNew || typeSwitch ? 0 : 1;
            row.NewCount += isNew ? 1 : 0;
            row.TypeSwitchCount += typeSwitch ? 1 : 0;
            row.KnownGain += isNew ? 0f : gain;
            row.TotalGain += isNew ? 1f : gain;
        }

        private static UpgradeRow CreateUpgradeRow(WeaponVariant variant)
        {
            UpgradeRow row = new UpgradeRow
            {
                Def = variant.Def,
                Stuff = variant.Stuff,
                Label = variant.Label,
                Power = variant.Power,
                Range = variant.Range,
                MarketValue = variant.MarketValue,
                CostText = variant.CostText,
                CostTooltip = variant.CostTooltip,
                MaterialsAvailable = variant.MaterialsAvailable,
                CraftableCopies = variant.CraftableCopies
            };
            row.Costs.AddRange(variant.Costs);
            return row;
        }

        private static WeaponVariant FindVariant(List<WeaponVariant> variants, ThingDef stuff)
        {
            if (variants == null)
            {
                return null;
            }
            for (int i = 0; i < variants.Count; i++)
            {
                WeaponVariant variant = variants[i];
                if (variant != null && variant.Stuff == stuff)
                {
                    return variant;
                }
            }
            return null;
        }

        private static int CountOf(Dictionary<WeaponVariantKey, int> counts,
            WeaponVariantKey key)
        {
            int count;
            return counts.TryGetValue(key, out count) ? count : 0;
        }

        private static void AddCount(Dictionary<WeaponVariantKey, int> counts,
            ThingWithComps thing)
        {
            AddCount(counts, null, thing);
        }

        private static void AddCount(Dictionary<WeaponVariantKey, int> counts,
            Dictionary<WeaponVariantKey, ThingWithComps> bestOwned, ThingWithComps thing)
        {
            if (thing == null || thing.def == null)
            {
                return;
            }
            WeaponVariantKey key = new WeaponVariantKey(thing.def, thing.Stuff);
            int count;
            counts.TryGetValue(key, out count);
            counts[key] = count + 1;

            if (bestOwned != null)
            {
                ThingWithComps current;
                if (!bestOwned.TryGetValue(key, out current) || current == null ||
                    WeaponPower.Get(thing, null) > WeaponPower.Get(current, null))
                {
                    bestOwned[key] = thing;
                }
            }
        }
    }
}
