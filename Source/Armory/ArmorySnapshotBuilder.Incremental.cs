using System;
using System.Collections.Generic;
using System.Diagnostics;
using RimWorld;
using UnityEngine;
using Verse;

namespace Armory
{
    public static partial class ArmorySnapshotBuilder
    {
        /// <summary>
        /// Incremental combat snapshot build. The map component steps it with a small
        /// per-frame budget so the snapshot can be replaced without a visible stall.
        /// </summary>
        public sealed class SnapshotBuildJob
        {
            private readonly Map map;
            private readonly Dictionary<int, float> powerCache = new Dictionary<int, float>();
            private readonly Dictionary<WeaponInfo, WeaponAnalysis> rows =
                new Dictionary<WeaponInfo, WeaponAnalysis>();
            private readonly List<Pawn> pawns;

            private bool prepared;
            private bool complete;
            private int pawnIndex;

            public ArmorySnapshot Snapshot { get; private set; }

            public bool IsComplete
            {
                get { return complete; }
            }

            public SnapshotBuildJob(Map map)
            {
                this.map = map;
                Snapshot = new ArmorySnapshot
                {
                    Map = map,
                    BuiltTick = Find.TickManager.TicksGame,
                    StartedTick = Find.TickManager.TicksGame,
                    BuiltRealtime = Time.realtimeSinceStartup
                };
                pawns = map == null
                    ? new List<Pawn>()
                    : new List<Pawn>(map.mapPawns.FreeColonists);
                if (map == null)
                {
                    complete = true;
                }
            }

            /// <summary>
            /// Advances the build. Returns true once the snapshot is ready to publish.
            /// </summary>
            public bool Step(float budgetSeconds)
            {
                if (complete)
                {
                    return true;
                }
                if (budgetSeconds <= 0f)
                {
                    budgetSeconds = 0.001f;
                }

                Stopwatch watch = Stopwatch.StartNew();
                if (!prepared)
                {
                    Prepare();
                    prepared = true;
                    if (complete)
                    {
                        return true;
                    }
                    if (watch.Elapsed.TotalSeconds >= budgetSeconds)
                    {
                        return false;
                    }
                }

                while (pawnIndex < pawns.Count)
                {
                    if (watch.Elapsed.TotalSeconds >= budgetSeconds)
                    {
                        return false;
                    }

                    Pawn pawn = pawns[pawnIndex++];
                    PawnAnalysis analysis = AnalyzePawn(map, pawn, Snapshot.Weapons, powerCache);
                    Snapshot.Pawns.Add(analysis);
                    if (analysis.Available)
                    {
                        MergeAnalysis(analysis);
                    }
                }

                Finish();
                return true;
            }

            private void Prepare()
            {
                WeaponPower.ResetMetricsCache();

                List<Thing> things = map.listerThings.ThingsInGroup(ThingRequestGroup.Weapon);
                for (int i = 0; i < things.Count; i++)
                {
                    ThingWithComps weapon = things[i] as ThingWithComps;
                    if (!IsRealWeapon(weapon))
                    {
                        continue;
                    }
                    if (weapon.holdingOwner != null && weapon.holdingOwner.Owner is Pawn)
                    {
                        continue;
                    }
                    if (ThingOwnerUtility.IsEnclosingContainer(weapon.ParentHolder))
                    {
                        continue;
                    }
                    Snapshot.Weapons.Add(new WeaponInfo
                    {
                        Thing = weapon,
                        Label = weapon.LabelCap,
                        IsRanged = weapon.def.IsRangedWeapon,
                        Power = WeaponPower.Get(weapon, powerCache),
                        Range = WeaponPower.GetRange(weapon),
                        MarketValue = weapon.MarketValue,
                        Comparison = WeaponPower.GetComparison(weapon)
                    });
                }
                Snapshot.Weapons.Sort((a, b) => b.Power.CompareTo(a.Power));

                for (int i = 0; i < Snapshot.Weapons.Count; i++)
                {
                    WeaponInfo info = Snapshot.Weapons[i];
                    rows[info] = new WeaponAnalysis
                    {
                        Weapon = info,
                        Status = "No colonist can use it"
                    };
                }
            }

            private void MergeAnalysis(PawnAnalysis analysis)
            {
                float sidearmThreshold = ArmoryMod.Settings == null
                    ? 0.1f
                    : ArmoryMod.Settings.upgradeThreshold;
                for (int i = 0; i < analysis.Ranked.Count; i++)
                {
                    Candidate candidate = analysis.Ranked[i];
                    WeaponAnalysis row = rows[candidate.Weapon];
                    row.PawnCandidates.Add(candidate);

                    if (candidate.Score > row.BestAnyHandScore)
                    {
                        row.BestAnyHandScore = candidate.Score;
                        row.BestAnyHandPawn = analysis;
                    }
                    if (candidate.Ready && candidate.Score > row.BestHandScore)
                    {
                        row.BestHandScore = candidate.Score;
                        row.BestHandPawn = analysis;
                    }
                }

                for (int i = 0; i < analysis.SidearmCandidates.Count; i++)
                {
                    SidearmCandidate sidearm = analysis.SidearmCandidates[i];
                    if (sidearm.AlreadyCarried)
                    {
                        // A duplicate of a weapon the pawn already carries is not a real
                        // candidate, so it should not make a loose weapon look "wanted".
                        continue;
                    }
                    WeaponAnalysis row = rows[sidearm.Weapon];

                    if (sidearm.Score > row.BestAnySidearmOneScore)
                    {
                        row.BestAnySidearmOneScore = sidearm.Score;
                        row.BestAnySidearmOnePawn = analysis;
                    }
                    if (sidearm.Ready && sidearm.Score > row.BestSidearmOneScore)
                    {
                        row.BestSidearmOneScore = sidearm.Score;
                        row.BestSidearmOnePawn = analysis;
                    }
                }

                for (int i = 0; i < analysis.SidearmTwoCandidates.Count; i++)
                {
                    SidearmCandidate sidearm = analysis.SidearmTwoCandidates[i];
                    if (sidearm.AlreadyCarried ||
                        !IsUsefulSidearmTwo(sidearm, sidearmThreshold))
                    {
                        continue;
                    }
                    WeaponAnalysis row = rows[sidearm.Weapon];
                    if (sidearm.SlotScore > row.BestAnySidearmTwoScore)
                    {
                        row.BestAnySidearmTwoScore = sidearm.SlotScore;
                        row.BestAnySidearmTwoPawn = analysis;
                    }
                    if (sidearm.Ready && sidearm.SlotScore > row.BestSidearmTwoScore)
                    {
                        row.BestSidearmTwoScore = sidearm.SlotScore;
                        row.BestSidearmTwoPawn = analysis;
                    }
                }
            }

            private void Finish()
            {
                Snapshot.Pawns.Sort(CompareColonistOrder);

                for (int i = 0; i < Snapshot.Weapons.Count; i++)
                {
                    WeaponAnalysis row = rows[Snapshot.Weapons[i]];
                    row.PawnCandidates.Sort((a, b) => b.Score.CompareTo(a.Score));
                    if (row.BestHandPawn != null)
                    {
                        row.Status = "Primary";
                    }
                    else if (row.BestSidearmOnePawn != null)
                    {
                        row.Status = "Backup";
                    }
                    else if (row.BestSidearmTwoPawn != null)
                    {
                        row.Status = "Situational";
                    }
                    else if (row.BestAnyHandPawn != null)
                    {
                        row.Status = "Primary (blocked)";
                    }
                    else if (row.BestAnySidearmOnePawn != null)
                    {
                        row.Status = "Backup (blocked)";
                    }
                    else if (row.BestAnySidearmTwoPawn != null)
                    {
                        row.Status = "Situational (blocked)";
                    }
                    else
                    {
                        row.Status = "No colonist can use it";
                    }
                    Snapshot.WeaponRows.Add(row);
                }

                PlanBuilder.BuildAll(Snapshot);
                Snapshot.BuiltTick = Find.TickManager.TicksGame;
                Snapshot.BuiltRealtime = Time.realtimeSinceStartup;
                complete = true;
            }
        }

        /// <summary>
        /// Incremental Upgrades demand build. It runs only while the Upgrades tab asks
        /// for it, and publishes into the snapshot only when every pawn has been scored.
        /// </summary>
        public sealed class UpgradeBuildJob
        {
            private readonly Dictionary<WeaponVariantKey, int> owned =
                new Dictionary<WeaponVariantKey, int>();
            private readonly Dictionary<WeaponVariantKey, int> forbidden =
                new Dictionary<WeaponVariantKey, int>();
            private readonly Dictionary<WeaponVariantKey, ThingWithComps> bestOwned =
                new Dictionary<WeaponVariantKey, ThingWithComps>();
            private readonly List<WeaponVariant> craftVariants = new List<WeaponVariant>();
            private readonly List<WeaponVariant> researchVariants = new List<WeaponVariant>();
            private readonly Dictionary<WeaponVariantKey, UpgradeRow> rows =
                new Dictionary<WeaponVariantKey, UpgradeRow>();
            private readonly Dictionary<WeaponVariantKey, int> plannedCounts =
                new Dictionary<WeaponVariantKey, int>();

            private HashSet<WeaponVariantKey> ownedKeys;
            private float threshold;
            private float variety;
            private int minimumAge;
            private bool prepared;
            private bool complete;
            private int pawnIndex;

            public ArmorySnapshot Snapshot { get; private set; }

            public bool IsComplete
            {
                get { return complete; }
            }

            public UpgradeBuildJob(ArmorySnapshot snapshot)
            {
                Snapshot = snapshot;
                if (snapshot == null)
                {
                    complete = true;
                }
            }

            /// <summary>
            /// Advances the build. Returns true once the demand rows are published.
            /// </summary>
            public bool Step(float budgetSeconds)
            {
                if (complete)
                {
                    return true;
                }
                if (budgetSeconds <= 0f)
                {
                    budgetSeconds = 0.001f;
                }

                Stopwatch watch = Stopwatch.StartNew();
                if (!prepared)
                {
                    Prepare();
                    prepared = true;
                    if (complete)
                    {
                        return true;
                    }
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

                    PawnAnalysis pawn = Snapshot.Pawns[pawnIndex++];
                    if (!IsUpgradeEligible(pawn, minimumAge))
                    {
                        continue;
                    }
                    if (ArmoryMod.Settings != null &&
                        ArmoryMod.Settings.respectSimpleSidearms &&
                        pawn.SidearmState != null && pawn.SidearmState.AutomationVeto)
                    {
                        // Explicit SS forced/unarmed states are hard vetoes for the
                        // managed ideal loadout as well as for live automation.
                        continue;
                    }

                    PawnFitContext context = PawnFitContext.Create(pawn.Pawn);
                    HashSet<WeaponVariantKey> assignedVariants =
                        new HashSet<WeaponVariantKey>();

                    if (!pawn.HandLocked)
                    {
                        AddSlotWants(rows, pawn, context, craftVariants, researchVariants, true,
                            pawn.HandBaselineScore, threshold, LabelOf(pawn.HandBaselineWeapon),
                            plannedCounts, variety, assignedVariants);
                    }

                    // Sidearms need SS's per-pawn memory; without it there is no managed
                    // Sidearm slot, even though the hand slot is still typed.
                    if (!pawn.HasRole || pawn.SidearmState == null)
                    {
                        continue;
                    }

                    float sidearmOneBaseline;
                    ThingWithComps replacementSidearmOne;
                    pawn.TryGetSidearmOneReplacement(out sidearmOneBaseline, out replacementSidearmOne);
                    AddSlotWants(rows, pawn, context, craftVariants, researchVariants, false,
                        sidearmOneBaseline, threshold, LabelOf(replacementSidearmOne),
                        plannedCounts, variety, assignedVariants);
                    AddSidearmTwoWants(rows, pawn, context, craftVariants, researchVariants,
                        threshold, LabelOf(pawn.BestCarriedSidearmTwo), plannedCounts,
                        assignedVariants);
                }

                Finish();
                return true;
            }

            private void Prepare()
            {
                for (int i = 0; i < Snapshot.Pawns.Count; i++)
                {
                    PawnAnalysis pawn = Snapshot.Pawns[i];
                    AddCount(owned, bestOwned, pawn.Current);
                    for (int j = 0; j < pawn.Sidearms.Count; j++)
                    {
                        AddCount(owned, bestOwned, pawn.Sidearms[j]);
                    }
                }

                for (int i = 0; i < Snapshot.Weapons.Count; i++)
                {
                    WeaponInfo info = Snapshot.Weapons[i];
                    if (info == null || info.Thing == null)
                    {
                        continue;
                    }
                    AddCount(owned, bestOwned, info.Thing);
                    if (info.Thing.IsForbidden(Faction.OfPlayer))
                    {
                        AddCount(forbidden, info.Thing);
                    }
                }

                // Defs the colony owns belong in the candidate universe even without a
                // recipe (persona weapons, quest rewards). Create them before the catalog.
                HashSet<ThingDef> ownedDefs = new HashSet<ThingDef>();
                foreach (WeaponVariantKey key in owned.Keys)
                {
                    if (key.Def != null)
                    {
                        ownedDefs.Add(key.Def);
                    }
                }
                List<ThingDef> ownedDefList = new List<ThingDef>(ownedDefs);
                for (int i = 0; i < ownedDefList.Count; i++)
                {
                    WeaponCatalog.GetOrCreate(ownedDefList[i]);
                }
                WeaponCatalog.RefreshAvailability(Snapshot.Map);

                ownedKeys = new HashSet<WeaponVariantKey>(owned.Keys);
                List<WeaponSource> universe = WeaponCatalog.All;
                ArmorySettings settings = ArmoryMod.Settings;
                threshold = settings == null ? 0.1f : settings.upgradeThreshold;
                minimumAge = settings == null ? 0 : settings.minimumAge;

                // Two option groups per pawn: what can be obtained now, and what research
                // would unlock. Every qualifying variant is listed, so a pawn can appear in
                // several rows; the sections keep immediate crafting ahead of research and
                // trader-only weapons last.
                for (int i = 0; i < universe.Count; i++)
                {
                    WeaponSource source = universe[i];
                    if (source == null || source.Def == null || source.Probe == null ||
                        source.ProbePower <= 0f || !source.Obtainable)
                    {
                        continue;
                    }

                    // A def the colony already owns is usable supply even when its recipe is
                    // still research-locked: the pawn would carry the copy we have, and the
                    // plan should say "unforbid/transfer it" rather than "craft a worse knife".
                    bool isOwned = ownedDefs.Contains(source.Def);
                    bool craft = source.AvailableNow || source.MissingResearch == null || isOwned;
                    List<WeaponVariant> variants = WeaponVariants.For(source, Snapshot.Map,
                        ownedKeys);
                    for (int j = 0; j < variants.Count; j++)
                    {
                        WeaponVariant variant = variants[j];
                        if (variant == null || variant.Probe == null || variant.Power <= 0f)
                        {
                            continue;
                        }
                        if (craft)
                        {
                            craftVariants.Add(variant);
                        }
                        else
                        {
                            researchVariants.Add(variant);
                        }
                    }
                }

                variety = settings == null ? 0f : settings.varietyStrength;
            }

            private void Finish()
            {
                // Owned variants that are not already an upgrade row are kept for the
                // optional Owned section. They let the player compare a steel knife with a
                // plasteel knife, or see what a craft row would replace.
                foreach (KeyValuePair<WeaponVariantKey, int> pair in owned)
                {
                    if (rows.ContainsKey(pair.Key))
                    {
                        continue;
                    }

                    WeaponSource source;
                    if (!WeaponCatalog.TryGet(pair.Key.Def, out source) || source == null)
                    {
                        continue;
                    }
                    List<WeaponVariant> variants = WeaponVariants.For(source, Snapshot.Map,
                        ownedKeys);
                    WeaponVariant variant = FindVariant(variants, pair.Key.Stuff);
                    if (variant == null || variant.Power <= 0f)
                    {
                        continue;
                    }

                    UpgradeRow ownedRow = CreateUpgradeRow(variant);
                    ThingWithComps actual;
                    if (bestOwned.TryGetValue(pair.Key, out actual) && actual != null)
                    {
                        ownedRow.Label = actual.LabelCap;
                        ownedRow.MarketValue = actual.MarketValue;
                        ownedRow.Power = WeaponPower.Get(actual, null);
                        ownedRow.Range = WeaponPower.GetRange(actual);
                    }
                    ownedRow.Section = UpgradeSection.Owned;
                    rows[pair.Key] = ownedRow;
                }

                Snapshot.Upgrades.Clear();
                foreach (KeyValuePair<WeaponVariantKey, UpgradeRow> pair in rows)
                {
                    UpgradeRow row = pair.Value;
                    row.Owned = CountOf(owned, pair.Key);
                    row.Forbidden = CountOf(forbidden, pair.Key);

                    // Keep the best option even when it is already covered, so the ideal
                    // hand/sidearm is visible and not replaced by a wall of grey alternatives.
                    if (row.Need <= 0 && row.BestCount <= 0)
                    {
                        if (row.Wanted > 0 || row.Owned <= 0)
                        {
                            continue;
                        }
                        row.Section = UpgradeSection.Owned;
                    }
                    else if (row.Section != UpgradeSection.Owned)
                    {
                        WeaponSource source;
                        if (WeaponCatalog.TryGet(row.Def, out source) && source != null)
                        {
                            row.CraftableNow = source.AvailableNow;
                            row.Buyable = source.Buyable;
                            row.BenchLabel = source.BenchLabel;
                            row.CanCraft = row.CraftableNow && row.Need > 0 &&
                                           WeaponCatalog.FindBuiltBench(source, Snapshot.Map) != null;
                            row.MissingResearch = source.MissingResearch == null
                                ? null
                                : source.MissingResearch.LabelCap;
                        }

                        if (row.CraftableNow)
                        {
                            row.Section = UpgradeSection.Craft;
                        }
                        else if (row.MissingResearch != null)
                        {
                            // Research is the next step even when a trader could also supply it;
                            // the Source cell appends "buy" so the row still reads as obtainable.
                            row.Section = UpgradeSection.Research;
                        }
                        else
                        {
                            row.Section = UpgradeSection.Buy;
                        }
                    }

                    Snapshot.Upgrades.Add(row);
                }

                Snapshot.Upgrades.Sort((a, b) =>
                {
                    int bySection = a.Section.CompareTo(b.Section);
                    if (bySection != 0)
                    {
                        return bySection;
                    }

                    if (a.Section == UpgradeSection.Owned)
                    {
                        int byPower = b.Power.CompareTo(a.Power);
                        if (byPower != 0)
                        {
                            return byPower;
                        }
                        return string.Compare(a.Label, b.Label,
                            StringComparison.OrdinalIgnoreCase);
                    }

                    // Aggregate expected benefit: range-aware combat score, summed over
                    // the colonists who would upgrade. This keeps weak starter weapons
                    // below stronger options even when they are somebody's current best.
                    int byScore = b.TotalScore.CompareTo(a.TotalScore);
                    if (byScore != 0)
                    {
                        return byScore;
                    }
                    int byGain = b.TotalGain.CompareTo(a.TotalGain);
                    if (byGain != 0)
                    {
                        return byGain;
                    }
                    int byBest = b.BestCount.CompareTo(a.BestCount);
                    if (byBest != 0)
                    {
                        return byBest;
                    }
                    int byNeed = b.Need.CompareTo(a.Need);
                    if (byNeed != 0)
                    {
                        return byNeed;
                    }
                    return string.Compare(a.Def.defName, b.Def.defName,
                        StringComparison.OrdinalIgnoreCase);
                });

                Snapshot.UpgradesBuilt = true;
                complete = true;
            }
        }
    }
}
