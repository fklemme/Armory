using System.Collections.Generic;
using Verse.AI;
using Armory.Compatibility;
using RimWorld;
using UnityEngine;
using Verse;

namespace Armory
{
    /// <summary>
    /// Builds every colonist's <see cref="PawnPlan"/> from a finished snapshot. This is the
    /// single place that decides what Armory wants: the planner executes the plan, the UI
    /// and the test dump display it. Runs once per snapshot; expensive checks (paths,
    /// reservations) are limited to the few weapons that could actually be chosen.
    /// </summary>
    public static class PlanBuilder
    {
        /// <summary>Deep (path/reservation) checks per slot before giving up for this snapshot.</summary>
        private const int MaxDeepChecks = 6;

        public static void BuildAll(ArmorySnapshot snapshot)
        {
            ArmorySettings settings = ArmoryMod.Settings;
            if (snapshot == null || settings == null)
            {
                return;
            }
            int now = Find.TickManager.TicksGame;
            Dictionary<int, string> reserved = new Dictionary<int, string>();
            Dictionary<ThingDef, int> plannedHandDefs = new Dictionary<ThingDef, int>();
            List<PawnAnalysis> order = PlanningOrder(snapshot.Pawns);
            for (int i = 0; i < order.Count; i++)
            {
                order[i].Plan = Build(snapshot.Map, order[i], settings, now, reserved,
                    plannedHandDefs);
            }
        }

        /// <summary>
        /// Colonists with the biggest ready hand upgrade plan (and act) first, so the best
        /// weapon goes to whoever gains most from it.
        /// </summary>
        public static List<PawnAnalysis> PlanningOrder(List<PawnAnalysis> pawns)
        {
            List<PawnAnalysis> order = new List<PawnAnalysis>(pawns);
            order.Sort((a, b) => b.TopReadyDeltaPct.CompareTo(a.TopReadyDeltaPct));
            return order;
        }

        private static PawnPlan Build(Map map, PawnAnalysis analysis, ArmorySettings settings,
            int now, Dictionary<int, string> reserved, Dictionary<ThingDef, int> plannedHandDefs)
        {
            PawnPlan plan = new PawnPlan();
            plan.Hand.Carried = analysis.LogicalHand ?? analysis.Current;
            plan.Sidearm1.Carried = analysis.BestCarriedSidearmOne;
            plan.Sidearm2.Carried = analysis.BestCarriedSidearmTwo;
            plan.Hold = HoldReason(map, analysis, settings, now);
            if (!analysis.Available || analysis.Pawn == null)
            {
                return plan;
            }
            if (plan.Hold != null)
            {
                // The plan is still shown, but a colonist on hold must not reserve weapons
                // that an active colonist could take now.
                reserved = new Dictionary<int, string>(reserved);
                plannedHandDefs = new Dictionary<ThingDef, int>(plannedHandDefs);
            }

            PlanHand(plan, analysis, settings, now, reserved, plannedHandDefs);

            if (!settings.manageSidearms)
            {
                plan.Sidearm1.Note = plan.Sidearm2.Note = "Sidearm management is off";
            }
            else if (analysis.SidearmState == null || !SimpleSidearmsAdapter.CanCheckSidearms)
            {
                plan.Sidearm1.Note = plan.Sidearm2.Note = SimpleSidearmsAdapter.Active
                    ? "Simple Sidearms data unavailable"
                    : "Needs Simple Sidearms";
            }
            else if (analysis.HasRole)
            {
                PlanSidearms(plan, analysis, settings, now, reserved);
            }

            Reason interrupt = null;
            bool checkedInterrupt = false;
            for (int i = 0; i < plan.Steps.Count; i++)
            {
                if (!plan.Steps[i].NeedsColonistNow)
                {
                    continue;
                }
                if (!checkedInterrupt)
                {
                    interrupt = ArmoryPlanner.InterruptBlock(analysis.Pawn);
                    checkedInterrupt = true;
                }
                plan.Steps[i].Wait = interrupt;
            }
            return plan;
        }

        /// <summary>
        /// Why the colonist is not acted on right now, or null. The plan uses it when it is
        /// built; the planner asks again with live state right before acting.
        /// </summary>
        public static Reason HoldReason(Map map, PawnAnalysis analysis, ArmorySettings settings, int now)
        {
            if (!analysis.Available)
            {
                return new Reason(ReasonCode.PawnUnavailable, analysis.UnavailableReason);
            }
            if (!ArmoryMod.AutomationActive)
            {
                return new Reason(ReasonCode.AutomationOff, "Automation is off");
            }
            Reason block = ArmoryPlanner.GetHardBlock(analysis.Pawn, map, settings);
            if (block != null)
            {
                return block;
            }
            if (settings.respectSimpleSidearms && analysis.SidearmState != null &&
                analysis.SidearmState.AutomationVeto)
            {
                return new Reason(ReasonCode.SimpleSidearmsForced, analysis.SidearmState.VetoReason);
            }
            return ArmoryPlanner.GetManualPause(analysis.Pawn, settings, now);
        }

        // ---- hand -------------------------------------------------------------------

        private static void PlanHand(PawnPlan plan, PawnAnalysis analysis, ArmorySettings settings,
            int now, Dictionary<int, string> reserved, Dictionary<ThingDef, int> plannedHandDefs)
        {
            SlotPlan slot = plan.Hand;
            Pawn pawn = analysis.Pawn;
            if (analysis.HandLocked)
            {
                slot.Note = "Bonded persona weapon stays in hand";
                return;
            }
            if (analysis.DrawnSidearm)
            {
                // Never equip a loose weapon over a drawn sidearm; put the hand back first.
                PlanStep restore = PlanRestoreHand(analysis, settings);
                if (restore != null)
                {
                    plan.Add(restore);
                }
                else
                {
                    slot.Note = "Sidearm in hand";
                }
                return;
            }

            if (analysis.LogicalHand == null && analysis.RoleIsRanged.HasValue)
            {
                string wait = RetrievalWait(analysis,
                    SimpleSidearmsAdapter.GetMissingRememberedWeapons(pawn),
                    !analysis.RoleIsRanged.Value, now);
                if (wait != null)
                {
                    slot.Note = wait;
                    return;
                }
            }

            float baseline = analysis.HandBaselineScore;
            float minimum = baseline > 0.01f ? baseline * (1f + settings.upgradeThreshold) : 0.01f;
            float variety = settings.varietyStrength;

            List<Candidate> choices = new List<Candidate>(analysis.Ranked);
            choices.Sort((a, b) => EffectiveHandScore(b, plannedHandDefs, variety)
                .CompareTo(EffectiveHandScore(a, plannedHandDefs, variety)));

            int deepChecks = 0;
            for (int i = 0; i < choices.Count; i++)
            {
                Candidate candidate = choices[i];
                if (EffectiveHandScore(candidate, plannedHandDefs, variety) <= minimum)
                {
                    break;
                }
                ThingWithComps weapon = candidate.Weapon.Thing;
                Reason reason = candidate.Blocker;
                if (reason == null)
                {
                    reason = ClaimReason(weapon, pawn, now, reserved);
                }
                if (reason == null)
                {
                    if (deepChecks++ >= MaxDeepChecks)
                    {
                        break;
                    }
                    bool hard;
                    Eligibility.Check(pawn, weapon, true, out reason, out hard);
                }
                if (reason != null)
                {
                    // Cheap blockers (forbidden, area) are already on the candidate; only the
                    // expensive ones explain why a seemingly ready weapon is not taken.
                    plan.CheckedReasons[weapon] = reason;
                    if (candidate.Blocker == null)
                    {
                        RememberBlocked(plan, slot, weapon, candidate.Weapon.Label, reason);
                    }
                    continue;
                }

                plan.Add(new PlanStep
                {
                    Action = PlanAction.EquipHand,
                    Slot = WeaponSlot.Hand,
                    Target = weapon,
                    Kind = DecisionKind.EquipHand,
                    Detail = HandDetail(analysis, candidate, baseline)
                });
                reserved[weapon.thingIDNumber] = pawn.LabelShort;
                int count;
                plannedHandDefs.TryGetValue(weapon.def, out count);
                plannedHandDefs[weapon.def] = count + 1;
                return;
            }
        }

        private static PlanStep PlanRestoreHand(PawnAnalysis analysis, ArmorySettings settings)
        {
            if (!settings.manageSidearms && !settings.respectSimpleSidearms ||
                !SimpleSidearmsAdapter.CanEquipFromInventory)
            {
                return null;
            }
            Pawn pawn = analysis.Pawn;
            ThingWithComps hand = analysis.LogicalHand;
            if (hand == null || hand == analysis.Current || hand.def == null ||
                !analysis.IsHandType(hand.def))
            {
                return null;
            }
            Reason reason;
            bool hard;
            if (!Eligibility.Check(pawn, hand, false, out reason, out hard))
            {
                return null;
            }
            if (!settings.respectSimpleSidearms || !SimpleSidearmsAdapter.CanAlignHand)
            {
                // Without hand alignment SS keeps its own default; only correct what SS
                // itself would not keep: an unremembered weapon or a no-gap Sidearm 2.
                bool currentNoGap = analysis.BestCarriedSidearmTwo == analysis.Current &&
                                    !analysis.IsCarriedSidearmTwoUseful(settings.upgradeThreshold);
                if (!analysis.PlannedHandRemembered ||
                    analysis.CurrentSidearmRemembered && !currentNoGap)
                {
                    return null;
                }
            }
            return new PlanStep
            {
                Action = PlanAction.RestoreHand,
                Slot = WeaponSlot.Hand,
                Target = hand,
                Kind = DecisionKind.EquipHand,
                Detail = "Putting the primary weapon back after a sidearm"
            };
        }

        public static float EffectiveHandScore(Candidate candidate,
            Dictionary<ThingDef, int> plannedDefs, float variety)
        {
            if (candidate == null || candidate.Weapon == null || candidate.Weapon.Thing == null)
            {
                return 0f;
            }
            float score = candidate.Score;
            int count;
            if (variety > 0.001f && plannedDefs != null &&
                plannedDefs.TryGetValue(candidate.Weapon.Thing.def, out count) && count > 0)
            {
                score /= 1f + variety * 0.15f * count;
            }
            return score;
        }

        private static string HandDetail(PawnAnalysis analysis, Candidate candidate, float baseline)
        {
            if (baseline > 0.01f)
            {
                ThingWithComps baselineWeapon = analysis.HandBaselineWeapon;
                bool carried = baselineWeapon != null && baselineWeapon != analysis.Current;
                return string.Format("{0}% better than {1}{2}",
                    Mathf.RoundToInt((candidate.Score / baseline - 1f) * 100f),
                    carried ? "carried " : "equipped ",
                    baselineWeapon == null ? "unarmed" : baselineWeapon.LabelCap.StripTags());
            }
            if (analysis.Current == null)
            {
                return "No primary weapon equipped";
            }
            if (analysis.HandTypeMismatch && analysis.RoleIsRanged.HasValue)
            {
                string from = analysis.Current.def != null && analysis.Current.def.IsMeleeWeapon
                    ? "melee"
                    : "ranged";
                return "Switching primary type from " + from + " to " +
                       (analysis.RoleIsRanged.Value ? "ranged" : "melee");
            }
            if (analysis.HasRole)
            {
                return analysis.RoleIsRanged.Value
                    ? "No ranged primary weapon equipped"
                    : "No melee primary weapon equipped";
            }
            return "No primary weapon equipped";
        }

        // ---- sidearms ---------------------------------------------------------------

        private static void PlanSidearms(PawnPlan plan, PawnAnalysis analysis,
            ArmorySettings settings, int now, Dictionary<int, string> reserved)
        {
            SlotPlan one = plan.Sidearm1;
            SlotPlan two = plan.Sidearm2;
            bool roleRanged = analysis.RoleIsRanged.Value;
            float threshold = settings.upgradeThreshold;

            if (analysis.DrawnSidearm)
            {
                one.Note = two.Note = "After the primary weapon is back";
                return;
            }
            if (analysis.Current == null)
            {
                one.Note = two.Note = "Waiting for a primary weapon";
                return;
            }
            if (analysis.Current.def != null && analysis.Current.def.IsRangedWeapon != roleRanged)
            {
                one.Note = two.Note = "Waiting for the primary type switch";
                return;
            }

            ThingWithComps unusable = FindUnusableSidearm(analysis, roleRanged);
            if (unusable != null)
            {
                plan.Add(DropStep(analysis, unusable, "Unusable sidearm"));
                return;
            }

            int extraMelee = Mathf.Max(0, analysis.CountCarried(false) - 1);
            int extraRanged = Mathf.Max(0, analysis.CountCarried(true) - 2);
            if (extraMelee > 0 || extraRanged > 0)
            {
                bool melee = extraMelee > 0;
                ThingWithComps extra = FindWorstExtra(analysis, melee, roleRanged);
                if (extra != null)
                {
                    plan.Add(DropStep(analysis, extra,
                        melee ? "Extra melee weapon" : "Extra ranged weapon"));
                }
                else
                {
                    SlotPlan slot = melee == roleRanged ? one : two;
                    slot.Note = "Extra weapon kept: every candidate to drop is a keeper";
                }
                return;
            }

            List<SimpleSidearmsAdapter.MissingMemory> missing =
                SimpleSidearmsAdapter.GetMissingRememberedWeapons(analysis.Pawn);

            // Sidearm 1 (the opposite type of the hand).
            if (analysis.BestCarriedSidearmOne == null)
            {
                string wait = RetrievalWait(analysis, missing, roleRanged, now);
                SidearmCandidate add = wait != null ? null : FindAdd(plan, analysis, one,
                    analysis.SidearmCandidates, false, threshold, now, reserved);
                if (wait != null)
                {
                    one.Note = wait;
                }
                else if (add != null)
                {
                    plan.Add(AddStep(add, WeaponSlot.Sidearm1,
                        roleRanged ? "No melee sidearm carried" : "No ranged sidearm carried"));
                }
                else if (one.Blocked == null)
                {
                    one.Note = roleRanged ? "No melee weapon available" : "No ranged weapon available";
                }
                two.Note = "Waits for the backup";
                return;
            }
            if (settings.replaceWorseSidearms && SimpleSidearmsAdapter.CanDropSidearms &&
                Eligibility.IsDroppableSidearm(analysis.BestCarriedSidearmOne))
            {
                float minimum = Mathf.Max(analysis.BestCarriedSidearmOneScore, 0.01f) * (1f + threshold);
                SidearmCandidate upgrade = FindUpgrade(plan, analysis, one, analysis.SidearmCandidates,
                    false, minimum, threshold, now, reserved);
                if (upgrade != null)
                {
                    plan.Add(UpgradeStep(analysis, upgrade, WeaponSlot.Sidearm1,
                        analysis.BestCarriedSidearmOne,
                        Mathf.RoundToInt((upgrade.SlotScore /
                            Mathf.Max(analysis.BestCarriedSidearmOneScore, 0.01f) - 1f) * 100f) +
                        "% better than carried " + analysis.BestCarriedSidearmOne.LabelCap.StripTags()));
                }
            }

            // Sidearm 2 (a ranged weapon that closes a range gap).
            ThingWithComps carriedTwo = analysis.BestCarriedSidearmTwo;
            if (carriedTwo != null && !analysis.IsCarriedSidearmTwoUseful(threshold))
            {
                SidearmCandidate replacement = settings.replaceWorseSidearms &&
                                               SimpleSidearmsAdapter.CanDropSidearms &&
                                               Eligibility.IsDroppableSidearm(carriedTwo)
                    ? FindUpgrade(plan, analysis, two, analysis.SidearmTwoCandidates, true,
                        Mathf.Max(analysis.CarriedSidearmTwoCoverage, 0.01f) * (1f + threshold),
                        threshold, now, reserved)
                    : null;
                if (replacement != null)
                {
                    plan.Add(UpgradeStep(analysis, replacement, WeaponSlot.Sidearm2, carriedTwo,
                        SidearmTwoDetail(replacement)));
                }
                else if (carriedTwo != analysis.Current)
                {
                    plan.Add(DropStep(analysis, carriedTwo, "Situational sidearm no longer fills a range gap"));
                }
                return;
            }
            if (carriedTwo == null)
            {
                string wait = RetrievalWait(analysis, missing, false, now);
                SidearmCandidate add = wait != null ? null : FindAdd(plan, analysis, two,
                    analysis.SidearmTwoCandidates, true, threshold, now, reserved);
                if (wait != null)
                {
                    two.Note = wait;
                }
                else if (add != null)
                {
                    plan.Add(AddStep(add, WeaponSlot.Sidearm2, SidearmTwoDetail(add)));
                }
                else if (two.Blocked == null)
                {
                    two.Note = "No useful range gap";
                }
                return;
            }
            if (settings.replaceWorseSidearms && SimpleSidearmsAdapter.CanDropSidearms &&
                Eligibility.IsDroppableSidearm(carriedTwo))
            {
                SidearmCandidate upgrade = FindUpgrade(plan, analysis, two, analysis.SidearmTwoCandidates,
                    true, Mathf.Max(analysis.CarriedSidearmTwoCoverage, 0.01f) * (1f + threshold),
                    threshold, now, reserved);
                if (upgrade != null)
                {
                    plan.Add(UpgradeStep(analysis, upgrade, WeaponSlot.Sidearm2, carriedTwo,
                        SidearmTwoDetail(upgrade)));
                }
            }
        }

        private static string SidearmTwoDetail(SidearmCandidate candidate)
        {
            return candidate.ComplementText + " (+" +
                   Mathf.RoundToInt(Mathf.Min(candidate.ComplementGain, 9.99f) * 100f) + "%)";
        }

        /// <summary>
        /// Simple Sidearms retrieves weapons it remembers but the colonist lost (dropped,
        /// lost while downed) by def and material. While such a weapon lies available on the
        /// map, Armory leaves the slot to SS for the phantom grace period; filling it at the
        /// same time would make SS bring a second one. After the grace Armory forgets the
        /// memory and fills the slot itself. Returns the wait note, or null.
        /// </summary>
        private static string RetrievalWait(PawnAnalysis analysis,
            List<SimpleSidearmsAdapter.MissingMemory> missing, bool melee, int now)
        {
            if (missing.Count == 0 || !ArmoryPlanner.IsRetrievalGraceActive(analysis.Pawn, now))
            {
                return null;
            }
            for (int i = 0; i < missing.Count; i++)
            {
                if (missing[i].Def.IsMeleeWeapon == melee &&
                    IsAvailableOnMap(analysis.Pawn, missing[i].Def, missing[i].Stuff))
                {
                    return "Simple Sidearms is retrieving its remembered " + missing[i].Label.ToLowerInvariant();
                }
            }
            return null;
        }

        /// <summary>True when an unforbidden item of this def and material lies on the pawn's map.</summary>
        public static bool IsAvailableOnMap(Pawn pawn, ThingDef def, ThingDef stuff)
        {
            if (pawn == null || pawn.Map == null)
            {
                return false;
            }
            List<Thing> things = pawn.Map.listerThings.ThingsOfDef(def);
            for (int i = 0; i < things.Count; i++)
            {
                Thing thing = things[i];
                if (thing.Spawned && thing.Stuff == stuff && !thing.IsForbidden(pawn))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>First ready candidate for an empty slot.</summary>
        private static SidearmCandidate FindAdd(PawnPlan plan, PawnAnalysis analysis, SlotPlan slot,
            List<SidearmCandidate> candidates, bool sidearmTwo, float threshold, int now,
            Dictionary<int, string> reserved)
        {
            int deepChecks = 0;
            for (int i = 0; i < candidates.Count; i++)
            {
                SidearmCandidate candidate = candidates[i];
                if (candidate.AlreadyCarried || sidearmTwo && !IsUsefulSidearmTwo(candidate, threshold))
                {
                    continue;
                }
                Reason reason = candidate.Blocker;
                if (reason == null)
                {
                    if (deepChecks++ >= MaxDeepChecks)
                    {
                        return null;
                    }
                    reason = CanQueueSidearm(analysis.Pawn, candidate.Weapon.Thing, now, reserved);
                }
                if (reason != null)
                {
                    RememberBlocked(plan, slot, candidate.Weapon.Thing, candidate.Weapon.Label, reason);
                    continue;
                }
                reserved[candidate.Weapon.Thing.thingIDNumber] = analysis.Pawn.LabelShort;
                return candidate;
            }
            return null;
        }

        /// <summary>
        /// Best candidate that beats the carried sidearm by the threshold. A candidate
        /// blocked only by SS's slot count is still valid as a drop-first upgrade.
        /// </summary>
        private static SidearmCandidate FindUpgrade(PawnPlan plan, PawnAnalysis analysis, SlotPlan slot,
            List<SidearmCandidate> candidates, bool sidearmTwo, float minimum, float threshold,
            int now, Dictionary<int, string> reserved)
        {
            int deepChecks = 0;
            for (int i = 0; i < candidates.Count; i++)
            {
                SidearmCandidate candidate = candidates[i];
                if (candidate.AlreadyCarried || candidate.SlotScore <= minimum ||
                    sidearmTwo && !IsUsefulSidearmTwo(candidate, threshold))
                {
                    continue;
                }
                ThingWithComps weapon = candidate.Weapon.Thing;
                Reason reason = candidate.Ready || candidate.UpgradeAfterDrop ? null : candidate.Blocker;
                if (reason == null && ArmoryPlanner.IsUpgradeSuppressed(analysis.Pawn, weapon))
                {
                    reason = new Reason(ReasonCode.SimpleSidearmsRule,
                        "Simple Sidearms refused it recently");
                }
                if (reason == null)
                {
                    if (deepChecks++ >= MaxDeepChecks)
                    {
                        return null;
                    }
                    reason = candidate.Ready
                        ? CanQueueSidearm(analysis.Pawn, weapon, now, reserved)
                        : CanReplaceWithSidearm(analysis.Pawn, weapon, now, reserved);
                }
                if (reason != null)
                {
                    RememberBlocked(plan, slot, weapon, candidate.Weapon.Label, reason);
                    continue;
                }
                reserved[weapon.thingIDNumber] = analysis.Pawn.LabelShort;
                return candidate;
            }
            return null;
        }

        public static bool IsUsefulSidearmTwo(SidearmCandidate candidate, float threshold)
        {
            return candidate != null && candidate.ComplementBand.HasValue &&
                   candidate.ComplementGain >= threshold && candidate.SlotScore > 0.001f;
        }

        private static void RememberBlocked(PawnPlan plan, SlotPlan slot, Thing thing, string weapon,
            Reason reason)
        {
            plan.CheckedReasons[thing] = reason;
            if (slot.Blocked == null)
            {
                slot.BlockedThing = thing;
                slot.BlockedWeapon = weapon;
                slot.Blocked = reason;
            }
        }

        private static PlanStep DropStep(PawnAnalysis analysis, ThingWithComps weapon, string detail)
        {
            return new PlanStep
            {
                Action = PlanAction.DropSidearm,
                Slot = analysis.IsSidearmOneType(weapon.def) ? WeaponSlot.Sidearm1 : WeaponSlot.Sidearm2,
                Drop = weapon,
                Kind = DecisionKind.DropExtraSidearm,
                Detail = detail
            };
        }

        private static PlanStep AddStep(SidearmCandidate candidate, WeaponSlot slot, string detail)
        {
            return new PlanStep
            {
                Action = PlanAction.AddSidearm,
                Slot = slot,
                Target = candidate.Weapon.Thing,
                Kind = slot == WeaponSlot.Sidearm2 ? DecisionKind.EquipSidearmTwo : DecisionKind.EquipSidearmOne,
                Detail = detail
            };
        }

        private static PlanStep UpgradeStep(PawnAnalysis analysis, SidearmCandidate candidate,
            WeaponSlot slot, ThingWithComps current, string detail)
        {
            return new PlanStep
            {
                Action = PlanAction.UpgradeSidearm,
                Slot = slot,
                Target = candidate.Weapon.Thing,
                Drop = current,
                DropFirst = !candidate.Ready,
                Kind = slot == WeaponSlot.Sidearm2 ? DecisionKind.EquipSidearmTwo : DecisionKind.EquipSidearmOne,
                Detail = detail
            };
        }

        private static ThingWithComps FindUnusableSidearm(PawnAnalysis analysis, bool roleRanged)
        {
            for (int i = 0; i < analysis.CarriedWeapons.Count; i++)
            {
                ThingWithComps weapon = analysis.CarriedWeapons[i];
                if (weapon == null || weapon == analysis.Current || weapon.def == null ||
                    !IsSidearmSlotType(weapon, roleRanged) ||
                    Eligibility.CanUseCarriedWeapon(analysis.Pawn, weapon))
                {
                    continue;
                }
                if (Eligibility.IsDroppableSidearm(weapon))
                {
                    return weapon;
                }
            }
            return null;
        }

        private static bool IsSidearmSlotType(ThingWithComps weapon, bool roleRanged)
        {
            return weapon != null && weapon.def != null &&
                   (roleRanged
                       ? weapon.def.IsMeleeWeapon || weapon.def.IsRangedWeapon
                       : weapon.def.IsRangedWeapon);
        }

        /// <summary>
        /// The weakest carried weapon of the over-full type that is not a keeper. Keepers are
        /// the equipped weapon, the logical hand and both chosen sidearms.
        /// </summary>
        private static ThingWithComps FindWorstExtra(PawnAnalysis analysis, bool melee,
            bool roleRanged)
        {
            PawnFitContext context = PawnFitContext.Create(analysis.Pawn);
            ThingWithComps worst = null;
            float worstScore = float.MaxValue;
            for (int i = 0; i < analysis.CarriedWeapons.Count; i++)
            {
                ThingWithComps weapon = analysis.CarriedWeapons[i];
                if (weapon == null || weapon.def == null || weapon == analysis.Current ||
                    weapon == analysis.LogicalHand || weapon == analysis.BestCarriedSidearmOne ||
                    weapon == analysis.BestCarriedSidearmTwo ||
                    (melee ? !weapon.def.IsMeleeWeapon : !weapon.def.IsRangedWeapon))
                {
                    continue;
                }
                // A melee pawn has no melee sidearm slot, so any melee weapon beyond the
                // hand is extra even though it is not a valid sidearm type.
                if (!(melee && !roleRanged) && !IsSidearmSlotType(weapon, roleRanged))
                {
                    continue;
                }
                if (!Eligibility.IsDroppableSidearm(weapon) ||
                    ArmoryPlanner.IsDropSuppressed(analysis.Pawn, weapon))
                {
                    continue;
                }
                float score = CombatScoring.Compute(context, weapon);
                if (worst == null || score < worstScore)
                {
                    worst = weapon;
                    worstScore = score;
                }
            }
            return worst;
        }

        // ---- shared live checks (plan time and execution time) -------------------------

        private static Reason ClaimReason(ThingWithComps weapon, Pawn pawn, int now,
            Dictionary<int, string> reserved)
        {
            string claimant;
            if (reserved != null && reserved.TryGetValue(weapon.thingIDNumber, out claimant) &&
                claimant != pawn.LabelShort)
            {
                return Reason.ClaimedBy(claimant);
            }
            claimant = ArmoryPlanner.ClaimantOf(weapon, pawn, now);
            return claimant == null ? null : Reason.ClaimedBy(claimant);
        }

        /// <summary>Can the pawn pick this weapon up as an additional sidearm right now?</summary>
        public static Reason CanQueueSidearm(Pawn pawn, ThingWithComps weapon, int now,
            Dictionary<int, string> reserved)
        {
            if (weapon == null || !weapon.Spawned || weapon.Map != pawn.Map)
            {
                return Reason.NotOnMap;
            }
            if (Eligibility.IsUnbondedPersona(weapon))
            {
                return Reason.PersonaBondManually;
            }
            Reason reason = ClaimReason(weapon, pawn, now, reserved);
            if (reason != null)
            {
                return reason;
            }
            if (AlreadyCarriesLive(pawn, weapon))
            {
                return Reason.AlreadyCarried;
            }
            bool hard;
            return Eligibility.CheckSidearm(pawn, weapon, true, out reason, out hard) ? null : reason;
        }

        /// <summary>
        /// Would the pawn be allowed to carry this weapon once its current sidearm of the
        /// same slot is dropped? Uses SS's single-weapon rules without the slot count.
        /// </summary>
        public static Reason CanReplaceWithSidearm(Pawn pawn, ThingWithComps weapon, int now,
            Dictionary<int, string> reserved)
        {
            if (weapon == null || !weapon.Spawned || weapon.Map != pawn.Map)
            {
                return Reason.NotOnMap;
            }
            if (Eligibility.IsUnbondedPersona(weapon))
            {
                return Reason.PersonaBondManually;
            }
            Reason reason = ClaimReason(weapon, pawn, now, reserved);
            if (reason != null)
            {
                return reason;
            }
            if (!SimpleSidearmsAdapter.CanCheckSidearmType ||
                !SimpleSidearmsAdapter.CanCheckSidearmUse ||
                !SimpleSidearmsAdapter.CanCheckRelativeLimits)
            {
                return new Reason(ReasonCode.SimpleSidearmsUnavailable,
                    "Simple Sidearms checks unavailable");
            }
            if (AlreadyCarriesLive(pawn, weapon))
            {
                return Reason.AlreadyCarried;
            }
            if (!Eligibility.CheckWorld(pawn, weapon, true, out reason))
            {
                return reason;
            }
            if (!SimpleSidearmsAdapter.IsValidSidearmForPawn(pawn, weapon, out reason) ||
                !SimpleSidearmsAdapter.CanUseSidearm(pawn, weapon, out reason))
            {
                return reason;
            }
            return null;
        }

        /// <summary>
        /// Live duplicate check just before ordering a pickup. The snapshot can lag, and a
        /// queued job may already target the same def. Ordinary weapons compare by def;
        /// persona and unique weapons compare by instance.
        /// </summary>
        public static bool AlreadyCarriesLive(Pawn pawn, ThingWithComps candidate)
        {
            if (pawn == null || candidate == null || candidate.def == null)
            {
                return false;
            }
            bool unique = candidate.GetComp<CompUniqueWeapon>() != null ||
                          candidate.GetComp<CompBladelinkWeapon>() != null;
            if (pawn.equipment != null && IsSameWeapon(pawn.equipment.Primary, candidate, unique))
            {
                return true;
            }
            if (pawn.inventory != null && pawn.inventory.innerContainer != null)
            {
                for (int i = 0; i < pawn.inventory.innerContainer.Count; i++)
                {
                    ThingWithComps carried = pawn.inventory.innerContainer[i] as ThingWithComps;
                    if (!PickUpAndHaulAdapter.IsHauled(pawn, carried) &&
                        IsSameWeapon(carried, candidate, unique))
                    {
                        return true;
                    }
                }
            }
            if (pawn.jobs == null)
            {
                return false;
            }
            if (JobTargetsWeapon(pawn.jobs.curJob, candidate, unique))
            {
                return true;
            }
            if (pawn.jobs.jobQueue != null)
            {
                for (int i = 0; i < pawn.jobs.jobQueue.Count; i++)
                {
                    QueuedJob queued = pawn.jobs.jobQueue[i];
                    if (queued != null && JobTargetsWeapon(queued.job, candidate, unique))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool IsSameWeapon(ThingWithComps carried, ThingWithComps candidate, bool unique)
        {
            return carried != null && carried.def != null &&
                   (unique ? carried == candidate : carried.def == candidate.def);
        }

        private static bool JobTargetsWeapon(Verse.AI.Job job, ThingWithComps candidate, bool unique)
        {
            return job != null && IsSameWeapon(job.targetA.Thing as ThingWithComps, candidate, unique);
        }
    }
}
