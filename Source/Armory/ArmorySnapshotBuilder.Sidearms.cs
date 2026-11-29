using System;
using System.Collections.Generic;
using Armory.Compatibility;
using RimWorld;
using UnityEngine;
using Verse;

namespace Armory
{
    /// <summary>
    /// Per-colonist sidearm analysis: carried sidearms, the Sidearm 1 and Sidearm 2
    /// keepers, the drawn-sidearm state and the sidearm candidate lists.
    /// </summary>
    public static partial class ArmorySnapshotBuilder
    {
        private static void ResolveBestCarriedSidearmOne(PawnAnalysis analysis,
            PawnFitContext context)
        {
            for (int i = 0; i < analysis.CarriedWeapons.Count; i++)
            {
                ThingWithComps weapon = analysis.CarriedWeapons[i];
                if (weapon == null || !analysis.IsSidearmOneType(weapon.def) ||
                    !IsUsableAsSidearmOne(weapon))
                {
                    continue;
                }
                Reason reason;
                bool hard;
                if (!Eligibility.CanUseCarriedWeapon(analysis.Pawn, weapon, out reason, out hard))
                {
                    continue;
                }
                float score = analysis.CachedScore(context, weapon);
                if (score > analysis.BestCarriedSidearmOneScore)
                {
                    analysis.BestCarriedSidearmOneScore = score;
                    analysis.BestCarriedSidearmOne = weapon;
                }
            }
        }

        private static void ResolveBestCarriedSidearmTwo(PawnAnalysis analysis,
            PawnFitContext context)
        {
            ThingWithComps excluded = analysis.RoleIsRanged == true
                ? analysis.RangedHand
                : analysis.BestCarriedSidearmOne;
            SidearmCoverageModel coverage = new SidearmCoverageModel();
            coverage.AddBaseline(context, analysis.RangedHand);
            coverage.AddBaseline(context, analysis.BestCarriedSidearmOne);
            List<SidearmCandidate> evaluated = new List<SidearmCandidate>();

            for (int i = 0; i < analysis.CarriedWeapons.Count; i++)
            {
                ThingWithComps weapon = analysis.CarriedWeapons[i];
                if (weapon == null || weapon == excluded ||
                    !analysis.IsSidearmTwoType(weapon.def) || !IsUsableAsSidearmOne(weapon))
                {
                    continue;
                }
                Reason reason;
                bool hard;
                if (!Eligibility.CanUseCarriedWeapon(analysis.Pawn, weapon, out reason, out hard))
                {
                    continue;
                }

                SidearmCandidate candidate = new SidearmCandidate
                {
                    Weapon = new WeaponInfo { Thing = weapon, Label = weapon.LabelCap },
                    Slot = WeaponSlot.Sidearm2,
                    Score = analysis.CachedScore(context, weapon),
                    AlreadyCarried = true
                };
                coverage.AddCandidate(context, candidate, weapon);
                evaluated.Add(candidate);
            }
            coverage.Finish();

            float bestCoverage = -1f;
            float bestGeneric = -1f;
            for (int i = 0; i < evaluated.Count; i++)
            {
                SidearmCandidate candidate = evaluated[i];
                if (candidate.SlotScore > bestCoverage + 0.001f ||
                    Mathf.Abs(candidate.SlotScore - bestCoverage) <= 0.001f &&
                    candidate.Score > bestGeneric)
                {
                    bestCoverage = candidate.SlotScore;
                    bestGeneric = candidate.Score;
                    analysis.BestCarriedSidearmTwo = candidate.Weapon.Thing;
                    analysis.BestCarriedSidearmTwoScore = candidate.Score;
                }
            }
        }

        /// <summary>
        /// The ranged weapon that logically fills the hand slot: the best carried ranged
        /// weapon at the pawn's preferred range. This is deliberately not Simple Sidearms'
        /// current draw, because SS may temporarily draw Sidearm 2 for a close target.
        /// </summary>
        private static ThingWithComps RangedHandFor(PawnAnalysis analysis,
            PawnFitContext context)
        {
            if (analysis.RoleIsRanged != true)
            {
                return null;
            }
            ThingWithComps best = null;
            float bestScore = -1f;
            for (int i = 0; i < analysis.CarriedWeapons.Count; i++)
            {
                ThingWithComps weapon = analysis.CarriedWeapons[i];
                if (weapon == null || weapon.def == null || !weapon.def.IsRangedWeapon ||
                    !CanUseLogicalHand(analysis.Pawn, weapon))
                {
                    continue;
                }
                float score = analysis.CachedScore(context, weapon);
                if (best == null || score > bestScore)
                {
                    best = weapon;
                    bestScore = score;
                }
            }
            return best;
        }

        private static ThingWithComps LogicalHandFor(PawnAnalysis analysis,
            PawnFitContext context)
        {
            if (analysis.RoleIsRanged == true)
            {
                return analysis.RangedHand;
            }
            if (analysis.RoleIsRanged == false)
            {
                ThingWithComps best = null;
                float bestScore = -1f;
                for (int i = 0; i < analysis.CarriedWeapons.Count; i++)
                {
                    ThingWithComps weapon = analysis.CarriedWeapons[i];
                    if (weapon == null || weapon.def == null || !weapon.def.IsMeleeWeapon ||
                        !CanUseLogicalHand(analysis.Pawn, weapon))
                    {
                        continue;
                    }
                    float score = analysis.CachedScore(context, weapon);
                    if (best == null || score > bestScore)
                    {
                        best = weapon;
                        bestScore = score;
                    }
                }
                return best;
            }
            return null;
        }

        private static void ResolveDrawnSidearm(PawnAnalysis analysis)
        {
            analysis.DrawnSidearm = false;
            analysis.DrawnSidearmName = null;
            if (analysis.Current == null || analysis.Current.def == null ||
                analysis.LogicalHand == null || analysis.LogicalHand == analysis.Current ||
                !analysis.RoleIsRanged.HasValue ||
                Eligibility.IsWorkTool(analysis.Current.def))
            {
                return;
            }

            // The equipped weapon is not the hand weapon. For a ranged pawn that means a
            // melee Sidearm 1 or another ranged Sidearm 2; for a melee pawn it means a
            // ranged sidearm. A different weapon of the hand type is handled by the normal
            // hand ranking instead.
            bool isSidearm = analysis.IsSidearmOneType(analysis.Current.def) ||
                             analysis.IsSidearmTwoType(analysis.Current.def);
            if (!isSidearm)
            {
                return;
            }

            analysis.DrawnSidearm = true;
            analysis.DrawnSidearmName = analysis.Current.LabelCap;
        }

        private static void BuildSidearmCandidates(PawnAnalysis analysis, PawnFitContext context,
            List<WeaponInfo> weapons, Dictionary<int, float> powerCache)
        {
            if (!analysis.HasRole || analysis.SidearmState == null ||
                !SimpleSidearmsAdapter.CanCheckSidearms || analysis.Pawn == null)
            {
                return;
            }

            for (int i = 0; i < weapons.Count; i++)
            {
                WeaponInfo info = weapons[i];
                if (info.Thing == analysis.Current || !analysis.IsSidearmOneType(info.Thing.def) ||
                    !IsUsableAsSidearmOne(info.Thing))
                {
                    continue;
                }

                Reason reason;
                bool hard;
                if (analysis.Available)
                {
                    Eligibility.CheckSidearm(analysis.Pawn, info.Thing, false, out reason, out hard);
                }
                else
                {
                    reason = new Reason(ReasonCode.PawnUnavailable, analysis.UnavailableReason);
                    hard = false;
                }
                if (hard)
                {
                    continue;
                }

                bool alreadyCarried = analysis.AlreadyCarries(info.Thing);
                float score = analysis.CachedScore(context, info.Thing);
                SidearmCandidate candidate = new SidearmCandidate
                {
                    Weapon = info,
                    Slot = WeaponSlot.Sidearm1,
                    Score = score,
                    SlotScore = score,
                    Blocker = alreadyCarried ? Reason.AlreadyCarried : reason,
                    AlreadyCarried = alreadyCarried
                };
                if (!alreadyCarried && !candidate.Ready)
                {
                    ResolveUpgradeAfterDrop(analysis, info.Thing, candidate);
                }
                analysis.SidearmCandidates.Add(candidate);
            }

            analysis.SidearmCandidates.Sort(CompareSidearmCandidates);
            BuildSidearmTwoCandidates(analysis, context, weapons);
        }

        /// <summary>
        /// A capacity blocker alone is not enough to promise a drop-first upgrade:
        /// SS checks total slots before some per-type limits, so the next check after
        /// a drop can still reject the weapon. Expose that deeper blocker in the UI.
        /// </summary>
        private static void ResolveUpgradeAfterDrop(PawnAnalysis analysis,
            ThingWithComps weapon, SidearmCandidate candidate)
        {
            if (!analysis.Available ||
                !SimpleSidearmsAdapter.CanCheckSidearmType ||
                !SimpleSidearmsAdapter.CanCheckSidearmUse ||
                !SimpleSidearmsAdapter.CanCheckRelativeLimits)
            {
                return;
            }

            Reason worldReason;
            Reason ruleReason;
            bool ruleHard;
            Reason useReason;
            Reason typeReason;
            bool world = Eligibility.CheckWorld(
                analysis.Pawn, weapon, false, out worldReason);
            bool rules = Eligibility.CheckSidearmRules(
                analysis.Pawn, weapon, out ruleReason, out ruleHard);
            bool use = SimpleSidearmsAdapter.CanUseSidearm(
                analysis.Pawn, weapon, out useReason);
            bool validType = SimpleSidearmsAdapter.IsValidSidearmForPawn(
                analysis.Pawn, weapon, out typeReason);
            ThingWithComps replaced = candidate.Slot == WeaponSlot.Sidearm2
                ? analysis.BestCarriedSidearmTwo
                : analysis.BestCarriedSidearmOne;
            candidate.UpgradeAfterDrop = world && !rules && use && validType &&
                SimpleSidearmsAdapter.SlotBlockerResolvedByDrop(ruleReason, replaced);
            if (candidate.UpgradeAfterDrop)
            {
                return;
            }

            Reason blocker = !world ? worldReason : !use ? useReason : !validType ? typeReason : ruleReason;
            if (blocker != null)
            {
                candidate.Blocker = blocker;
            }
        }

        private static int CompareSidearmCandidates(SidearmCandidate a, SidearmCandidate b)
        {
            if (a.Ready != b.Ready)
            {
                return a.Ready ? -1 : 1;
            }
            return b.SlotScore.CompareTo(a.SlotScore);
        }

        /// <summary>
        /// Sidearm 2 exists to close a range gap. Keep gap-closing candidates above
        /// ready weapons that add no coverage, otherwise the detail list starts with
        /// "Can equip" rows that Armory would never choose and hides the real blocker.
        /// </summary>
        private static int CompareSidearmTwoCandidates(SidearmCandidate a, SidearmCandidate b)
        {
            bool aGap = a.ComplementBand.HasValue;
            bool bGap = b.ComplementBand.HasValue;
            if (aGap != bGap)
            {
                return aGap ? -1 : 1;
            }
            if (a.Ready != b.Ready)
            {
                return a.Ready ? -1 : 1;
            }
            return b.SlotScore.CompareTo(a.SlotScore);
        }

        private static void BuildSidearmTwoCandidates(PawnAnalysis analysis,
            PawnFitContext context, List<WeaponInfo> weapons)
        {
            SidearmCoverageModel coverage = new SidearmCoverageModel();
            coverage.AddBaseline(context, analysis.RangedHand);
            coverage.AddBaseline(context, analysis.BestCarriedSidearmOne);

            SidearmCandidate carriedCandidate = null;
            if (analysis.BestCarriedSidearmTwo != null)
            {
                carriedCandidate = new SidearmCandidate { Slot = WeaponSlot.Sidearm2 };
                coverage.AddCandidate(context, carriedCandidate, analysis.BestCarriedSidearmTwo);
            }

            for (int i = 0; i < weapons.Count; i++)
            {
                WeaponInfo info = weapons[i];
                if (info.Thing == analysis.Current || !analysis.IsSidearmTwoType(info.Thing.def) ||
                    !IsUsableAsSidearmOne(info.Thing) || info.Thing.def.destroyOnDrop ||
                    info.Thing.GetComp<CompBladelinkWeapon>() != null ||
                    analysis.AlreadyCarries(info.Thing) ||
                    Eligibility.IsUnbondedPersona(info.Thing))
                {
                    continue;
                }

                Reason reason;
                bool hard;
                if (analysis.Available)
                {
                    Eligibility.CheckSidearm(analysis.Pawn, info.Thing, false, out reason, out hard);
                }
                else
                {
                    reason = new Reason(ReasonCode.PawnUnavailable, analysis.UnavailableReason);
                    hard = false;
                }
                if (hard)
                {
                    continue;
                }

                // Sidearm 2 sorts by coverage (SlotScore), not by the generic combat score.
                SidearmCandidate candidate = new SidearmCandidate
                {
                    Weapon = info,
                    Slot = WeaponSlot.Sidearm2,
                    Blocker = reason
                };
                if (!candidate.Ready)
                {
                    ResolveUpgradeAfterDrop(analysis, info.Thing, candidate);
                }
                coverage.AddCandidate(context, candidate, info.Thing);
                analysis.SidearmTwoCandidates.Add(candidate);
            }

            coverage.Finish();
            if (carriedCandidate != null)
            {
                analysis.CarriedSidearmTwoCoverage = carriedCandidate.SlotScore;
                analysis.CarriedSidearmTwoGain = carriedCandidate.ComplementGain;
                analysis.CarriedSidearmTwoBand = carriedCandidate.ComplementBand;
                analysis.CarriedSidearmTwoText = carriedCandidate.ComplementText;
            }
            analysis.SidearmTwoCandidates.Sort(CompareSidearmTwoCandidates);
        }

        /// <summary>
        /// SS's QuickSwitch always skips manual-use ranged weapons, so a Molotov or
        /// similar item would sit in the bag unused. Do not offer it as a sidearm.
        /// </summary>
        private static bool IsUsableAsSidearmOne(ThingWithComps weapon)
        {
            if (weapon == null || weapon.def == null || Eligibility.IsWorkTool(weapon.def))
            {
                return false;
            }
            CompEquippable equippable = weapon.GetComp<CompEquippable>();
            if (equippable == null || equippable.PrimaryVerb == null)
            {
                return false;
            }
            return !weapon.def.IsRangedWeapon ||
                   !equippable.PrimaryVerb.verbProps.onlyManualCast;
        }

        private static void CollectSidearms(PawnAnalysis analysis, PawnFitContext context)
        {
            Pawn pawn = analysis.Pawn;
            if (pawn == null)
            {
                analysis.SidearmText = "none";
                return;
            }

            analysis.CarriedWeapons.Clear();
            if (IsCombatWeapon(analysis.Current))
            {
                analysis.CarriedWeapons.Add(analysis.Current);
            }

            if (pawn.inventory == null || pawn.inventory.innerContainer == null)
            {
                analysis.SidearmText = "none";
                return;
            }

            HashSet<Thing> hauled = PickUpAndHaulAdapter.GetHauledItems(pawn);
            List<string> labels = new List<string>();
            for (int i = 0; i < pawn.inventory.innerContainer.Count; i++)
            {
                ThingWithComps weapon = pawn.inventory.innerContainer[i] as ThingWithComps;
                if (hauled != null && hauled.Contains(weapon))
                {
                    // Pick Up And Haul cargo is not part of the pawn's loadout.
                    continue;
                }
                if (!IsCombatWeapon(weapon))
                {
                    // Keep the count to combat weapons; tools should not satisfy the
                    // sidearm target or appear as replacement targets.
                    continue;
                }
                if (!analysis.CarriedWeapons.Contains(weapon))
                {
                    analysis.CarriedWeapons.Add(weapon);
                }
                float score = analysis.CachedScore(context, weapon);
                Reason unusableReason;
                bool unusableHard;
                bool usable = Eligibility.CanUseCarriedWeapon(pawn, weapon,
                    out unusableReason, out unusableHard);
                analysis.Sidearms.Add(weapon);
                analysis.CarriedSidearms.Add(new CarriedSidearm
                {
                    Thing = weapon,
                    Score = score,
                    Usable = usable,
                    UnusableReason = usable ? null : unusableReason
                });
                labels.Add(string.Format("{0} · score {1:0}", weapon.LabelCap, score));
            }
            analysis.SidearmText = labels.Count == 0 ? "none" : string.Join(", ", labels);
        }

        private static bool IsCombatWeapon(ThingWithComps weapon)
        {
            return weapon != null && weapon.def != null &&
                   WeaponFilter.IsWeaponDef(weapon.def) &&
                   !Eligibility.IsWorkTool(weapon.def) &&
                   (weapon.def.IsRangedWeapon || weapon.def.IsMeleeWeapon);
        }

        private static bool CanUseLogicalHand(Pawn pawn, ThingWithComps weapon)
        {
            if (weapon == null || weapon.def == null || Eligibility.IsWorkTool(weapon.def))
            {
                return false;
            }
            Reason reason;
            bool hard;
            return Eligibility.CanUseCarriedWeapon(pawn, weapon, out reason, out hard);
        }
    }
}
