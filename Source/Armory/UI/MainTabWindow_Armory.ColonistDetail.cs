using System;
using System.Collections.Generic;
using Armory.Compatibility;
using RimWorld;
using UnityEngine;
using Verse;

namespace Armory
{
    /// <summary>
    /// Colonists tab, right pane: header with hand type and range, plan banner, notes and
    /// the three slot cards.
    /// </summary>
    public partial class MainTabWindow_Armory
    {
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
                    "Choose this colonist's primary type. Auto respects a bonded weapon, then a worn shield belt, Brawler, the higher Shooting/Melee passion and finally skill; melee needs a 3-level advantage, otherwise ranged is the default. Your manual choice always wins.");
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
            string text = HandTypeLabel(pawn).CapitalizeFirst() + " primary";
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
                text += string.Format("  ·  primary score {0:0}", pawn.HandBaselineScore);
            }
            return text;
        }

        private static string SubtitleTooltip(PawnAnalysis pawn)
        {
            string text = "Primary type source: " +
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
                // The wait goes first: the step detail can be long enough to be cut off.
                string wait = plan.Next.Wait == null
                    ? string.Empty
                    : "Waiting (" + plan.Next.Wait.Text.ToLowerInvariant() + "). ";
                return wait + "Next: " + StepVerb(plan.Next) + detail + ".";
            }
            if (status == "Fully equipped")
            {
                return "Fully equipped. Nothing to do.";
            }
            if (pawn.HandLocked && plan.Hand.Step == null && !WaitsForHandType(pawn))
            {
                return status == "Equipped (bonded)"
                    ? "Fully equipped. The bonded weapon stays in hand."
                    : status + ". The bonded weapon stays in hand.";
            }
            SlotPlan blocked = !string.IsNullOrEmpty(status) && status.IndexOf("Backup", StringComparison.OrdinalIgnoreCase) >= 0 ? plan.Sidearm1
                : !string.IsNullOrEmpty(status) && status.IndexOf("Situational", StringComparison.OrdinalIgnoreCase) >= 0 ? plan.Sidearm2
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
                    ? string.Format("Primary type is {0}, but no {0} weapon is available; keeping the {1} weapon.", to, from)
                    : string.Format("Primary type is {0}: switching from the {1} weapon.", to, from), ArmoryStyle.Warn));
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
                notes.Add(Note("Bonded weapon in hand: the primary stays; sidearms wait for the primary type to match.",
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
                               ". Armory will not change the primary weapon.", ArmoryStyle.Warn));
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
                title = "PRIMARY  ·  " + HandTypeLabel(pawn).ToUpperInvariant();
                ThingWithComps hand = pawn.LogicalHand ?? pawn.Current;
                weapon = hand == null ? "Unarmed" : hand.LabelCap;
                weaponColor = hand == null ? ArmoryStyle.Warn : ArmoryStyle.Body;
                detail = hand == null
                    ? "no primary weapon"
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
            title = one ? "BACKUP  ·  " + opposite : "SITUATIONAL  ·  RANGE GAP";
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

            ThingWithComps carried = one ? pawn.BestCarriedSidearmOne : pawn.BestCarriedSidearmTwo;
            SlotPlan slotPlan = plan == null ? null : one ? plan.Sidearm1 : plan.Sidearm2;
            if (carried == null)
            {
                weapon = "Empty";
                weaponColor = ArmoryStyle.Muted;
                detail = !one && pawn.BestCarriedSidearmOne == null ? "waits for the backup" : string.Empty;
            }
            else
            {
                bool usable = IsCarriedUsable(pawn.Pawn, carried);
                weapon = usable ? carried.LabelCap : carried.LabelCap + " (unusable)";
                weaponColor = usable ? ArmoryStyle.Body : ArmoryStyle.Warn;
                if (one)
                {
                    detail = string.Format("score {0:0}", pawn.BestCarriedSidearmOneScore);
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

        // ------------------------------------------------------ Candidate table title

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
                    return "Backup candidates (" + type + ")";
                case WeaponSlot.Sidearm2:
                    tooltip = "The situational sidearm is a ranged weapon for a range band the primary and backup handle badly. Gain is the improvement in that band.";
                    return "Situational candidates (range gap)";
                default:
                    tooltip = "Loose weapons ranked by combat score for this colonist. Click a row for the score breakdown.";
                    return "Primary candidates (" + HandTypeLabel(pawn) + ")";
            }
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
            AddHandTypeOption(options, pawn, HandType.Ranged, "Ranged primary");
            AddHandTypeOption(options, pawn, HandType.Melee, "Melee primary");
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
    }
}
