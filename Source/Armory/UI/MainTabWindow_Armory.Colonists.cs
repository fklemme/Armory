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
            DrawCell(hand, "Hand", TextAnchor.MiddleLeft, GameFont.Tiny, color);
            TooltipHandler.TipRegion(hand, "The weapon in hand.");
            if (showSidearms)
            {
                DrawCell(sidearmOne, "Sidearm 1", TextAnchor.MiddleLeft, GameFont.Tiny, color);
                TooltipHandler.TipRegion(sidearmOne,
                    "The opposite-type sidearm: a melee backup for shooters, a ranged one for melee fighters.");
                DrawCell(sidearmTwo, "Sidearm 2", TextAnchor.MiddleLeft, GameFont.Tiny, color);
                TooltipHandler.TipRegion(sidearmTwo,
                    "A ranged sidearm that covers a range the hand weapon handles badly.");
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
            ThingWithComps carried = slot == 1 ? pawn.BestCarriedBackup : pawn.BestCarriedSidearmTwo;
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
                return "No hand weapon equipped.";
            }
            if (pawn.DrawnSidearm && pawn.LogicalHand != null)
            {
                return string.Format("Sidearm in hand: {0}. {1}", pawn.DrawnSidearmName,
                    pawn.Plan != null && pawn.Plan.HasAction(PlanAction.RestoreHand)
                        ? "Armory will put " + pawn.LogicalHand.LabelCap + " back in hand."
                        : "Armory leaves it in hand for now.");
            }
            return string.Format("Equipped hand weapon: {0} (score {1:0}).", hand.LabelCap,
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
            ThingWithComps carried = slot == 1 ? pawn.BestCarriedBackup : pawn.BestCarriedSidearmTwo;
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
                ? "Extras are retained while the protected hand/sidearm choices conflict."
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
            if (pawn.BestCarriedBackup == null)
            {
                return "No Sidearm 1 carried. " + SlotPlanText(pawn.Plan == null ? null : pawn.Plan.Sidearm1);
            }
            return string.Format("Carried Sidearm 1: {0} (score {1:0}). {2}",
                text, pawn.BestCarriedBackupScore,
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
                return "No Sidearm 2 carried. " + SlotPlanText(pawn.Plan == null ? null : pawn.Plan.Sidearm2);
            }
            ArmorySettings settings = ArmoryMod.Settings;
            float threshold = settings == null ? 0.1f : settings.upgradeThreshold;
            string complement = string.IsNullOrEmpty(pawn.CarriedSidearmTwoText)
                ? "No useful range gap."
                : pawn.CarriedSidearmTwoText;
            bool useful = pawn.IsCarriedSidearmTwoUseful(threshold);
            bool held = pawn.DrawnSidearm && pawn.Current == pawn.BestCarriedSidearmTwo;
            return string.Format("Carried Sidearm 2: {0} (score {1:0}). {2}{3}{4}",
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
                    ? "This colonist's hand type is " + target +
                      ", but no ready " + target + " hand weapon is available yet. The current weapon is kept."
                    : string.Format(
                        "This colonist's hand type is {0}. Armory will switch from the current {1} weapon to {2} (score {3:0}).",
                        target,
                        pawn.Current != null && pawn.Current.def != null && pawn.Current.def.IsMeleeWeapon
                            ? "melee"
                            : "ranged",
                        top.Weapon.Label, top.Score);
            }
            if (top == null)
            {
                return "No usable hand candidate is currently available.";
            }
            if (pawn.HandBaselineScore <= 0.01f)
            {
                return string.Format(
                    "Best available: {0} (score {1:0}). The colonist has no hand weapon, so this would fill the empty slot.",
                    top.Weapon.Label, top.Score);
            }

            int percent = Mathf.RoundToInt(Mathf.Abs(top.Score / pawn.HandBaselineScore - 1f) * 100f);
            return string.Format("Best available: {0} (score {1:0}) is {2}% {3} than {4}.",
                top.Weapon.Label, top.Score, percent,
                top.Score >= pawn.HandBaselineScore ? "better" : "worse",
                pawn.HandBaselineWeapon == null
                    ? "the current hand weapon"
                    : pawn.HandBaselineWeapon.LabelCap);
        }

        private static bool IsDroppableBackup(ThingWithComps thing)
        {
            return Eligibility.IsDroppableSidearm(thing);
        }

        private static bool TryGetReplacementBackup(PawnAnalysis pawn, out float score)
        {
            ThingWithComps thing;
            return pawn.TryGetSidearmOneReplacement(out score, out thing);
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

            if (next != null)
            {
                return StepStatus(pawn, next, out color);
            }

            if (plan.Hand.Blocked != null && (pawn.Current == null || pawn.HandTypeMismatch))
            {
                color = ArmoryStyle.Warn;
                return "Hand blocked: " + plan.Hand.Blocked.Text;
            }
            if (pawn.Current == null)
            {
                color = ArmoryStyle.Warn;
                return "No hand weapon";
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
                return pawn.HandLocked ? "Equipped (hand locked)" : "Hand equipped";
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
            if (pawn.BestCarriedBackup == null)
            {
                color = ArmoryStyle.Warn;
                return plan.Sidearm1.Blocked != null ? "No usable Sidearm 1" : "No Sidearm 1";
            }
            if (pawn.BestCarriedSidearmTwo == null)
            {
                bool usable = plan.Sidearm2.Blocked != null;
                color = usable ? ArmoryStyle.Warn : ArmoryStyle.Muted;
                return usable ? "No usable Sidearm 2" : "No useful Sidearm 2";
            }
            color = ArmoryStyle.Ok;
            return pawn.HandLocked ? "Equipped (hand locked)" : "Fully equipped";
        }

        private static string StepStatus(PawnAnalysis pawn, PlanStep step, out Color color)
        {
            switch (step.Action)
            {
                case PlanAction.RestoreHand:
                    color = ArmoryStyle.Action;
                    return "Restoring hand";
                case PlanAction.EquipHand:
                    color = ArmoryStyle.Action;
                    if (pawn.HandTypeMismatch && pawn.RoleIsRanged.HasValue)
                    {
                        return "Switching to " + (pawn.RoleIsRanged.Value ? "ranged" : "melee");
                    }
                    return pawn.Current == null ? "Hand weapon available" : "Hand upgrade available";
                case PlanAction.DropSidearm:
                    color = ArmoryStyle.Warn;
                    return "Cleaning up sidearms";
                case PlanAction.AddSidearm:
                    color = ArmoryStyle.Action;
                    return step.Slot == WeaponSlot.Sidearm2 ? "Sidearm 2 available" : "Sidearm 1 available";
                case PlanAction.UpgradeSidearm:
                    color = ArmoryStyle.Action;
                    return step.Slot == WeaponSlot.Sidearm2
                        ? "Sidearm 2 upgrade available"
                        : "Sidearm 1 upgrade available";
                default:
                    color = ArmoryStyle.Muted;
                    return step.Action.ToString();
            }
        }

        // ---------------------------------------------------------------- Detail

        private void DrawPawnDetail(Rect rect, PawnAnalysis pawn)
        {
            float y = rect.y;

            // Header: name, then hand type and range role with their buttons.
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(rect.x, y, rect.width - 260f, 32f), pawn.Pawn.LabelShort);
            Text.Font = GameFont.Small;
            float buttonX = rect.xMax;
            if (pawn.RoleIsRanged == true)
            {
                buttonX -= 124f;
                Rect roleButton = new Rect(buttonX, y + 4f, 124f, 24f);
                if (Widgets.ButtonText(roleButton, "Range: " + CombatScoring.Label(pawn.CombatRole)))
                {
                    OpenCombatRoleMenu(pawn);
                }
                TooltipHandler.TipRegion(roleButton,
                    "Preferred engagement distance (" + (pawn.RoleOverridden ? "manual" : "automatic") +
                    ", ~" + pawn.PreferredRange + " tiles). Automatic uses the accuracy curve, skill and genes.");
                buttonX -= 6f;
            }
            if (!pawn.HandTypeFromSimpleSidearms)
            {
                buttonX -= 124f;
                Rect typeButton = new Rect(buttonX, y + 4f, 124f, 24f);
                if (Widgets.ButtonText(typeButton, "Type: " + HandTypeLabel(pawn).CapitalizeFirst()))
                {
                    OpenHandTypeMenu(pawn);
                }
                TooltipHandler.TipRegion(typeButton,
                    "Choose this colonist's hand type. Auto respects a bonded weapon, then a worn shield belt, Brawler, the higher Shooting/Melee passion and finally skill; melee needs a 3-level advantage, otherwise ranged is the default. Your manual choice always wins.");
            }
            y += 32f;

            Rect subtitle = new Rect(rect.x, y, rect.width, 22f);
            DrawCell(subtitle, SubtitleText(pawn), TextAnchor.MiddleLeft, GameFont.Small, ArmoryStyle.Muted);
            TipCell(subtitle, SubtitleTooltip(pawn));
            y += 28f;

            // What Armory does next, or why it does nothing.
            Color bannerColor;
            string banner = BannerText(pawn, out bannerColor);
            Rect bannerRect = new Rect(rect.x, y, rect.width, 32f);
            ArmoryStyle.Banner(bannerRect, bannerColor);
            DrawCell(new Rect(bannerRect.x + 14f, bannerRect.y, bannerRect.width - 20f, bannerRect.height),
                banner, TextAnchor.MiddleLeft, GameFont.Small, ArmoryStyle.Body);
            TipCell(bannerRect, banner);
            y += 38f;

            // Only what needs attention; nothing here for a settled colonist.
            List<KeyValuePair<string, Color>> notes = BuildNotes(pawn);
            for (int i = 0; i < notes.Count; i++)
            {
                Rect note = new Rect(rect.x, y, rect.width, 22f);
                DrawCell(note, notes[i].Key, TextAnchor.MiddleLeft, GameFont.Small, notes[i].Value);
                TipCell(note, notes[i].Key);
                y += 22f;
            }
            if (notes.Count > 0)
            {
                y += 6f;
            }

            // One card per slot; the selected card's candidates are listed below.
            bool sidearms = pawn.SidearmState != null;
            if (!sidearms)
            {
                detailSlot = WeaponSlot.Hand;
            }
            float cardWidth = (rect.width - 16f) / 3f;
            for (int slot = 0; slot < 3; slot++)
            {
                Rect card = new Rect(rect.x + slot * (cardWidth + 8f), y, cardWidth, SlotCardHeight);
                if (DrawSlotCard(card, pawn, (WeaponSlot)slot) && (slot == 0 || sidearms))
                {
                    detailSlot = (WeaponSlot)slot;
                    selectedCandidate = -1;
                    pawnDetailScroll = Vector2.zero;
                }
            }
            y += SlotCardHeight + 10f;

            string tableTip;
            string tableTitle = CandidateTitle(pawn, out tableTip);
            ArmoryStyle.SectionBar(new Rect(rect.x, y, rect.width, ArmoryStyle.BarHeight), tableTitle, tableTip);
            y += ArmoryStyle.BarHeight + 2f;

            Rect scrollRect = new Rect(rect.x, y, rect.width, Mathf.Max(40f, rect.yMax - y));
            float width = scrollRect.width - 16f;
            Widgets.BeginScrollView(scrollRect, ref pawnDetailScroll,
                new Rect(0f, 0f, width, pawnDetailContentHeight));
            float cursor = 0f;
            switch (detailSlot)
            {
                case WeaponSlot.Sidearm1:
                    DrawSidearmOneTable(ref cursor, width, pawn);
                    break;
                case WeaponSlot.Sidearm2:
                    DrawSidearmTwoTable(ref cursor, width, pawn);
                    break;
                default:
                    DrawHandTable(ref cursor, width, pawn);
                    break;
            }
            Widgets.EndScrollView();
            // The content is measured while drawing and used for the next frame's view rect.
            pawnDetailContentHeight = cursor + 8f;
        }

        private static string HandTypeLabel(PawnAnalysis pawn)
        {
            return pawn.RoleIsRanged.HasValue
                ? (pawn.RoleIsRanged.Value ? "ranged" : "melee")
                : "not set";
        }

        private static string SubtitleText(PawnAnalysis pawn)
        {
            string text = HandTypeLabel(pawn).CapitalizeFirst() + " hand";
            if (pawn.HandTypeFromSimpleSidearms)
            {
                text += " (from Simple Sidearms)";
            }
            else if (pawn.HandTypeOverride != HandType.Auto)
            {
                text += " (manual)";
            }
            if (pawn.RoleIsRanged == true)
            {
                text += string.Format("  ·  {0}, prefers ~{1} tiles", CombatScoring.Label(pawn.CombatRole),
                    pawn.PreferredRange);
            }
            ThingWithComps hand = pawn.LogicalHand ?? pawn.Current;
            if (hand != null)
            {
                text += string.Format("  ·  hand score {0:0}", pawn.HandBaselineScore);
            }
            return text;
        }

        private static string SubtitleTooltip(PawnAnalysis pawn)
        {
            string text = "Hand type source: " +
                          (string.IsNullOrEmpty(pawn.RoleSource) ? "automatic" : pawn.RoleSource) + ".";
            if (pawn.SidearmState != null)
            {
                text += "\nSimple Sidearms " + pawn.SidearmState.Summary().Replace(" | ", "\n") + ".";
            }
            if (pawn.Sidearms.Count > 0)
            {
                text += "\nCarried: " + pawn.SidearmText + ".";
            }
            return text;
        }

        /// <summary>
        /// One sentence for the plan banner: why Armory holds, the next step, or the slot
        /// state when there is nothing to do. The colour carries the same meaning as the
        /// status dot in the list.
        /// </summary>
        private static string BannerText(PawnAnalysis pawn, out Color color)
        {
            if (!pawn.Available)
            {
                color = ArmoryStyle.Dim;
                return "Unavailable: " + pawn.UnavailableReason + ". Shown for reference.";
            }
            PawnPlan plan = pawn.Plan;
            if (plan == null)
            {
                color = ArmoryStyle.Muted;
                return "Analysing...";
            }
            string status = PawnStatus(pawn, out color);
            if (plan.Hold != null)
            {
                if (plan.Hold.Code == ReasonCode.AutomationOff && plan.Next != null)
                {
                    return "Automation is off. Armory would " + StepVerb(plan.Next) + ".";
                }
                return "Not acting: " + plan.Hold.Text + ".";
            }
            if (plan.Next != null)
            {
                string detail = string.IsNullOrEmpty(plan.Next.Detail) ? string.Empty : " (" + plan.Next.Detail + ")";
                return "Next: " + StepVerb(plan.Next) + detail + ".";
            }
            if (status == "Fully equipped")
            {
                return "Fully equipped. Nothing to do.";
            }
            if (pawn.HandLocked && plan.Hand.Step == null && !WaitsForHandType(pawn))
            {
                return status == "Equipped (hand locked)"
                    ? "Fully equipped. The bonded weapon stays in hand."
                    : status + ". The bonded weapon stays in hand.";
            }
            SlotPlan blocked = !string.IsNullOrEmpty(status) && status.Contains("Sidearm 1") ? plan.Sidearm1
                : !string.IsNullOrEmpty(status) && status.Contains("Sidearm 2") ? plan.Sidearm2
                : null;
            string detailText = blocked == null ? string.Empty : SlotPlanText(blocked);
            return string.IsNullOrEmpty(detailText) ? status + "." : status + ". " + detailText;
        }

        private static List<KeyValuePair<string, Color>> BuildNotes(PawnAnalysis pawn)
        {
            List<KeyValuePair<string, Color>> notes = new List<KeyValuePair<string, Color>>();
            if (!pawn.Available)
            {
                return notes;
            }
            if (pawn.HandTypeMismatch && pawn.RoleIsRanged.HasValue)
            {
                string from = pawn.Current != null && pawn.Current.def != null && pawn.Current.def.IsMeleeWeapon
                    ? "melee"
                    : "ranged";
                string to = pawn.RoleIsRanged.Value ? "ranged" : "melee";
                notes.Add(Note(pawn.TopReady == null
                    ? string.Format("Hand type is {0}, but no {0} weapon is available; keeping the {1} weapon.", to, from)
                    : string.Format("Hand type is {0}: switching from the {1} weapon.", to, from), ArmoryStyle.Warn));
            }
            if (pawn.DrawnSidearm && pawn.LogicalHand != null)
            {
                notes.Add(Note(HandTooltip(pawn), ArmoryStyle.Action));
            }
            if (SimpleSidearmsAdapter.Active && pawn.SidearmState == null)
            {
                notes.Add(Note("Simple Sidearms has no data for this colonist; sidearm slots are not managed.",
                    ArmoryStyle.Muted));
            }
            if (pawn.HandLocked && pawn.SidearmState != null && WaitsForHandType(pawn))
            {
                notes.Add(Note("Bonded weapon in hand: the hand stays; sidearms wait for the hand type to match.",
                    ArmoryStyle.Warn));
            }
            else if (!pawn.HandLocked && pawn.Pawn.equipment != null && pawn.Pawn.equipment.bondedWeapon != null &&
                     pawn.Pawn.equipment.bondedWeapon != pawn.Pawn.equipment.Primary)
            {
                notes.Add(Note("Bonded persona weapon not in hand: another weapon may cause a mood penalty.",
                    ArmoryStyle.Warn));
            }
            bool vetoHold = pawn.Plan != null && pawn.Plan.Hold != null &&
                            pawn.Plan.Hold.Code == ReasonCode.SimpleSidearmsForced;
            if (pawn.SidearmState != null && pawn.SidearmState.AutomationVeto &&
                SimpleSidearmsAdapter.RespectEnabled && !vetoHold)
            {
                notes.Add(Note("Simple Sidearms: " + pawn.SidearmState.VetoReason +
                               ". Armory will not change the hand weapon.", ArmoryStyle.Warn));
            }
            if (pawn.SidearmState != null)
            {
                int extras = SidearmOneExtraCount(pawn) + SidearmTwoExtraCount(pawn);
                if (extras > 0)
                {
                    notes.Add(Note(string.Format("Carries {0} extra sidearm{1}. {2}", extras,
                            extras == 1 ? string.Empty : "s", ExtraCleanupText(pawn)),
                        HasDeferredExtraCleanup(pawn) ? ArmoryStyle.Warn : ArmoryStyle.Muted));
                }
                string wait = SidearmWaitReason(pawn);
                if (wait != null)
                {
                    notes.Add(Note(wait, ArmoryStyle.Warn));
                }
                if (ArmoryMod.Settings != null && !ArmoryMod.Settings.manageSidearms)
                {
                    notes.Add(Note("Sidearm management is off (Settings > Armory).", ArmoryStyle.Muted));
                }
            }
            return notes;
        }

        private static KeyValuePair<string, Color> Note(string text, Color color)
        {
            return new KeyValuePair<string, Color>(text, color);
        }

        // ----------------------------------------------------------------- Cards

        /// <summary>Draws one slot card; returns true when it was clicked.</summary>
        private bool DrawSlotCard(Rect rect, PawnAnalysis pawn, WeaponSlot slot)
        {
            bool selected = detailSlot == slot;
            Widgets.DrawBoxSolid(rect, ArmoryStyle.Card);
            ArmoryStyle.Border(rect, selected ? ArmoryStyle.Action : ArmoryStyle.Rule);
            if (!selected)
            {
                Widgets.DrawHighlightIfMouseover(rect);
            }

            string title;
            string weapon;
            Color weaponColor;
            string detail;
            Color detailColor;
            string status;
            Color statusColor;
            string tooltip;
            CardContent(pawn, slot, out title, out weapon, out weaponColor, out detail, out detailColor,
                out status, out statusColor, out tooltip);

            Rect inner = rect.ContractedBy(8f);
            DrawCell(new Rect(inner.x, inner.y, inner.width, 16f), title, TextAnchor.MiddleLeft,
                GameFont.Tiny, selected ? ArmoryStyle.Action : ArmoryStyle.ColumnHeader);
            DrawCell(new Rect(inner.x, inner.y + 15f, inner.width, 22f), weapon, TextAnchor.MiddleLeft,
                GameFont.Small, pawn.Available ? weaponColor : ArmoryStyle.Dim);
            DrawCell(new Rect(inner.x, inner.y + 36f, inner.width, 20f), detail, TextAnchor.MiddleLeft,
                GameFont.Small, detailColor);
            DrawCell(new Rect(inner.x, inner.y + 56f, inner.width, 20f), status, TextAnchor.MiddleLeft,
                GameFont.Small, pawn.Available ? statusColor : ArmoryStyle.Dim);
            TipCell(rect, tooltip);
            return Widgets.ButtonInvisible(rect);
        }

        private static void CardContent(PawnAnalysis pawn, WeaponSlot slot, out string title,
            out string weapon, out Color weaponColor, out string detail, out Color detailColor,
            out string status, out Color statusColor, out string tooltip)
        {
            detailColor = ArmoryStyle.Muted;
            weaponColor = ArmoryStyle.Body;
            statusColor = ArmoryStyle.Muted;
            PawnPlan plan = pawn.Plan;

            if (slot == WeaponSlot.Hand)
            {
                title = "HAND  ·  " + HandTypeLabel(pawn).ToUpperInvariant();
                ThingWithComps hand = pawn.LogicalHand ?? pawn.Current;
                weapon = hand == null ? "Unarmed" : hand.LabelCap;
                weaponColor = hand == null ? ArmoryStyle.Warn : ArmoryStyle.Body;
                detail = hand == null
                    ? "no hand weapon"
                    : pawn.DrawnSidearm && pawn.LogicalHand != null
                        ? "sidearm drawn: " + pawn.DrawnSidearmName
                        : string.Format("score {0:0}", pawn.HandBaselineScore);
                tooltip = DeltaTooltip(pawn, pawn.TopReady);
                SlotPlan handPlan = plan == null ? null : plan.Hand;
                if (handPlan != null && handPlan.Step != null)
                {
                    status = "> " + StepVerb(handPlan.Step);
                    statusColor = ArmoryStyle.Action;
                }
                else if (pawn.HandLocked)
                {
                    status = "locked: bonded weapon";
                }
                else if (handPlan != null && handPlan.Blocked != null && (hand == null || pawn.HandTypeMismatch))
                {
                    status = "best blocked: " + handPlan.Blocked.Text;
                    statusColor = ArmoryStyle.Warn;
                }
                else if (pawn.TopReady != null && hand != null && !pawn.HandTypeMismatch)
                {
                    float delta = pawn.TopReadyDeltaPct;
                    int percent = Mathf.Max(1, Mathf.RoundToInt(Mathf.Abs(delta) * 100f));
                    status = delta > 0f
                        ? "best loose option " + percent + "% better"
                        : "best loose option " + percent + "% worse";
                    statusColor = delta > 0f ? ArmoryStyle.Muted : ArmoryStyle.Ok;
                }
                else
                {
                    status = hand == null ? "no usable weapon" : "no alternatives";
                    statusColor = hand == null ? ArmoryStyle.Warn : ArmoryStyle.Ok;
                }
                return;
            }

            bool one = slot == WeaponSlot.Sidearm1;
            string opposite = pawn.RoleIsRanged.HasValue
                ? (pawn.RoleIsRanged.Value ? "MELEE" : "RANGED")
                : "OPPOSITE TYPE";
            title = one ? "SIDEARM 1  ·  " + opposite : "SIDEARM 2  ·  RANGED GAP";
            if (pawn.SidearmState == null)
            {
                weapon = "-";
                weaponColor = ArmoryStyle.Dim;
                detail = string.Empty;
                status = SimpleSidearmsAdapter.Active ? "no Simple Sidearms data" : "requires Simple Sidearms";
                tooltip = one
                    ? "Sidearm slots are managed through Simple Sidearms."
                    : "Sidearm slots are managed through Simple Sidearms.";
                return;
            }

            ThingWithComps carried = one ? pawn.BestCarriedBackup : pawn.BestCarriedSidearmTwo;
            SlotPlan slotPlan = plan == null ? null : one ? plan.Sidearm1 : plan.Sidearm2;
            if (carried == null)
            {
                weapon = "Empty";
                weaponColor = ArmoryStyle.Muted;
                detail = !one && pawn.BestCarriedBackup == null ? "waits for Sidearm 1" : string.Empty;
            }
            else
            {
                bool usable = IsCarriedUsable(pawn.Pawn, carried);
                weapon = usable ? carried.LabelCap : carried.LabelCap + " (unusable)";
                weaponColor = usable ? ArmoryStyle.Body : ArmoryStyle.Warn;
                if (one)
                {
                    detail = string.Format("score {0:0}", pawn.BestCarriedBackupScore);
                }
                else if (pawn.CarriedSidearmTwoBand.HasValue)
                {
                    detail = string.Format("covers {0} range  ·  +{1:0}%",
                        SidearmCoverageModel.BandLabel(pawn.CarriedSidearmTwoBand.Value).ToLowerInvariant(),
                        pawn.CarriedSidearmTwoGain * 100f);
                }
                else
                {
                    detail = "no useful range gap";
                    detailColor = ArmoryStyle.Warn;
                }
                int extras = one ? SidearmOneExtraCount(pawn) : SidearmTwoExtraCount(pawn);
                if (extras > 0)
                {
                    detail += "  ·  +" + extras + " extra";
                }
            }

            tooltip = one ? SidearmOneTooltip(pawn, weapon) : SidearmTwoTooltip(pawn, weapon);
            if (slotPlan != null && slotPlan.Step != null)
            {
                status = "> " + StepVerb(slotPlan.Step);
                statusColor = slotPlan.Step.Action == PlanAction.DropSidearm ? ArmoryStyle.Warn : ArmoryStyle.Action;
            }
            else if (slotPlan != null && slotPlan.Blocked != null)
            {
                status = (carried == null ? "best blocked: " : "upgrade blocked: ") + slotPlan.Blocked.Text;
                statusColor = carried == null ? ArmoryStyle.Warn : ArmoryStyle.Muted;
            }
            else if (slotPlan != null && !string.IsNullOrEmpty(slotPlan.Note))
            {
                status = slotPlan.Note;
                statusColor = ArmoryStyle.Muted;
            }
            else if (carried != null)
            {
                status = "ok";
                statusColor = ArmoryStyle.Ok;
            }
            else
            {
                status = one ? "no candidates" : "no useful candidate";
            }
        }

        // ---------------------------------------------------------------- Tables

        private string CandidateTitle(PawnAnalysis pawn, out string tooltip)
        {
            bool manage = ArmoryMod.Settings == null || ArmoryMod.Settings.manageSidearms;
            bool replaceWorse = manage && (ArmoryMod.Settings == null || ArmoryMod.Settings.replaceWorseSidearms);
            switch (detailSlot)
            {
                case WeaponSlot.Sidearm1:
                    string type = pawn.RoleIsRanged.HasValue
                        ? (pawn.RoleIsRanged.Value ? "melee" : "ranged")
                        : "opposite type";
                    tooltip = !manage
                        ? "Sidearm management is off (Settings > Armory)."
                        : "Armory keeps one " + type + " sidearm. " + (replaceWorse
                            ? "It is replaced when a clearly better one is available."
                            : "New sidearms are added but never upgraded.");
                    return "Sidearm 1 candidates (" + type + ")";
                case WeaponSlot.Sidearm2:
                    tooltip = "Sidearm 2 is a ranged weapon that covers a range band the hand and Sidearm 1 handle badly. Gain is the improvement in that band.";
                    return "Sidearm 2 candidates (ranged gap)";
                default:
                    tooltip = "Loose weapons ranked by combat score for this colonist. Click a row for the score breakdown.";
                    return "Hand candidates (" + HandTypeLabel(pawn) + ")";
            }
        }

        private static void DrawTableHeader(float cursor, float width, string third, string fourth)
        {
            Color color = ArmoryStyle.ColumnHeader;
            DrawCell(new Rect(32f, cursor, Mathf.Max(40f, width - 332f), 18f), "Weapon",
                TextAnchor.MiddleLeft, GameFont.Tiny, color);
            DrawCell(new Rect(width - 292f, cursor, 170f, 18f), "Status", TextAnchor.MiddleLeft,
                GameFont.Tiny, color);
            DrawCell(new Rect(width - 122f, cursor, 48f, 18f), third, TextAnchor.MiddleRight,
                GameFont.Tiny, color);
            if (fourth != null)
            {
                DrawCell(new Rect(width - 70f, cursor, 66f, 18f), fourth, TextAnchor.MiddleRight,
                    GameFont.Tiny, color);
            }
        }

        /// <summary>One candidate row with the shared column layout.</summary>
        private static void DrawCandidateRow(float cursor, float width, int index, string label,
            string status, Color statusColor, string statusTip, string third, string thirdTip,
            string fourth, string fourthTip)
        {
            DrawCell(new Rect(0f, cursor, 26f, ArmoryStyle.RowHeight), (index + 1) + ".",
                TextAnchor.MiddleRight, GameFont.Small, ArmoryStyle.Muted);
            Rect labelRect = new Rect(32f, cursor, Mathf.Max(40f, width - 332f), ArmoryStyle.RowHeight);
            DrawCell(labelRect, label, TextAnchor.MiddleLeft, GameFont.Small, ArmoryStyle.Body);
            TipCell(labelRect, label);
            Rect statusRect = new Rect(width - 292f, cursor, 170f, ArmoryStyle.RowHeight);
            DrawCell(statusRect, status, TextAnchor.MiddleLeft, GameFont.Small, statusColor);
            TipCell(statusRect, statusTip ?? status);
            Rect thirdRect = new Rect(width - 122f, cursor, 48f, ArmoryStyle.RowHeight);
            DrawCell(thirdRect, third, TextAnchor.MiddleRight, GameFont.Small, ArmoryStyle.Body);
            TipCell(thirdRect, thirdTip);
            if (fourth != null)
            {
                Rect fourthRect = new Rect(width - 70f, cursor, 66f, ArmoryStyle.RowHeight);
                DrawCell(fourthRect, fourth, TextAnchor.MiddleRight, GameFont.Small, ArmoryStyle.Body);
                TipCell(fourthRect, fourthTip);
            }
        }

        private static void DrawMoreLine(ref float cursor, float width, int more)
        {
            if (more <= 0)
            {
                return;
            }
            DrawCell(new Rect(32f, cursor, width - 32f, 20f),
                string.Format("{0} more (limit in Settings > Armory)", more),
                TextAnchor.MiddleLeft, GameFont.Tiny, ArmoryStyle.Muted);
            cursor += 20f;
        }

        private static void DrawEmptyLine(ref float cursor, float width, string text)
        {
            DrawCell(new Rect(4f, cursor, width - 8f, 22f), text, TextAnchor.MiddleLeft,
                GameFont.Small, ArmoryStyle.Muted);
            cursor += 24f;
        }

        private void DrawHandTable(ref float cursor, float width, PawnAnalysis pawn)
        {
            visibleRanked.Clear();
            bool showBlocked = ArmoryMod.Settings == null || ArmoryMod.Settings.showBlocked || !pawn.Available;
            for (int i = 0; i < pawn.Ranked.Count; i++)
            {
                if (showBlocked || pawn.Ranked[i].Ready)
                {
                    visibleRanked.Add(pawn.Ranked[i]);
                }
            }
            int configuredLimit = ArmoryMod.Settings == null ? 15 : ArmoryMod.Settings.EffectiveMaxCandidates;
            int limit = Mathf.Min(visibleRanked.Count, Mathf.Max(1, configuredLimit));
            if (selectedCandidate >= limit)
            {
                selectedCandidate = -1;
            }

            PawnFitContext ledgerContext = null;
            for (int i = 0; i < limit; i++)
            {
                Candidate candidate = visibleRanked[i];
                if (candidate.Ledger == null)
                {
                    if (ledgerContext == null)
                    {
                        ledgerContext = PawnFitContext.Create(pawn.Pawn);
                    }
                    string ledger;
                    CombatScoring.Compute(ledgerContext, candidate.Weapon.Thing, out ledger);
                    candidate.Ledger = ledger;
                }
            }

            if (limit == 0)
            {
                DrawEmptyLine(ref cursor, width, "No hand-slot weapons on this map.");
            }
            else
            {
                DrawTableHeader(cursor, width, "Score", "vs hand");
                cursor += 20f;
            }

            string deltaTip = pawn.HandTypeMismatch
                ? "This candidate is the chosen hand type; the equipped weapon is the other type."
                : pawn.HandBaselineScore <= 0.01f
                    ? "The colonist has no hand weapon; this would fill the empty slot."
                    : "Compared with the current hand weapon. Negative means the current weapon is better.";
            for (int i = 0; i < limit; i++)
            {
                Candidate candidate = visibleRanked[i];
                Rect row = new Rect(0f, cursor, width, ArmoryStyle.RowHeight);
                if (selectedCandidate == i)
                {
                    Widgets.DrawBoxSolid(row, ArmoryStyle.Selected);
                }
                else
                {
                    Widgets.DrawHighlightIfMouseover(row);
                }
                if (Widgets.ButtonInvisible(row))
                {
                    selectedCandidate = selectedCandidate == i ? -1 : i;
                }
                string reason;
                bool ready = IsHandReady(pawn, candidate, out reason);
                bool planned = pawn.Plan != null && pawn.Plan.Hand.Step != null &&
                               pawn.Plan.Hand.Step.Target == candidate.Weapon.Thing;
                string status = planned ? "Planned" : ready ? "Can equip" : reason;
                Color statusColor = planned ? ArmoryStyle.Action
                    : ready ? ArmoryStyle.Ok
                    : candidate.Hard ? ArmoryStyle.Bad : ArmoryStyle.Warn;
                DrawCandidateRow(cursor, width, i, candidate.Weapon.Label, status, statusColor, null,
                    candidate.Score.ToString("0"), "Combat score for this colonist.",
                    pawn.HandTypeMismatch ? "switch" : FormatPct(pawn.DeltaPct(candidate)), deltaTip);
                cursor += ArmoryStyle.RowHeight;
                if (selectedCandidate == i)
                {
                    DrawLedger(ref cursor, width, pawn, candidate);
                }
            }
            DrawMoreLine(ref cursor, width, visibleRanked.Count - limit);

            if (pawn.Incompatible.Count > 0)
            {
                cursor += 8f;
                Rect toggle = new Rect(0f, cursor, width, 22f);
                Widgets.DrawHighlightIfMouseover(toggle);
                DrawCell(toggle, (showIncompatible ? "[-] " : "[+] ") + "Cannot equip (" +
                        pawn.Incompatible.Count + ")", TextAnchor.MiddleLeft, GameFont.Small,
                    ArmoryStyle.Muted);
                TipCell(toggle, "Weapons this colonist can never use here: biocoded to someone else, wrong genes, ideology and similar.");
                if (Widgets.ButtonInvisible(toggle))
                {
                    showIncompatible = !showIncompatible;
                }
                cursor += 24f;
                if (showIncompatible)
                {
                    int count = Mathf.Min(pawn.Incompatible.Count, 40);
                    for (int i = 0; i < count; i++)
                    {
                        Candidate blocked = pawn.Incompatible[i];
                        DrawCell(new Rect(32f, cursor, Mathf.Max(40f, width - 332f), 22f),
                            blocked.Weapon.Label, TextAnchor.MiddleLeft, GameFont.Small, ArmoryStyle.Muted);
                        Rect reasonRect = new Rect(width - 292f, cursor, 288f, 22f);
                        DrawCell(reasonRect, blocked.Blocker, TextAnchor.MiddleLeft, GameFont.Small,
                            ArmoryStyle.Bad);
                        TipCell(reasonRect, blocked.Blocker);
                        cursor += 22f;
                    }
                }
            }
        }

        private void DrawSidearmOneTable(ref float cursor, float width, PawnAnalysis pawn)
        {
            float threshold = ArmoryMod.Settings == null ? 0.10f : ArmoryMod.Settings.upgradeThreshold;
            float worstBackup;
            bool hasReplacementBackup = TryGetReplacementBackup(pawn, out worstBackup);
            float backupMinimum = Mathf.Max(worstBackup, 0.01f) * (1f + threshold);
            int limit = Mathf.Min(pawn.SidearmCandidates.Count, SidearmDisplayLimit);
            bool manage = ArmoryMod.Settings == null || ArmoryMod.Settings.manageSidearms;
            bool replaceWorse = manage && (ArmoryMod.Settings == null || ArmoryMod.Settings.replaceWorseSidearms);

            if (pawn.SidearmCandidates.Count == 0)
            {
                DrawEmptyLine(ref cursor, width, !SimpleSidearmsAdapter.CanCheckSidearms
                    ? "Simple Sidearms checks are unavailable; candidates cannot be evaluated."
                    : "No loose " + (pawn.RoleIsRanged == false ? "ranged" : "melee") + " weapons on this map.");
                return;
            }
            DrawTableHeader(cursor, width, "Score", null);
            cursor += 20f;

            for (int i = 0; i < limit; i++)
            {
                SidearmCandidate candidate = pawn.SidearmCandidates[i];
                string worldReason = null;
                bool worldBlocked = (candidate.Ready || candidate.UpgradeAfterDrop) &&
                                    !IsSidearmWorldReady(pawn, candidate, out worldReason);
                bool upgrade = manage && hasReplacementBackup && replaceWorse &&
                               !candidate.AlreadyCarried && candidate.SlotScore > backupMinimum &&
                               (candidate.Ready || candidate.UpgradeAfterDrop) && !worldBlocked;
                bool suppressed = upgrade && ArmoryPlanner.IsUpgradeSuppressed(pawn.Pawn, candidate.Weapon.Thing);
                upgrade &= !suppressed;
                string status;
                Color statusColor;
                if (candidate.AlreadyCarried)
                {
                    status = "Carried";
                    statusColor = ArmoryStyle.Ok;
                }
                else if (suppressed)
                {
                    status = "Recent upgrade failed";
                    statusColor = ArmoryStyle.Warn;
                }
                else if (worldBlocked)
                {
                    status = worldReason;
                    statusColor = ArmoryStyle.Warn;
                }
                else if (upgrade)
                {
                    status = candidate.Ready ? "Upgrade" : "Upgrade, replaces current";
                    statusColor = ArmoryStyle.Action;
                }
                else if (candidate.Ready)
                {
                    status = "Can equip";
                    statusColor = ArmoryStyle.Ok;
                }
                else
                {
                    status = candidate.Blocker;
                    statusColor = ArmoryStyle.Warn;
                }
                DrawCandidateRow(cursor, width, i, candidate.Weapon.Label, status, statusColor, null,
                    candidate.SlotScore.ToString("0"), "Combat score for this colonist.", null, null);
                cursor += ArmoryStyle.RowHeight;
            }
            DrawMoreLine(ref cursor, width, pawn.SidearmCandidates.Count - limit);
        }

        private void DrawSidearmTwoTable(ref float cursor, float width, PawnAnalysis pawn)
        {
            if (pawn.BestCarriedBackup == null)
            {
                DrawEmptyLine(ref cursor, width, "Sidearm 2 waits until Sidearm 1 is carried.");
                return;
            }
            int limit = Mathf.Min(pawn.SidearmTwoCandidates.Count, SidearmDisplayLimit);
            if (limit == 0)
            {
                DrawEmptyLine(ref cursor, width, "No loose ranged weapons that could fill a range gap.");
                return;
            }
            bool manage = ArmoryMod.Settings == null || ArmoryMod.Settings.manageSidearms;
            bool replaceWorse = manage && (ArmoryMod.Settings == null || ArmoryMod.Settings.replaceWorseSidearms);
            float threshold = ArmoryMod.Settings == null ? 0.1f : ArmoryMod.Settings.upgradeThreshold;
            DrawTableHeader(cursor, width, "Gain", null);
            cursor += 20f;

            for (int i = 0; i < limit; i++)
            {
                SidearmCandidate candidate = pawn.SidearmTwoCandidates[i];
                bool useful = IsUsefulSidearmTwo(candidate, threshold);
                string worldReason = null;
                bool worldBlocked = (candidate.Ready || candidate.UpgradeAfterDrop) &&
                                    !IsSidearmWorldReady(pawn, candidate, out worldReason);
                bool upgrade = manage && pawn.BestCarriedSidearmTwo != null &&
                               IsDroppableBackup(pawn.BestCarriedSidearmTwo) && replaceWorse && useful &&
                               (candidate.Ready || candidate.UpgradeAfterDrop) && !worldBlocked &&
                               candidate.SlotScore > Mathf.Max(pawn.CarriedSidearmTwoCoverage, 0.01f) *
                               (1f + threshold);
                bool suppressed = upgrade && ArmoryPlanner.IsUpgradeSuppressed(pawn.Pawn, candidate.Weapon.Thing);
                upgrade &= !suppressed;
                string status;
                string statusTip;
                Color statusColor;
                if (candidate.AlreadyCarried)
                {
                    status = "Carried";
                    statusTip = null;
                    statusColor = ArmoryStyle.Ok;
                }
                else if (suppressed)
                {
                    status = "Recent upgrade failed";
                    statusTip = "A recent drop-first upgrade failed. Automatic retries for this weapon are temporarily paused.";
                    statusColor = ArmoryStyle.Warn;
                }
                else if (!useful)
                {
                    bool lowGain = candidate.ComplementBand.HasValue;
                    status = lowGain ? "Low gain" : "No useful gap";
                    statusTip = lowGain
                        ? string.Format("Only {0} better in the {1} band, below the {2} minimum upgrade gain.",
                            FormatPct(candidate.ComplementGain),
                            SidearmCoverageModel.BandLabel(candidate.ComplementBand.Value),
                            FormatPct(threshold))
                        : "It does not close a gap between the Hand and Sidearm 1 range profiles.";
                    statusColor = ArmoryStyle.Muted;
                }
                else if (worldBlocked)
                {
                    status = worldReason;
                    statusTip = worldReason;
                    statusColor = ArmoryStyle.Warn;
                }
                else if (upgrade)
                {
                    status = candidate.Ready ? "Upgrade" : "Upgrade, replaces current";
                    statusTip = "Better range coverage than the carried Sidearm 2.";
                    statusColor = ArmoryStyle.Action;
                }
                else if (candidate.Ready)
                {
                    status = "Can equip";
                    statusTip = "Simple Sidearms allows this weapon in the Sidearm 2 slot.";
                    statusColor = ArmoryStyle.Ok;
                }
                else
                {
                    status = candidate.Blocker;
                    statusTip = candidate.Blocker;
                    statusColor = ArmoryStyle.Warn;
                }
                string gain = candidate.ComplementBand.HasValue ? FormatPct(candidate.ComplementGain) : "-";
                string gainTip = candidate.ComplementBand.HasValue
                    ? "Estimated improvement in the " +
                      SidearmCoverageModel.BandLabel(candidate.ComplementBand.Value) + " band (" +
                      SidearmCoverageModel.BandRangeText(candidate.ComplementBand.Value) + " tiles)."
                    : "No useful range gap for this weapon.";
                DrawCandidateRow(cursor, width, i, candidate.Weapon.Label, status, statusColor, statusTip,
                    gain, gainTip, null, null);
                cursor += ArmoryStyle.RowHeight;
            }
            DrawMoreLine(ref cursor, width, pawn.SidearmTwoCandidates.Count - limit);
        }

        private static bool IsSSRoleBlock(string blocker)
        {
            return !string.IsNullOrEmpty(blocker) &&
                   (blocker.StartsWith("Requires a ranged hand") ||
                    blocker.StartsWith("Requires a melee hand"));
        }

        private static string SidearmWaitReason(PawnAnalysis pawn)
        {
            if (pawn.SidearmState == null || !pawn.RoleIsRanged.HasValue)
            {
                return null;
            }
            if (pawn.Current == null)
            {
                return "No hand weapon yet; the sidearm waits until the colonist is armed.";
            }
            if (!WaitsForHandType(pawn))
            {
                return null;
            }

            return string.Format(
                "Waiting for Simple Sidearms to switch to a {0} hand before adding the {1} sidearm.",
                pawn.RoleIsRanged.Value ? "ranged" : "melee",
                pawn.RoleIsRanged.Value ? "melee" : "ranged");
        }

        private void OpenCombatRoleMenu(PawnAnalysis pawn)
        {
            List<FloatMenuOption> options = new List<FloatMenuOption>();
            AddCombatRoleOption(options, pawn, CombatRole.Auto, "Auto (from accuracy)");
            AddCombatRoleOption(options, pawn, CombatRole.Cqb, "Close quarters (prefers 10 tiles)");
            AddCombatRoleOption(options, pawn, CombatRole.Assault, "Assault (prefers 17 tiles)");
            AddCombatRoleOption(options, pawn, CombatRole.Line, "Line (prefers 25 tiles)");
            AddCombatRoleOption(options, pawn, CombatRole.Marksman, "Marksman (prefers 34 tiles)");
            Find.WindowStack.Add(new FloatMenu(options));
        }

        private void OpenHandTypeMenu(PawnAnalysis pawn)
        {
            List<FloatMenuOption> options = new List<FloatMenuOption>();
            AddHandTypeOption(options, pawn, HandType.Auto, "Auto (passion, trait, skill)");
            AddHandTypeOption(options, pawn, HandType.Ranged, "Ranged hand");
            AddHandTypeOption(options, pawn, HandType.Melee, "Melee hand");
            Find.WindowStack.Add(new FloatMenu(options));
        }

        private void AddHandTypeOption(List<FloatMenuOption> options, PawnAnalysis pawn,
            HandType type, string text)
        {
            bool current = pawn.HandTypeOverride == type;
            string label = current ? "* " + text : "  " + text;
            options.Add(new FloatMenuOption(label, delegate
            {
                ArmoryGameComponent.SetHandTypeOverride(pawn.Pawn, type);
                refreshRequested = true;
            }));
        }

        private void AddCombatRoleOption(List<FloatMenuOption> options, PawnAnalysis pawn,
            CombatRole role, string text)
        {
            bool current = pawn.RoleOverridden
                ? pawn.CombatRole == role
                : role == CombatRole.Auto;
            string label = current ? "* " + text : "  " + text;
            options.Add(new FloatMenuOption(label, delegate
            {
                ArmoryGameComponent.SetRoleOverride(pawn.Pawn, role);
                refreshRequested = true;
            }));
        }

        private static void DrawLedger(ref float cursor, float width, PawnAnalysis pawn, Candidate candidate)
        {
            GUI.color = ArmoryStyle.Muted;
            string[] lines = (candidate.Ledger ?? string.Empty).Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                DrawCell(new Rect(38f, cursor, Mathf.Max(40f, width - 46f), 18f), lines[i],
                    TextAnchor.MiddleLeft, GameFont.Tiny);
                cursor += 18f;
            }
            DrawCell(new Rect(38f, cursor, Mathf.Max(40f, width - 46f), 18f),
                string.Format("Base power {0:0} | Combat score {1:0}", candidate.Weapon.Power, candidate.Score),
                TextAnchor.MiddleLeft, GameFont.Tiny);
            cursor += 18f;
            string verdict = pawn.HandTypeMismatch
                ? "This candidate has the chosen hand type; the equipped weapon is the other type."
                : pawn.LogicalHand != null && pawn.LogicalHand != pawn.Current &&
                  candidate.Score <= pawn.LogicalHandScore
                    ? "Below the best carried hand weapon, so Armory will not equip it."
                    : pawn.DeltaPct(candidate) >= 0f
                        ? "Better than the current hand weapon."
                        : "Worse than the current hand weapon.";
            DrawCell(new Rect(38f, cursor, Mathf.Max(40f, width - 46f), 18f), verdict,
                TextAnchor.MiddleLeft, GameFont.Tiny);
            cursor += 22f;
            GUI.color = ArmoryStyle.Body;
        }

        private static float LedgerHeight(Candidate candidate)
        {
            return (candidate.Ledger ?? string.Empty).Split('\n').Length * 18f + 40f;
        }
    }
}
