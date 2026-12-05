using System;
using System.Collections.Generic;
using Armory.Compatibility;
using RimWorld;
using UnityEngine;
using Verse;

namespace Armory
{
    /// <summary>
    /// Colonists tab: one line per colonist on the left; on the right the selected
    /// colonist's plan banner, notes, one card per weapon slot and the candidate table
    /// of the selected slot.
    /// </summary>
    public partial class MainTabWindow_Armory
    {
        private WeaponSlot detailSlot = WeaponSlot.Hand;
        private bool showIncompatible;
        private float pawnDetailContentHeight = 400f;

        private const float SlotCardHeight = 92f;

        private void DrawPawns(Rect area, ArmorySnapshot snapshot)
        {
            if (snapshot.Pawns.Count == 0)
            {
                Widgets.Label(area, "No free colonists on this map.");
                return;
            }
            if (selectedPawn < 0 || selectedPawn >= snapshot.Pawns.Count)
            {
                selectedPawn = 0;
            }

            float listWidth = Mathf.Floor(area.width * 0.5f);
            Rect listRect = new Rect(area.x, area.y, listWidth, area.height);
            Rect detailRect = new Rect(listRect.xMax + 8f, area.y, area.width - listWidth - 8f, area.height);

            Widgets.DrawBoxSolid(listRect, ArmoryStyle.Panel);
            Widgets.DrawBoxSolid(detailRect, ArmoryStyle.Panel);

            Rect listInner = listRect.ContractedBy(6f);
            Rect scrollRect = new Rect(listInner.x, listInner.y + HeaderHeight + 2f, listInner.width,
                listInner.height - HeaderHeight - 2f);
            float rowWidth = scrollRect.width - 16f;
            bool showSidearms = SimpleSidearmsAdapter.Active;
            DrawPawnListHeader(new Rect(listInner.x, listInner.y, rowWidth, HeaderHeight), showSidearms);
            ArmoryStyle.HLine(listInner.x, listInner.y + HeaderHeight, rowWidth);

            float contentHeight = snapshot.Pawns.Count * PawnRowHeight;
            Widgets.BeginScrollView(scrollRect, ref pawnListScroll,
                new Rect(0f, 0f, rowWidth, contentHeight));

            Pawn jumpPawn = null;
            for (int i = 0; i < snapshot.Pawns.Count; i++)
            {
                Rect row = new Rect(0f, i * PawnRowHeight, rowWidth, PawnRowHeight);
                if (i == selectedPawn)
                {
                    Widgets.DrawBoxSolid(row, ArmoryStyle.Selected);
                }
                else
                {
                    if (i % 2 == 1)
                    {
                        Widgets.DrawBoxSolid(row, ArmoryStyle.Stripe);
                    }
                    Widgets.DrawHighlightIfMouseover(row);
                }
                if (IsRowDoubleClick(row))
                {
                    Event.current.Use();
                    jumpPawn = snapshot.Pawns[i].Pawn;
                }
                if (Widgets.ButtonInvisible(row) && selectedPawn != i)
                {
                    selectedPawn = i;
                    selectedCandidate = -1;
                    pawnDetailScroll = Vector2.zero;
                }
                DrawPawnRow(row, snapshot.Pawns[i], showSidearms);
            }

            Widgets.EndScrollView();
            DrawPawnDetail(detailRect.ContractedBy(10f), snapshot.Pawns[selectedPawn]);
            if (jumpPawn != null)
            {
                JumpToThing(jumpPawn);
            }
        }

        private static void PawnColumns(Rect row, bool showSidearms, out Rect name, out Rect hand,
            out Rect sidearmOne, out Rect sidearmTwo, out Rect status)
        {
            const float gap = 6f;
            float width = row.width;
            float x = row.x + 4f;
            float nameWidth = Mathf.Clamp(width * 0.13f, 70f, 130f);
            name = new Rect(x, row.y, nameWidth - gap, row.height);
            x += nameWidth;
            float rest = row.xMax - x;
            if (showSidearms)
            {
                hand = new Rect(x, row.y, rest * 0.25f - gap, row.height);
                sidearmOne = new Rect(x + rest * 0.25f, row.y, rest * 0.22f - gap, row.height);
                sidearmTwo = new Rect(x + rest * 0.47f, row.y, rest * 0.22f - gap, row.height);
                status = new Rect(x + rest * 0.69f, row.y, rest * 0.31f, row.height);
            }
            else
            {
                hand = new Rect(x, row.y, rest * 0.5f - gap, row.height);
                sidearmOne = new Rect(x, row.y, 0f, 0f);
                sidearmTwo = sidearmOne;
                status = new Rect(x + rest * 0.5f, row.y, rest * 0.5f, row.height);
            }
        }

        private static void DrawPawnListHeader(Rect rect, bool showSidearms)
        {
            PawnColumns(rect, showSidearms, out Rect name, out Rect hand, out Rect sidearmOne,
                out Rect sidearmTwo, out Rect status);
            Color color = ArmoryStyle.ColumnHeader;
            DrawCell(name, "Colonist", TextAnchor.MiddleLeft, GameFont.Tiny, color);
            DrawCell(hand, "Primary", TextAnchor.MiddleLeft, GameFont.Tiny, color);
            TooltipHandler.TipRegion(hand, "The primary weapon: the one the colonist fights with.");
            if (showSidearms)
            {
                DrawCell(sidearmOne, "Backup", TextAnchor.MiddleLeft, GameFont.Tiny, color);
                TooltipHandler.TipRegion(sidearmOne,
                    "The opposite-type sidearm: a melee backup for shooters, a ranged one for melee fighters.");
                DrawCell(sidearmTwo, "Situational", TextAnchor.MiddleLeft, GameFont.Tiny, color);
                TooltipHandler.TipRegion(sidearmTwo,
                    "A ranged sidearm that covers a range the primary weapon handles badly.");
            }
            DrawCell(status, "Armory", TextAnchor.MiddleLeft, GameFont.Tiny, color);
            TooltipHandler.TipRegion(status,
                "What Armory does next for this colonist, or why it is waiting. Select a colonist for details.");
        }

        private static void DrawPawnRow(Rect rect, PawnAnalysis pawn, bool showSidearms)
        {
            PawnColumns(rect, showSidearms, out Rect name, out Rect hand, out Rect sidearmOne,
                out Rect sidearmTwo, out Rect status);
            bool available = pawn.Available;
            Color dim = ArmoryStyle.Dim;

            DrawCell(name, pawn.Pawn.LabelShort, TextAnchor.MiddleLeft, GameFont.Small,
                available ? ArmoryStyle.Body : dim);

            ThingWithComps current = pawn.Current;
            string handText = current == null ? "unarmed" : ShortLabel(current);
            DrawCell(hand, handText, TextAnchor.MiddleLeft, GameFont.Small,
                !available ? dim : current == null ? ArmoryStyle.Warn
                : pawn.DrawnSidearm ? ArmoryStyle.Action : ArmoryStyle.Body);
            TipCell(hand, HandTooltip(pawn));

            if (showSidearms)
            {
                DrawSidearmCell(sidearmOne, pawn, 1);
                DrawSidearmCell(sidearmTwo, pawn, 2);
            }

            Color statusColor;
            string statusText = PawnStatus(pawn, out statusColor);
            ArmoryStyle.Dot(new Rect(status.x, status.y, 8f, status.height), statusColor);
            Rect statusRect = new Rect(status.x + 14f, status.y, status.width - 14f, status.height);
            DrawCell(statusRect, statusText, TextAnchor.MiddleLeft, GameFont.Small,
                available ? statusColor : dim);
            TipCell(status, BannerText(pawn, out _));
        }

        private static void DrawSidearmCell(Rect cell, PawnAnalysis pawn, int slot)
        {
            ThingWithComps carried = slot == 1 ? pawn.BestCarriedSidearmOne : pawn.BestCarriedSidearmTwo;
            string text;
            if (pawn.SidearmState == null)
            {
                text = "-";
            }
            else if (carried == null)
            {
                SlotPlan plan = pawn.Plan == null ? null : slot == 1 ? pawn.Plan.Sidearm1 : pawn.Plan.Sidearm2;
                text = plan != null && plan.Step != null && plan.Step.Action == PlanAction.AddSidearm &&
                       plan.Step.Target != null
                    ? "+ " + plan.Step.Target.LabelCap.StripTags()
                    : "-";
            }
            else
            {
                text = ShortLabel(carried);
                int extras = slot == 1 ? SidearmOneExtraCount(pawn) : SidearmTwoExtraCount(pawn);
                if (extras > 0)
                {
                    text += " +" + extras;
                }
            }
            DrawCell(cell, text, TextAnchor.MiddleLeft, GameFont.Small,
                pawn.Available ? SidearmTextColor(pawn, slot, text) : ArmoryStyle.Dim);
            string full = carried == null ? text : carried.LabelCap;
            TipCell(cell, slot == 1 ? SidearmOneTooltip(pawn, full) : SidearmTwoTooltip(pawn, full));
        }

        /// <summary>
        /// The weapon name without the quality and hit-point suffix, for narrow list
        /// cells; the tooltip and the detail cards show the full label.
        /// </summary>
        private static string ShortLabel(Thing thing)
        {
            if (thing == null)
            {
                return "-";
            }
            // Cut the trailing "(quality HP%)" but keep names of unique weapons.
            string label = thing.LabelCap.StripTags();
            int open = label.LastIndexOf(" (", StringComparison.Ordinal);
            return open > 0 && label.EndsWith(")") ? label.Substring(0, open) : label;
        }

        private static string HandTooltip(PawnAnalysis pawn)
        {
            ThingWithComps hand = pawn.Current;
            if (hand == null)
            {
                return "No primary weapon equipped.";
            }
            if (pawn.DrawnSidearm && pawn.LogicalHand != null)
            {
                return string.Format("Sidearm in hand: {0}. {1}", pawn.DrawnSidearmName,
                    pawn.Plan != null && pawn.Plan.HasAction(PlanAction.RestoreHand)
                        ? "Armory will put " + pawn.LogicalHand.LabelCap + " back in hand."
                        : "Armory leaves it in hand for now.");
            }
            return string.Format("Equipped primary weapon: {0} (score {1:0}).", hand.LabelCap,
                pawn.CurrentScore);
        }

        private static bool IsCarriedUsable(Pawn pawn, ThingWithComps weapon)
        {
            return weapon != null && (pawn == null || Eligibility.CanUseCarriedWeapon(pawn, weapon));
        }

        private static Color SidearmTextColor(PawnAnalysis pawn, int slot, string text)
        {
            Color muted = ArmoryStyle.Muted;
            if (pawn.SidearmState == null || pawn.Plan == null)
            {
                return muted;
            }
            SlotPlan plan = slot == 1 ? pawn.Plan.Sidearm1 : pawn.Plan.Sidearm2;
            ThingWithComps carried = slot == 1 ? pawn.BestCarriedSidearmOne : pawn.BestCarriedSidearmTwo;
            if (carried != null)
            {
                ArmorySettings settings = ArmoryMod.Settings;
                bool noGap = slot == 2 && !pawn.IsCarriedSidearmTwoUseful(
                    settings == null ? 0.1f : settings.upgradeThreshold);
                if (!IsCarriedUsable(pawn.Pawn, carried) || noGap)
                {
                    return ArmoryStyle.Warn;
                }
                return pawn.Available ? ArmoryStyle.Body : ArmoryStyle.Dim;
            }
            if (plan.Step != null && plan.Step.Action == PlanAction.AddSidearm)
            {
                return ArmoryStyle.Action;
            }
            return plan.Blocked != null ? ArmoryStyle.Warn : muted;
        }

        private static int SidearmOneExtraCount(PawnAnalysis pawn)
        {
            return Mathf.Max(0, pawn.CountCarried(false) - 1);
        }

        private static int SidearmTwoExtraCount(PawnAnalysis pawn)
        {
            return Mathf.Max(0, pawn.CountCarried(true) - 2);
        }

        /// <summary>Extras exist but the plan drops none: every candidate is a keeper.</summary>
        private static bool HasDeferredExtraCleanup(PawnAnalysis pawn)
        {
            return (SidearmOneExtraCount(pawn) > 0 || SidearmTwoExtraCount(pawn) > 0) &&
                   pawn.Plan != null && !pawn.Plan.HasAction(PlanAction.DropSidearm);
        }

        private static string ExtraCleanupText(PawnAnalysis pawn)
        {
            if (!ArmoryMod.AutomationActive || ArmoryMod.Settings != null &&
                !ArmoryMod.Settings.manageSidearms)
            {
                return "Extras are retained while sidearm automation is off.";
            }
            return HasDeferredExtraCleanup(pawn)
                ? "Extras are retained while the protected primary/sidearm choices conflict."
                : "Extras will be dropped automatically.";
        }

        private static string SidearmOneTooltip(PawnAnalysis pawn, string text)
        {
            if (pawn.SidearmState == null)
            {
                return pawn.Available
                    ? "Simple Sidearms sidearm data is unavailable for this colonist."
                    : pawn.UnavailableReason;
            }
            if (pawn.BestCarriedSidearmOne == null)
            {
                return "No backup carried. " + SlotPlanText(pawn.Plan == null ? null : pawn.Plan.Sidearm1);
            }
            return string.Format("Carried backup: {0} (score {1:0}). {2}",
                text, pawn.BestCarriedSidearmOneScore,
                SidearmOneExtraCount(pawn) > 0
                    ? ExtraCleanupText(pawn)
                    : "Armory keeps one opposite-type sidearm.");
        }

        private static string SidearmTwoTooltip(PawnAnalysis pawn, string text)
        {
            if (pawn.SidearmState == null)
            {
                return pawn.Available
                    ? "Simple Sidearms sidearm data is unavailable for this colonist."
                    : pawn.UnavailableReason;
            }
            if (pawn.BestCarriedSidearmTwo == null)
            {
                return "No situational sidearm carried. " + SlotPlanText(pawn.Plan == null ? null : pawn.Plan.Sidearm2);
            }
            ArmorySettings settings = ArmoryMod.Settings;
            float threshold = settings == null ? 0.1f : settings.upgradeThreshold;
            string complement = string.IsNullOrEmpty(pawn.CarriedSidearmTwoText)
                ? "No useful range gap."
                : pawn.CarriedSidearmTwoText;
            bool useful = pawn.IsCarriedSidearmTwoUseful(threshold);
            bool held = pawn.DrawnSidearm && pawn.Current == pawn.BestCarriedSidearmTwo;
            return string.Format("Carried situational sidearm: {0} (score {1:0}). {2}{3}{4}",
                text, pawn.BestCarriedSidearmTwoScore, complement,
                useful
                    ? string.Empty
                    : !ArmoryMod.AutomationActive || settings != null && !settings.manageSidearms
                        ? " It is retained while sidearm automation is off."
                        : held
                            ? " It no longer fills a gap."
                            : " It will be dropped because it no longer fills a gap.",
                SidearmTwoExtraCount(pawn) > 0
                    ? " " + ExtraCleanupText(pawn)
                    : string.Empty);
        }

        /// <summary>One sentence for a slot: the planned change, or what blocks the best option.</summary>
        private static string SlotPlanText(SlotPlan slot)
        {
            if (slot == null)
            {
                return string.Empty;
            }
            if (slot.Step != null)
            {
                return "Armory will " + StepVerb(slot.Step) + ": " + slot.Step.Detail + ".";
            }
            if (slot.Blocked != null)
            {
                return string.Format("Best option {0} is blocked: {1}.", slot.BlockedWeapon, slot.Blocked.Text);
            }
            return string.IsNullOrEmpty(slot.Note) ? string.Empty : slot.Note + ".";
        }

        private static string StepVerb(PlanStep step)
        {
            string target = step.Target == null ? "?" : step.Target.LabelCap.StripTags();
            switch (step.Action)
            {
                case PlanAction.RestoreHand:
                    return "put " + target + " back in hand";
                case PlanAction.EquipHand:
                    return "equip " + target;
                case PlanAction.DropSidearm:
                    return "drop " + (step.Drop == null ? "?" : step.Drop.LabelCap.StripTags());
                case PlanAction.AddSidearm:
                    return "pick up " + target;
                case PlanAction.UpgradeSidearm:
                    return "replace " + (step.Drop == null ? "?" : step.Drop.LabelCap.StripTags()) +
                           " with " + target;
                default:
                    return step.Action.ToString();
            }
        }

        private static string DeltaTooltip(PawnAnalysis pawn, Candidate top)
        {
            if (pawn.HandTypeMismatch && pawn.RoleIsRanged.HasValue)
            {
                string target = pawn.RoleIsRanged.Value ? "ranged" : "melee";
                return top == null
                    ? "This colonist's primary type is " + target +
                      ", but no ready " + target + " primary weapon is available yet. The current weapon is kept."
                    : string.Format(
                        "This colonist's primary type is {0}. Armory will switch from the current {1} weapon to {2} (score {3:0}).",
                        target,
                        pawn.Current != null && pawn.Current.def != null && pawn.Current.def.IsMeleeWeapon
                            ? "melee"
                            : "ranged",
                        top.Weapon.Label, top.Score);
            }
            if (top == null)
            {
                return "No usable primary candidate is currently available.";
            }
            if (pawn.HandBaselineScore <= 0.01f)
            {
                return string.Format(
                    "Best available: {0} (score {1:0}). The colonist has no primary weapon, so this would fill the empty slot.",
                    top.Weapon.Label, top.Score);
            }

            int percent = Mathf.RoundToInt(Mathf.Abs(top.Score / pawn.HandBaselineScore - 1f) * 100f);
            return string.Format("Best available: {0} (score {1:0}) is {2}% {3} than {4}.",
                top.Weapon.Label, top.Score, percent,
                top.Score >= pawn.HandBaselineScore ? "better" : "worse",
                pawn.HandBaselineWeapon == null
                    ? "the current primary weapon"
                    : pawn.HandBaselineWeapon.LabelCap);
        }

        // Readiness comes from the plan: the builder already ran the expensive checks
        // (paths, reservations, claims) once per snapshot. Nothing here re-checks per frame.

        private static bool IsHandReady(PawnAnalysis pawn, Candidate candidate, out string reason)
        {
            reason = null;
            if (pawn == null || candidate == null || candidate.Weapon == null)
            {
                return false;
            }
            Reason blocker = candidate.Blocker ??
                             (pawn.Plan == null ? null : pawn.Plan.ReasonFor(candidate.Weapon.Thing));
            reason = blocker;
            return blocker == null;
        }

        private static bool IsSidearmWorldReady(PawnAnalysis pawn, SidearmCandidate candidate,
            out string reason)
        {
            reason = null;
            if (pawn == null || candidate == null || candidate.AlreadyCarried || candidate.Weapon == null)
            {
                return false;
            }
            Reason blocker = candidate.Blocker != null && candidate.Blocker.IsWorldState
                ? candidate.Blocker
                : pawn.Plan == null ? null : pawn.Plan.ReasonFor(candidate.Weapon.Thing);
            if (blocker != null && blocker.IsWorldState)
            {
                reason = blocker;
                return false;
            }
            return true;
        }

        private static bool IsSidearmReady(PawnAnalysis pawn, SidearmCandidate candidate)
        {
            return pawn != null && candidate != null && !candidate.AlreadyCarried &&
                   candidate.Ready && candidate.Weapon != null &&
                   (pawn.Plan == null || pawn.Plan.ReasonFor(candidate.Weapon.Thing) == null);
        }

        private static string SidearmReason(PawnAnalysis pawn, SidearmCandidate candidate)
        {
            if (candidate == null || candidate.Weapon == null)
            {
                return null;
            }
            Reason reason = candidate.Blocker ??
                            (pawn.Plan == null ? null : pawn.Plan.ReasonFor(candidate.Weapon.Thing));
            return reason;
        }

        private static bool IsUsefulSidearmTwo(SidearmCandidate candidate, float threshold)
        {
            return PlanBuilder.IsUsefulSidearmTwo(candidate, threshold);
        }

        private static bool WaitsForHandType(PawnAnalysis pawn)
        {
            if (!pawn.RoleIsRanged.HasValue || pawn.Current == null || pawn.Current.def == null)
            {
                return false;
            }
            bool currentRanged = pawn.Current.def.IsRangedWeapon;
            bool currentMelee = pawn.Current.def.IsMeleeWeapon;
            if (!currentRanged && !currentMelee)
            {
                return false;
            }
            return currentRanged != pawn.RoleIsRanged.Value;
        }

        /// <summary>
        /// One status per colonist, read from the plan: why nothing happens (hold), what
        /// happens next (first step), or what keeps a slot empty or worse than it could be.
        /// </summary>
        private static string PawnStatus(PawnAnalysis pawn, out Color color)
        {
            PawnPlan plan = pawn.Plan;
            if (!pawn.Available)
            {
                color = ArmoryStyle.Dim;
                return pawn.UnavailableReason;
            }
            if (plan == null)
            {
                color = ArmoryStyle.Muted;
                return "Analysing";
            }

            PlanStep next = plan.Next;
            if (plan.Hold != null)
            {
                switch (plan.Hold.Code)
                {
                    case ReasonCode.PawnBusy:
                        color = ArmoryStyle.Action;
                        return plan.Hold.Text;
                    case ReasonCode.AutomationOff:
                        if (next == null)
                        {
                            break;
                        }
                        color = ArmoryStyle.Muted;
                        return "Automation off: " + StepStatus(pawn, next, out color);
                    case ReasonCode.ManualPause:
                    case ReasonCode.SimpleSidearmsForced:
                    case ReasonCode.Drafted:
                        color = ArmoryStyle.Warn;
                        return plan.Hold.Text;
                    default:
                        color = ArmoryStyle.Warn;
                        return plan.Hold.Text;
                }
            }

            if (next != null && next.Wait != null)
            {
                color = ArmoryStyle.Warn;
                return "Waiting: " + next.Wait.Text.ToLowerInvariant();
            }
            if (next != null)
            {
                return StepStatus(pawn, next, out color);
            }

            if (plan.Hand.Blocked != null && (pawn.Current == null || pawn.HandTypeMismatch))
            {
                color = ArmoryStyle.Warn;
                return "Primary blocked: " + plan.Hand.Blocked.Text;
            }
            if (pawn.Current == null)
            {
                color = ArmoryStyle.Warn;
                return "No primary weapon";
            }
            if (pawn.HandTypeMismatch)
            {
                color = ArmoryStyle.Warn;
                return "No " + (pawn.RoleIsRanged == true ? "ranged" : "melee") + " weapon";
            }
            if (pawn.DrawnSidearm)
            {
                color = ArmoryStyle.Action;
                return "Sidearm in hand";
            }
            if (pawn.SidearmState == null)
            {
                color = ArmoryStyle.Ok;
                return pawn.HandLocked ? "Equipped (bonded)" : "Primary equipped";
            }
            ArmorySettings settings = ArmoryMod.Settings;
            if (settings != null && !settings.manageSidearms)
            {
                color = ArmoryStyle.Muted;
                return "Sidearm management off";
            }
            if (HasDeferredExtraCleanup(pawn))
            {
                color = ArmoryStyle.Warn;
                return "Extra sidearms: keeper conflict";
            }
            if (pawn.BestCarriedSidearmOne == null)
            {
                color = ArmoryStyle.Warn;
                return plan.Sidearm1.Blocked != null ? "No usable backup" : "No backup";
            }
            if (pawn.BestCarriedSidearmTwo == null)
            {
                bool usable = plan.Sidearm2.Blocked != null;
                color = usable ? ArmoryStyle.Warn : ArmoryStyle.Muted;
                return usable ? "Situational blocked" : "No situational needed";
            }
            color = ArmoryStyle.Ok;
            return pawn.HandLocked ? "Equipped (bonded)" : "Fully equipped";
        }

        private static string StepStatus(PawnAnalysis pawn, PlanStep step, out Color color)
        {
            switch (step.Action)
            {
                case PlanAction.RestoreHand:
                    color = ArmoryStyle.Action;
                    return "Restoring primary";
                case PlanAction.EquipHand:
                    color = ArmoryStyle.Action;
                    if (pawn.HandTypeMismatch && pawn.RoleIsRanged.HasValue)
                    {
                        return "Switching to " + (pawn.RoleIsRanged.Value ? "ranged" : "melee");
                    }
                    return pawn.Current == null ? "Primary weapon available" : "Primary upgrade available";
                case PlanAction.DropSidearm:
                    color = ArmoryStyle.Warn;
                    return "Cleaning up sidearms";
                case PlanAction.AddSidearm:
                    color = ArmoryStyle.Action;
                    return step.Slot == WeaponSlot.Sidearm2 ? "Situational available" : "Backup available";
                case PlanAction.UpgradeSidearm:
                    color = ArmoryStyle.Action;
                    return step.Slot == WeaponSlot.Sidearm2
                        ? "Situational upgrade available"
                        : "Backup upgrade available";
                default:
                    color = ArmoryStyle.Muted;
                    return step.Action.ToString();
            }
        }

        private static bool IsSSRoleBlock(string blocker)
        {
            return !string.IsNullOrEmpty(blocker) &&
                   (blocker.StartsWith("Requires a ranged primary") ||
                    blocker.StartsWith("Requires a melee primary"));
        }

        private static string SidearmWaitReason(PawnAnalysis pawn)
        {
            if (pawn.SidearmState == null || !pawn.RoleIsRanged.HasValue)
            {
                return null;
            }
            if (pawn.Current == null)
            {
                return "No primary weapon yet; the sidearm waits until the colonist is armed.";
            }
            if (!WaitsForHandType(pawn))
            {
                return null;
            }

            return string.Format(
                "Waiting for Simple Sidearms to switch to a {0} primary before adding the {1} sidearm.",
                pawn.RoleIsRanged.Value ? "ranged" : "melee",
                pawn.RoleIsRanged.Value ? "melee" : "ranged");
        }
    }
}
