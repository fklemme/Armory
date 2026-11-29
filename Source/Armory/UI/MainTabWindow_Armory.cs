using System;
using System.Collections.Generic;
using Armory.Compatibility;
using RimWorld;
using UnityEngine;
using Verse;

namespace Armory
{
    public class MainTabWindow_Armory : MainTabWindow
    {
        private enum ArmoryView
        {
            Colonists,
            Weapons,
            Upgrades,
            Log
        }

        private enum RoleFilter
        {
            All,
            Melee,
            Cqb,
            Assault,
            Line,
            Marksman
        }

        private enum WeaponSort
        {
            Power,
            Dps,
            Dpsa,
            ArmorPen,
            AccTouch,
            AccShort,
            AccMedium,
            AccLong,
            Range,
            Value,
            Best,
            Label
        }

        private ArmoryView view = ArmoryView.Colonists;
        private int selectedPawn;
        private int selectedWeapon;
        private WeaponInfo selectedWeaponInfo;
        private int selectedWeaponThingId = -1;
        private int selectedCandidate = -1;
        private Vector2 pawnListScroll;
        private Vector2 pawnDetailScroll;
        private Vector2 weaponListScroll;
        private Vector2 weaponDetailScroll;
        private Vector2 demandScroll;
        private Vector2 decisionScroll;
        private ThingDef expandedDemandDef;
        private ThingDef expandedDemandStuff;
        private bool showOwnedDemand;
        private RoleFilter weaponRoleFilter = RoleFilter.All;
        private RoleFilter demandRoleFilter = RoleFilter.All;
        private WeaponSort weaponSort = WeaponSort.Dpsa;
        private bool weaponSortDesc = true;
        private bool refreshRequested;

        private readonly List<Candidate> visibleRanked = new List<Candidate>();
        private readonly List<PawnAnalysis> pawnScratch = new List<PawnAnalysis>();
        private readonly List<WeaponAnalysis> weaponView = new List<WeaponAnalysis>();
        private readonly Dictionary<WeaponAnalysis, float> weaponViewScores =
            new Dictionary<WeaponAnalysis, float>();
        private readonly List<DemandRow> demandView = new List<DemandRow>();

        private const float RowHeight = 26f;
        private const float HeaderHeight = 22f;
        private const float PawnRowHeightSingle = 26f;
        private const float PawnRowHeightMulti = 72f;
        private const float SlotLineHeight = 22f;

        private static readonly Color HandSlotColor = new Color(0.70f, 0.90f, 0.70f);
        private static readonly Color BackupSlotColor = new Color(0.66f, 0.84f, 0.95f);
        private static readonly Color BothSlotColor = new Color(0.70f, 0.90f, 0.95f);
        private static readonly Color BlockedSlotColor = new Color(1f, 0.78f, 0.4f);

        private static int SidearmDisplayLimit
        {
            get
            {
                return ArmoryMod.Settings == null
                    ? 5
                    : ArmoryMod.Settings.EffectiveMaxSidearmCandidates;
            }
        }

        public override Vector2 RequestedTabSize
        {
            get { return new Vector2(1280f, 720f); }
        }

        public override void DoWindowContents(Rect inRect)
        {
            Map map = Find.CurrentMap;
            if (map == null)
            {
                Widgets.Label(inRect, "No map loaded.");
                return;
            }

            ArmoryMapComponent component = map.GetComponent<ArmoryMapComponent>();
            if (component == null)
            {
                Widgets.Label(inRect, "Armory map component is missing.");
                return;
            }

            ArmorySnapshot snapshot = component.GetSnapshot(refreshRequested);
            refreshRequested = false;

            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.UpperLeft;
            GUI.color = Color.white;

            float y = inRect.y;
            DrawTabBar(new Rect(inRect.x, y, inRect.width, 30f), snapshot);
            y += 34f;

            if (ArmoryMod.CompetitorLoaded)
            {
                Rect banner = new Rect(inRect.x, y, inRect.width, 32f);
                Widgets.DrawBoxSolid(banner, new Color(0.34f, 0.27f, 0.08f));
                bool previousWrap = Text.WordWrap;
                Text.WordWrap = false;
                Text.Anchor = TextAnchor.MiddleLeft;
                GUI.color = new Color(1f, 0.9f, 0.62f);
                Widgets.Label(banner.ContractedBy(5f),
                    ArmoryMod.AutomationActive
                        ? "Automatic equipping is ON alongside another weapon manager. Competing jobs may cause weapon swapping."
                        : "Another weapon manager is loaded. Automatic equipping is off; use the override in Settings > Armory if you want Armory to act anyway.");
                GUI.color = Color.white;
                Text.Anchor = TextAnchor.UpperLeft;
                Text.WordWrap = previousWrap;
                y += 36f;
            }

            Rect content = new Rect(inRect.x, y, inRect.width, Mathf.Max(50f, inRect.yMax - y));
            switch (view)
            {
                case ArmoryView.Colonists:
                    DrawPawns(content, snapshot);
                    break;
                case ArmoryView.Weapons:
                    DrawWeapons(content, snapshot);
                    break;
                case ArmoryView.Upgrades:
                    DrawDemand(content, snapshot);
                    break;
                default:
                    DrawDecisions(content, snapshot);
                    break;
            }
        }

        private void DrawTabBar(Rect rect, ArmorySnapshot snapshot)
        {
            float x = rect.x;
            if (TabButton(new Rect(x, rect.y, 110f, rect.height), "Colonists", view == ArmoryView.Colonists,
                    "Each colonist's hand weapon, Sidearm 1 and Sidearm 2, status and ranked alternatives. Listed in colonist-bar order; drag portraits to reorder. Double-click a row to jump to that colonist on the map."))
            {
                view = ArmoryView.Colonists;
                selectedCandidate = -1;
            }
            x += 114f;
            if (TabButton(new Rect(x, rect.y, 110f, rect.height), "Weapons", view == ArmoryView.Weapons,
                    "Loose weapons on this map, their best colonist and best slot. Double-click a row to jump to that weapon on the map."))
            {
                view = ArmoryView.Weapons;
                selectedCandidate = -1;
            }
            x += 114f;
            if (TabButton(new Rect(x, rect.y, 110f, rect.height), "Upgrades", view == ArmoryView.Upgrades,
                    "Upgrade options: what to craft, research or buy for the colony."))
            {
                view = ArmoryView.Upgrades;
                selectedCandidate = -1;
            }
            x += 114f;
            if (TabButton(new Rect(x, rect.y, 110f, rect.height), "Log", view == ArmoryView.Log,
                    "Automatic weapon decisions made this session, newest first."))
            {
                view = ArmoryView.Log;
                selectedCandidate = -1;
            }

            string counts = string.Format("{0} colonists  |  {1} loose weapons  |",
                snapshot.Pawns.Count,
                snapshot.Weapons.Count);
            ArmoryMapComponent mapComponent = snapshot.Map == null
                ? null
                : snapshot.Map.GetComponent<ArmoryMapComponent>();
            bool updating = mapComponent != null && mapComponent.SnapshotUpdating;
            if (!updating)
            {
                counts += "  updated";
            }

            bool previousWrap = Text.WordWrap;
            Text.WordWrap = false;
            Text.Anchor = TextAnchor.MiddleRight;
            GUI.color = new Color(0.72f, 0.72f, 0.72f);
            // Reserve a fixed-width age field. Otherwise the once-per-second age text
            // changes width and drags the counts left and right with its right alignment.
            Rect ageRect = new Rect(rect.xMax - 246f, rect.y, 76f, rect.height);
            Rect infoRect = new Rect(rect.xMax - 540f, rect.y,
                ageRect.x - (rect.xMax - 540f) - 4f, rect.height);
            Widgets.Label(infoRect, counts);
            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.Label(ageRect, updating ? "updating" : FormatSnapshotAge(snapshot));
            GUI.color = Color.white;
            Text.Anchor = TextAnchor.UpperLeft;
            Text.WordWrap = previousWrap;
            TooltipHandler.TipRegion(new Rect(infoRect.x, rect.y,
                    ageRect.xMax - infoRect.x, rect.height),
                "Colonists and loose weapons on this map. The age shows when the lists were last rebuilt; Armory rebuilds them after the snapshot refresh interval in Settings.");

            Rect refreshRect = new Rect(rect.xMax - 166f, rect.y + 2f, 74f, rect.height - 4f);
            if (Widgets.ButtonText(refreshRect, "Refresh"))
            {
                refreshRequested = true;
            }
            TooltipHandler.TipRegion(refreshRect,
                "Rebuild the colonist, weapon and upgrade lists now.");
            Rect settingsRect = new Rect(rect.xMax - 88f, rect.y + 2f, 88f, rect.height - 4f);
            if (Widgets.ButtonText(settingsRect, "Settings"))
            {
                Find.WindowStack.Add(new Dialog_ModSettings(ArmoryMod.Instance));
            }
            TooltipHandler.TipRegion(settingsRect, "Open Armory settings.");
        }

        private static string FormatSnapshotAge(ArmorySnapshot snapshot)
        {
            float age = Time.realtimeSinceStartup - snapshot.BuiltRealtime;
            return age < 1f ? "just now" : string.Format("{0:0}s ago", age);
        }

        private static bool TabButton(Rect rect, string label, bool selected, string tooltip)
        {
            if (selected)
            {
                Widgets.DrawBoxSolidWithOutline(rect, new Color(0.24f, 0.34f, 0.44f), new Color(0.7f, 0.8f, 0.9f));
            }
            else
            {
                Widgets.DrawBoxSolid(rect, new Color(0.16f, 0.16f, 0.16f));
            }
            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(rect, label);
            Text.Anchor = TextAnchor.UpperLeft;
            TooltipHandler.TipRegion(rect, tooltip);
            return Widgets.ButtonInvisible(rect);
        }

        // ---------------------------------------------------------------- Pawns

        private static bool IsRowDoubleClick(Rect row)
        {
            return Event.current.type == EventType.MouseDown &&
                   Event.current.button == 0 &&
                   Event.current.clickCount == 2 &&
                   Mouse.IsOver(row);
        }

        /// <summary>
        /// Move the camera to a map thing and select it, then close Armory. Used by
        /// double-clicking a colonist or loose weapon row.
        /// </summary>
        private static void JumpToThing(Thing thing)
        {
            if (thing == null || !thing.Spawned || thing.Map == null)
            {
                return;
            }
            CameraJumper.TryJumpAndSelect(thing);
            Find.MainTabsRoot.EscapeCurrentTab(false);
        }

        /// <summary>
        /// Test/diagnostic hook: switch to a view by name (Colonists, Weapons, Upgrades,
        /// Log) and select a colonist by short name in the given snapshot. Returns false
        /// when the view name is unknown; an unknown colonist keeps the selection.
        /// </summary>
        public bool ShowForCapture(string viewName, string pawnName, ArmorySnapshot snapshot)
        {
            ArmoryView parsed;
            if (string.IsNullOrEmpty(viewName) ||
                !System.Enum.TryParse(viewName, true, out parsed))
            {
                return false;
            }
            view = parsed;
            pawnListScroll = Vector2.zero;
            pawnDetailScroll = Vector2.zero;
            selectedCandidate = -1;
            if (!string.IsNullOrEmpty(pawnName) && snapshot != null)
            {
                for (int i = 0; i < snapshot.Pawns.Count; i++)
                {
                    Pawn pawn = snapshot.Pawns[i].Pawn;
                    if (pawn != null && string.Equals(pawn.LabelShort, pawnName,
                            System.StringComparison.OrdinalIgnoreCase))
                    {
                        selectedPawn = i;
                        break;
                    }
                }
                // Scroll the list so the selected row is visible.
                bool showSidearms = SimpleSidearmsAdapter.Active;
                for (int i = 0; i < selectedPawn && i < snapshot.Pawns.Count; i++)
                {
                    pawnListScroll.y += PawnRowHeight(snapshot.Pawns[i], showSidearms);
                }
            }
            return true;
        }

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

            float listWidth = Mathf.Floor(area.width * 0.56f);
            Rect listRect = new Rect(area.x, area.y, listWidth, area.height);
            Rect detailRect = new Rect(listRect.xMax + 8f, area.y, area.width - listWidth - 8f, area.height);

            Widgets.DrawBoxSolid(listRect, new Color(0.12f, 0.12f, 0.12f));
            Widgets.DrawBoxSolid(detailRect, new Color(0.12f, 0.12f, 0.12f));

            Rect listInner = listRect.ContractedBy(6f);
            Rect scrollRect = new Rect(listInner.x, listInner.y + HeaderHeight, listInner.width,
                listInner.height - HeaderHeight);
            float rowWidth = scrollRect.width - 20f;
            bool showSidearms = SimpleSidearmsAdapter.Active;
            float contentHeight = 0f;
            for (int i = 0; i < snapshot.Pawns.Count; i++)
            {
                contentHeight += PawnRowHeight(snapshot.Pawns[i], showSidearms);
            }
            DrawPawnListHeader(new Rect(listInner.x, listInner.y, rowWidth, HeaderHeight),
                showSidearms);
            Widgets.BeginScrollView(scrollRect, ref pawnListScroll,
                new Rect(0f, 0f, rowWidth, contentHeight));

            Pawn jumpPawn = null;
            float cursor = 0f;
            for (int i = 0; i < snapshot.Pawns.Count; i++)
            {
                float height = PawnRowHeight(snapshot.Pawns[i], showSidearms);
                Rect row = new Rect(0f, cursor, rowWidth, height);
                if (i == selectedPawn)
                {
                    Widgets.DrawBoxSolid(row, new Color(1f, 1f, 1f, 0.13f));
                }
                else
                {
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
                cursor += height;
            }

            Widgets.EndScrollView();
            DrawPawnDetail(detailRect.ContractedBy(8f), snapshot.Pawns[selectedPawn]);
            if (jumpPawn != null)
            {
                JumpToThing(jumpPawn);
            }
        }

        private static float PawnRowHeight(PawnAnalysis pawn, bool showSidearms)
        {
            return showSidearms ? PawnRowHeightMulti : PawnRowHeightSingle;
        }

        private static void PawnBlockColumns(Rect row, bool showSidearms, out Rect name,
            out Rect loadout, out Rect status, out Rect delta)
        {
            float width = row.width;
            name = new Rect(row.x, row.y, width * 0.12f, SlotLineHeight);
            if (showSidearms)
            {
                loadout = new Rect(row.x + width * 0.12f, row.y, width * 0.54f, row.height);
                status = new Rect(row.x + width * 0.66f, row.y, width * 0.22f, SlotLineHeight);
                delta = new Rect(row.x + width * 0.88f, row.y, width * 0.12f, SlotLineHeight);
            }
            else
            {
                loadout = new Rect(row.x + width * 0.12f, row.y, width * 0.59f, row.height);
                status = new Rect(row.x + width * 0.71f, row.y, width * 0.17f, SlotLineHeight);
                delta = new Rect(row.x + width * 0.88f, row.y, width * 0.12f, SlotLineHeight);
            }
        }

        private static void WeaponColumns(Rect row, out Rect label, out Rect dps, out Rect dpsa,
            out Rect ap, out Rect accC, out Rect accS, out Rect accM, out Rect accL,
            out Rect range, out Rect value, out Rect best, out Rect status)
        {
            const float gap = 5f;
            float width = row.width;
            float x = row.x;
            label = new Rect(x, row.y, width * 0.19f - gap, row.height);
            x += width * 0.19f;
            value = new Rect(x, row.y, width * 0.085f - gap, row.height);
            x += width * 0.085f;
            dps = new Rect(x, row.y, width * 0.065f - gap, row.height);
            x += width * 0.065f;
            dpsa = new Rect(x, row.y, width * 0.065f - gap, row.height);
            x += width * 0.065f;
            ap = new Rect(x, row.y, width * 0.05f - gap, row.height);
            x += width * 0.05f;
            accC = new Rect(x, row.y, width * 0.052f - gap, row.height);
            x += width * 0.052f;
            accS = new Rect(x, row.y, width * 0.052f - gap, row.height);
            x += width * 0.052f;
            accM = new Rect(x, row.y, width * 0.052f - gap, row.height);
            x += width * 0.052f;
            accL = new Rect(x, row.y, width * 0.052f - gap, row.height);
            x += width * 0.052f;
            range = new Rect(x, row.y, width * 0.05f - gap, row.height);
            x += width * 0.05f;
            best = new Rect(x, row.y, width * 0.11f - gap, row.height);
            x += width * 0.11f;
            status = new Rect(x, row.y, width - (x - row.x), row.height);
        }

        private static void DrawPawnListHeader(Rect rect, bool showSidearms)
        {
            PawnBlockColumns(rect, showSidearms, out Rect name, out Rect loadout, out Rect status,
                out Rect delta);
            Color color = new Color(0.68f, 0.68f, 0.68f);
            DrawCell(name, "Colonist", TextAnchor.MiddleLeft, GameFont.Tiny, color);
            DrawCell(loadout, "Weapons", TextAnchor.MiddleLeft, GameFont.Tiny, color);
            DrawCell(status, "Status", TextAnchor.MiddleLeft, GameFont.Tiny, color);
            DrawCell(delta, "Best vs current", TextAnchor.MiddleRight, GameFont.Tiny, color);

            TooltipHandler.TipRegion(loadout,
                showSidearms
                    ? "The hand weapon and the two managed sidearm slots. Extra sidearms are cleaned up when automation is enabled; keeper conflicts are shown in the status."
                    : "The equipped hand weapon. Sidearm slots require Simple Sidearms.");
            TooltipHandler.TipRegion(status,
                "What Armory will do for this colonist, or why it is waiting. Hover a status for the full text.");
            TooltipHandler.TipRegion(delta,
                "The best available hand candidate compared with the current hand weapon. Negative means the current weapon is still better.");
        }

        private static void DrawPawnRow(Rect rect, PawnAnalysis pawn, bool showSidearms)
        {
            PawnBlockColumns(rect, showSidearms, out Rect name, out Rect loadout, out Rect status,
                out Rect delta);

            Color rowColor = pawn.Available ? Color.white : new Color(0.58f, 0.58f, 0.58f);
            DrawCell(name, pawn.Pawn.LabelShort, TextAnchor.MiddleLeft, GameFont.Small, rowColor);

            ThingWithComps hand = HandDisplayThing(pawn);
            string currentText = hand == null ? "unarmed" : hand.LabelCap;
            if (pawn.CombatSidearmDraw && pawn.LogicalHand != null)
            {
                currentText += " (stowed)";
            }
            else if (pawn.DrawnSidearm && pawn.LogicalHand != null)
            {
                currentText += " (sidearm in hand)";
            }
            DrawSlotLine(loadout, 0, "Hand", HandSlotColor, currentText, rowColor,
                hand == null
                    ? "No hand weapon equipped."
                    : pawn.CombatSidearmDraw && pawn.LogicalHand != null
                        ? string.Format(
                            "Hand weapon: {0} (score {1:0}), stowed while Simple Sidearms draws {2}.",
                            hand.LabelCap, pawn.LogicalHandScore, pawn.DrawnSidearmName)
                        : pawn.DrawnSidearm && pawn.LogicalHand != null
                            ? string.Format(
                                "Sidearm in hand: {0}. {1}",
                                pawn.DrawnSidearmName,
                                AlignSimpleSidearmsActive()
                                    ? "Armory is aligning Simple Sidearms' default hand with " +
                                      pawn.LogicalHand.LabelCap + " and restoring it."
                                    : !pawn.PlannedHandRemembered
                                    ? "Simple Sidearms has not remembered the planned hand " +
                                      pawn.LogicalHand.LabelCap +
                                      "; click it in the SS gizmo to remember it."
                                    : IsCurrentNoGapSidearmTwo(pawn)
                                        ? "It no longer fills a range gap; Armory is restoring " +
                                          pawn.LogicalHand.LabelCap + " and will remove it."
                                        : pawn.CurrentSidearmRemembered
                                            ? "Simple Sidearms keeps this sidearm in hand outside combat; Armory leaves it alone."
                                            : ArmoryMod.Settings != null &&
                                              !ArmoryMod.Settings.manageSidearms
                                                ? "Sidearm management is off."
                                                : "Armory is restoring " + pawn.LogicalHand.LabelCap +
                                                  " as the hand weapon.")
                            : string.Format("Equipped hand weapon: {0} (score {1:0}).",
                                hand.LabelCap, pawn.CurrentScore));

            if (showSidearms)
            {
                string sidearmOne = SidearmOneText(pawn);
                DrawSlotLine(loadout, 1, "Sidearm 1", BackupSlotColor, sidearmOne,
                    SidearmTextColor(pawn, 1, sidearmOne),
                    SidearmOneTooltip(pawn, sidearmOne));

                string sidearmTwo = SidearmTwoText(pawn);
                DrawSlotLine(loadout, 2, "Sidearm 2", BackupSlotColor, sidearmTwo,
                    SidearmTextColor(pawn, 2, sidearmTwo),
                    SidearmTwoTooltip(pawn, sidearmTwo));
            }

            Color statusColor;
            string statusText = PawnStatus(pawn, out statusColor);
            DrawCell(status, statusText, TextAnchor.MiddleLeft, GameFont.Small, statusColor);
            TipCell(status, statusText);

            Candidate top = pawn.TopReady;
            float deltaBase = pawn.HandBaselineScore;
            string deltaText;
            if (pawn.HandTypeMismatch)
            {
                deltaText = top == null ? "no target" : "switch type";
            }
            else
            {
                deltaText = top == null
                    ? "-"
                    : deltaBase > 0.01f ? FormatPct(top.Score / deltaBase - 1f) : "new slot";
            }
            DrawCell(delta, deltaText, TextAnchor.MiddleRight,
                GameFont.Small, pawn.Available && top != null ? Color.white : rowColor);
            TipCell(delta, DeltaTooltip(pawn, top));
        }

        private static ThingWithComps HandDisplayThing(PawnAnalysis pawn)
        {
            return pawn.CombatSidearmDraw && pawn.LogicalHand != null
                ? pawn.LogicalHand
                : pawn.Current;
        }

        private static void DrawSlotLine(Rect loadout, int line, string label, Color labelColor,
            string text, Color textColor, string tooltip)
        {
            float y = loadout.y + line * SlotLineHeight;
            Rect labelRect = new Rect(loadout.x, y, 64f, SlotLineHeight);
            Rect textRect = new Rect(loadout.x + 64f, y, Mathf.Max(20f, loadout.width - 64f),
                SlotLineHeight);
            DrawCell(labelRect, label, TextAnchor.MiddleLeft, GameFont.Tiny, labelColor);
            DrawCell(textRect, text, TextAnchor.MiddleLeft, GameFont.Small, textColor);
            TipCell(textRect, tooltip);
        }

        private static string SidearmOneText(PawnAnalysis pawn)
        {
            if (pawn.SidearmState == null)
            {
                return "Simple Sidearms data unavailable";
            }
            if (pawn.BestCarriedBackup == null)
            {
                SidearmCandidate ready = BestReadyBackup(pawn);
                return ready == null ? "none" : "available: " + ready.Weapon.Label;
            }

            string text = CarriedLabel(pawn.Pawn, pawn.BestCarriedBackup);
            if (pawn.DrawnSidearm && pawn.Current == pawn.BestCarriedBackup)
            {
                text += pawn.CombatSidearmDraw ? "  (drawn)" : "  (in hand)";
            }
            int extras = SidearmOneExtraCount(pawn);
            if (extras > 0)
            {
                text += "  +" + extras + " extra";
            }
            return text;
        }

        private static string SidearmTwoText(PawnAnalysis pawn)
        {
            if (pawn.SidearmState == null)
            {
                return "Simple Sidearms data unavailable";
            }
            if (pawn.BestCarriedSidearmTwo == null)
            {
                if (pawn.BestCarriedBackup == null)
                {
                    return "waiting for Sidearm 1";
                }
                SidearmCandidate ready = BestReadySidearmTwo(pawn);
                if (ready != null)
                {
                    return "available: " + ready.Weapon.Label;
                }
                return HasUsefulSidearmTwoCandidate(pawn)
                    ? "no usable ranged sidearm"
                    : "no useful gap";
            }

            string text = CarriedLabel(pawn.Pawn, pawn.BestCarriedSidearmTwo);
            if (pawn.DrawnSidearm && pawn.Current == pawn.BestCarriedSidearmTwo)
            {
                text += pawn.CombatSidearmDraw ? "  (drawn)" : "  (in hand)";
            }
            int extras = SidearmTwoExtraCount(pawn);
            if (extras > 0)
            {
                text += "  +" + extras + " extra";
            }
            if (pawn.CarriedSidearmTwoBand.HasValue)
            {
                text += "  -  " +
                    SidearmCoverageModel.BandLabel(pawn.CarriedSidearmTwoBand.Value)
                        .ToLowerInvariant();
            }
            else
            {
                text += "  -  no useful gap";
            }
            return text;
        }

        private static bool AlignSimpleSidearmsActive()
        {
            ArmorySettings settings = ArmoryMod.Settings;
            return ArmoryMod.AutomationActive && settings != null &&
                   settings.respectSimpleSidearms && settings.alignSimpleSidearms &&
                   SimpleSidearmsAdapter.CanAlignHand &&
                   SimpleSidearmsAdapter.CanEquipFromInventory;
        }

        private static bool IsCurrentNoGapSidearmTwo(PawnAnalysis pawn)
        {
            ArmorySettings settings = ArmoryMod.Settings;
            float threshold = settings == null ? 0.1f : settings.upgradeThreshold;
            return pawn.Current != null && pawn.Current == pawn.BestCarriedSidearmTwo &&
                   !pawn.IsCarriedSidearmTwoUseful(threshold);
        }

        private static string CarriedLabel(Pawn pawn, ThingWithComps weapon)
        {
            if (weapon == null)
            {
                return "none";
            }
            return IsCarriedUsable(pawn, weapon)
                ? weapon.LabelCap
                : weapon.LabelCap + " (unusable)";
        }

        private static bool IsCarriedUsable(Pawn pawn, ThingWithComps weapon)
        {
            if (weapon == null)
            {
                return false;
            }
            string reason;
            bool hard;
            return pawn == null || Eligibility.CanUseCarriedWeapon(pawn, weapon,
                out reason, out hard);
        }

        private static Color SidearmTextColor(PawnAnalysis pawn, int slot, string text)
        {
            if (text.StartsWith("no usable") || text.Contains("no useful gap"))
            {
                return BlockedSlotColor;
            }
            if (text.StartsWith("none") || text.StartsWith("waiting") ||
                text.StartsWith("no useful") || text.StartsWith("Simple"))
            {
                return new Color(0.72f, 0.72f, 0.72f);
            }
            ThingWithComps carried = slot == 1
                ? pawn.BestCarriedBackup
                : pawn.BestCarriedSidearmTwo;
            if (carried != null)
            {
                return IsCarriedUsable(pawn.Pawn, carried)
                    ? (pawn.Available ? Color.white : new Color(0.58f, 0.58f, 0.58f))
                    : BlockedSlotColor;
            }
            return BackupSlotColor;
        }

        private static int SidearmOneExtraCount(PawnAnalysis pawn)
        {
            return Mathf.Max(0, pawn.CountCarried(false) - 1);
        }

        private static int SidearmTwoExtraCount(PawnAnalysis pawn)
        {
            return Mathf.Max(0, pawn.CountCarried(true) - 2);
        }

        private static bool HasDeferredExtraCleanup(PawnAnalysis pawn)
        {
            if (SidearmOneExtraCount(pawn) <= 0 && SidearmTwoExtraCount(pawn) <= 0)
            {
                return false;
            }
            for (int i = 0; i < pawn.CarriedWeapons.Count; i++)
            {
                ThingWithComps weapon = pawn.CarriedWeapons[i];
                if (weapon == null || weapon.def == null ||
                    weapon == pawn.Current || weapon == pawn.LogicalHand ||
                    (weapon == pawn.BestCarriedPrimary && ArmoryPlanner.ProtectsCarriedPrimary(pawn)) ||
                    weapon == pawn.BestCarriedBackup || weapon == pawn.BestCarriedSidearmTwo)
                {
                    continue;
                }
                bool extraType = SidearmOneExtraCount(pawn) > 0 && weapon.def.IsMeleeWeapon ||
                                 SidearmTwoExtraCount(pawn) > 0 && weapon.def.IsRangedWeapon;
                if (extraType && Eligibility.IsDroppableSidearm(weapon))
                {
                    return false;
                }
            }
            return true;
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
                return "Simple Sidearms sidearm data is unavailable for this colonist.";
            }
            if (pawn.BestCarriedBackup == null)
            {
                return "No Sidearm 1 carried. " + (BestReadyBackup(pawn) == null
                    ? "No ready opposite-type sidearm is available."
                    : "A ready replacement is available.");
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
                return "Simple Sidearms sidearm data is unavailable for this colonist.";
            }
            if (pawn.BestCarriedSidearmTwo == null)
            {
                if (pawn.BestCarriedBackup == null)
                {
                    return "No Sidearm 2 carried. Sidearm 2 waits for Sidearm 1.";
                }
                if (BestReadySidearmTwo(pawn) != null)
                {
                    return "No Sidearm 2 carried. A ready ranged complement is available.";
                }
                SidearmCandidate bestUseful = FirstUsefulSidearmTwo(pawn);
                if (bestUseful == null)
                {
                    return "No Sidearm 2 carried. Hand and Sidearm 1 leave no meaningful range gap.";
                }
                string band = bestUseful.ComplementBand.HasValue
                    ? SidearmCoverageModel.BandLabel(bestUseful.ComplementBand.Value).ToLowerInvariant()
                    : "range";
                string blocker = string.IsNullOrEmpty(bestUseful.Blocker)
                    ? "not allowed right now"
                    : bestUseful.Blocker;
                return string.Format(
                    "No Sidearm 2 carried. {0} would cover {1} range ({2}), but " +
                    "it is currently blocked: {3}.",
                    bestUseful.Weapon.Label, band, FormatPct(bestUseful.ComplementGain), blocker);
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

        private static bool IsHandReady(PawnAnalysis pawn, Candidate candidate,
            out string reason)
        {
            reason = candidate == null ? null : candidate.Blocker;
            if (pawn == null || candidate == null || candidate.Weapon == null)
            {
                return false;
            }
            if (!candidate.Ready)
            {
                return false;
            }
            bool hard;
            return Eligibility.Check(pawn.Pawn, candidate.Weapon.Thing, true,
                out reason, out hard);
        }

        private static bool IsSidearmWorldReady(PawnAnalysis pawn,
            SidearmCandidate candidate, out string reason)
        {
            reason = null;
            if (pawn == null || candidate == null || candidate.AlreadyCarried ||
                candidate.Weapon == null)
            {
                return false;
            }
            return Eligibility.CheckSidearmWorld(pawn.Pawn, candidate.Weapon.Thing, true,
                out reason);
        }

        private static bool IsSidearmReady(PawnAnalysis pawn, SidearmCandidate candidate)
        {
            if (pawn == null || candidate == null || candidate.AlreadyCarried ||
                !candidate.Ready || candidate.Weapon == null)
            {
                return false;
            }
            string reason;
            bool hard;
            return Eligibility.CheckSidearm(pawn.Pawn, candidate.Weapon.Thing, true,
                out reason, out hard);
        }

        private static SidearmCandidate BestReadyBackup(PawnAnalysis pawn)
        {
            for (int i = 0; i < pawn.SidearmCandidates.Count; i++)
            {
                SidearmCandidate candidate = pawn.SidearmCandidates[i];
                if (IsSidearmReady(pawn, candidate))
                {
                    return candidate;
                }
            }
            return null;
        }

        private static SidearmCandidate BestBackupUpgrade(PawnAnalysis pawn)
        {
            ArmorySettings settings = ArmoryMod.Settings;
            if (settings != null && !settings.replaceWorseSidearms)
            {
                return null;
            }
            float worst;
            if (!TryGetReplacementBackup(pawn, out worst))
            {
                return null;
            }
            float threshold = settings == null ? 0.1f : settings.upgradeThreshold;
            float minimum = Mathf.Max(worst, 0.01f) * (1f + threshold);
            for (int i = 0; i < pawn.SidearmCandidates.Count; i++)
            {
                SidearmCandidate candidate = pawn.SidearmCandidates[i];
                if (!candidate.AlreadyCarried &&
                    !ArmoryPlanner.IsUpgradeSuppressed(pawn.Pawn, candidate.Weapon.Thing) &&
                    IsSidearmWorldReady(pawn, candidate, out _) &&
                    (candidate.Ready || candidate.UpgradeAfterDrop) &&
                    candidate.SlotScore > minimum)
                {
                    return candidate;
                }
            }
            return null;
        }

        private static bool IsUsefulSidearmTwo(SidearmCandidate candidate, float threshold)
        {
            return candidate != null &&
                   candidate.ComplementBand.HasValue &&
                   candidate.ComplementGain >= threshold &&
                   candidate.SlotScore > 0.001f;
        }

        private static SidearmCandidate FirstUsefulSidearmTwo(PawnAnalysis pawn)
        {
            ArmorySettings settings = ArmoryMod.Settings;
            float threshold = settings == null ? 0.1f : settings.upgradeThreshold;
            for (int i = 0; i < pawn.SidearmTwoCandidates.Count; i++)
            {
                SidearmCandidate candidate = pawn.SidearmTwoCandidates[i];
                if (IsUsefulSidearmTwo(candidate, threshold))
                {
                    return candidate;
                }
            }
            return null;
        }

        private static SidearmCandidate BestReadySidearmTwo(PawnAnalysis pawn)
        {
            ArmorySettings settings = ArmoryMod.Settings;
            float threshold = settings == null ? 0.1f : settings.upgradeThreshold;
            for (int i = 0; i < pawn.SidearmTwoCandidates.Count; i++)
            {
                SidearmCandidate candidate = pawn.SidearmTwoCandidates[i];
                if (IsUsefulSidearmTwo(candidate, threshold) && IsSidearmReady(pawn, candidate))
                {
                    return candidate;
                }
            }
            return null;
        }

        private static SidearmCandidate BestSidearmTwoUpgrade(PawnAnalysis pawn)
        {
            ArmorySettings settings = ArmoryMod.Settings;
            if (settings != null && !settings.replaceWorseSidearms)
            {
                return null;
            }
            if (pawn.BestCarriedSidearmTwo == null ||
                !IsDroppableBackup(pawn.BestCarriedSidearmTwo))
            {
                return null;
            }
            float threshold = settings == null ? 0.1f : settings.upgradeThreshold;
            float minimum = Mathf.Max(pawn.CarriedSidearmTwoCoverage, 0.01f) *
                            (1f + threshold);
            for (int i = 0; i < pawn.SidearmTwoCandidates.Count; i++)
            {
                SidearmCandidate candidate = pawn.SidearmTwoCandidates[i];
                if (!candidate.AlreadyCarried &&
                    !ArmoryPlanner.IsUpgradeSuppressed(pawn.Pawn, candidate.Weapon.Thing) &&
                    IsSidearmWorldReady(pawn, candidate, out _) &&
                    (candidate.Ready || candidate.UpgradeAfterDrop) &&
                    IsUsefulSidearmTwo(candidate, threshold) &&
                    candidate.SlotScore > minimum)
                {
                    return candidate;
                }
            }
            return null;
        }

        private static bool HasExtraSidearms(PawnAnalysis pawn)
        {
            if (SidearmOneExtraCount(pawn) > 0 || SidearmTwoExtraCount(pawn) > 0)
            {
                return true;
            }
            ArmorySettings settings = ArmoryMod.Settings;
            float threshold = settings == null ? 0.1f : settings.upgradeThreshold;
            return pawn.BestCarriedSidearmTwo != null && pawn.BestCarriedBackup != null &&
                   !pawn.IsCarriedSidearmTwoUseful(threshold);
        }

        private static bool HasUsefulSidearmTwoCandidate(PawnAnalysis pawn)
        {
            return FirstUsefulSidearmTwo(pawn) != null;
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

        private static string PawnStatus(PawnAnalysis pawn, out Color color)
        {
            if (!pawn.Available)
            {
                color = new Color(0.6f, 0.6f, 0.6f);
                return pawn.UnavailableReason;
            }
            if (SimpleSidearmsAdapter.RespectEnabled && pawn.SidearmState != null &&
                pawn.SidearmState.AutomationVeto)
            {
                color = new Color(1f, 0.78f, 0.4f);
                return pawn.SidearmState.VetoReason;
            }
            if (pawn.AutomationBlocked && !string.IsNullOrEmpty(pawn.AutomationNote))
            {
                if (pawn.AutomationNote == "sidearm job")
                {
                    color = BackupSlotColor;
                    return "Sidearm job";
                }
                if (pawn.AutomationNote == "already equipping")
                {
                    color = HandSlotColor;
                    return "Equipping";
                }
                color = BlockedSlotColor;
                return "Blocked: " + pawn.AutomationNote;
            }
            if (pawn.DrawnSidearm)
            {
                color = BackupSlotColor;
                if (pawn.CombatSidearmDraw)
                {
                    return "Sidearm drawn";
                }
                if (pawn.HandLocked)
                {
                    return "Sidearm in hand (hand locked)";
                }
                if (!string.IsNullOrEmpty(pawn.AutomationNote))
                {
                    color = new Color(1f, 0.78f, 0.4f);
                    return "Paused: " + pawn.AutomationNote;
                }
                if (pawn.Pawn != null && pawn.Pawn.Drafted)
                {
                    return "Sidearm in hand (drafted)";
                }
                ArmorySettings activeSettings = ArmoryMod.Settings;
                float sidearmThreshold = activeSettings == null
                    ? 0.1f
                    : activeSettings.upgradeThreshold;
                bool currentNoGap = pawn.Current == pawn.BestCarriedSidearmTwo &&
                                    !pawn.IsCarriedSidearmTwoUseful(sidearmThreshold);
                if (AlignSimpleSidearmsActive())
                {
                    return "Restoring hand";
                }
                if (pawn.CurrentSidearmRemembered && !currentNoGap)
                {
                    return "Sidearm in hand";
                }
                if (!pawn.PlannedHandRemembered)
                {
                    color = new Color(1f, 0.78f, 0.4f);
                    return "Remember hand in SS";
                }
                return activeSettings != null && !activeSettings.manageSidearms
                    ? "Sidearm in hand"
                    : "Restoring hand";
            }
            if (pawn.SidearmState != null && HasExtraSidearms(pawn))
            {
                color = BlockedSlotColor;
                if (!ArmoryMod.AutomationActive || ArmoryMod.Settings != null &&
                    !ArmoryMod.Settings.manageSidearms)
                {
                    return "Sidearm management off";
                }
                return HasDeferredExtraCleanup(pawn)
                    ? "Extra sidearms: keeper conflict"
                    : "Cleaning up sidearms";
            }

            ArmorySettings settings = ArmoryMod.Settings;
            float threshold = settings == null ? 0.1f : settings.upgradeThreshold;
            float baseline = pawn.HandBaselineScore;
            Candidate topReady = pawn.TopReady;
            bool manageSidearms = settings == null || settings.manageSidearms;
            bool handTypeWait = pawn.SidearmState != null && WaitsForHandType(pawn);
            bool hasSidearmOne = pawn.BestCarriedBackup != null;
            bool hasSidearmTwo = pawn.BestCarriedSidearmTwo != null;

            bool hasHandWish = (pawn.HandTypeMismatch && topReady != null) ||
                               (topReady != null &&
                                (pawn.Current == null ||
                                 (baseline > 0.01f &&
                                  topReady.Score > baseline * (1f + threshold))));

            SidearmCandidate sidearmOneUpgrade = null;
            SidearmCandidate sidearmTwoUpgrade = null;
            bool sidearmOneWish = false;
            bool sidearmTwoWish = false;
            if (manageSidearms && pawn.SidearmState != null && !handTypeWait)
            {
                sidearmOneUpgrade = hasSidearmOne ? BestBackupUpgrade(pawn) : null;
                sidearmOneWish = hasSidearmOne
                    ? sidearmOneUpgrade != null
                    : BestReadyBackup(pawn) != null;
                sidearmTwoUpgrade = hasSidearmTwo ? BestSidearmTwoUpgrade(pawn) : null;
                sidearmTwoWish = hasSidearmOne && (hasSidearmTwo
                    ? sidearmTwoUpgrade != null
                    : BestReadySidearmTwo(pawn) != null);
            }

            if (!string.IsNullOrEmpty(pawn.AutomationNote) &&
                (hasHandWish || sidearmOneWish || sidearmTwoWish))
            {
                color = new Color(1f, 0.78f, 0.4f);
                return "Paused: " + pawn.AutomationNote;
            }

            if (pawn.HandLocked)
            {
                if (sidearmOneWish || sidearmTwoWish)
                {
                    color = BackupSlotColor;
                    return "Sidearm ready";
                }
                if (handTypeWait && BestReadyBackup(pawn) != null)
                {
                    color = BlockedSlotColor;
                    return "Sidearm waiting";
                }
                if (handTypeWait || hasHandWish)
                {
                    color = BlockedSlotColor;
                    return "Hand locked";
                }
                color = new Color(0.78f, 0.78f, 0.78f);
                return "Equipped (hand locked)";
            }

            if (hasHandWish && !IsHandReady(pawn, topReady, out string handReadyReason))
            {
                color = BlockedSlotColor;
                return "Hand blocked: " + handReadyReason;
            }

            if (pawn.HandTypeMismatch)
            {
                string target = pawn.RoleIsRanged.HasValue && pawn.RoleIsRanged.Value
                    ? "ranged"
                    : "melee";
                if (topReady != null)
                {
                    color = pawn.RoleIsRanged.HasValue && pawn.RoleIsRanged.Value
                        ? HandSlotColor
                        : BackupSlotColor;
                    return "Switching to " + target;
                }
                color = BlockedSlotColor;
                return "No " + target + " weapon";
            }

            if (handTypeWait && BestReadyBackup(pawn) != null)
            {
                color = BlockedSlotColor;
                return "Sidearm waiting";
            }

            if (pawn.Current == null && topReady != null)
            {
                color = HandSlotColor;
                return "Hand weapon available";
            }
            if (pawn.Current == null)
            {
                color = BlockedSlotColor;
                return "No hand weapon";
            }
            if (hasHandWish)
            {
                color = HandSlotColor;
                return "Hand upgrade available";
            }
            if (pawn.SidearmState == null)
            {
                color = new Color(0.78f, 0.78f, 0.78f);
                return "Hand equipped";
            }
            if (!manageSidearms)
            {
                color = new Color(0.72f, 0.72f, 0.72f);
                return hasSidearmOne || hasSidearmTwo
                    ? "Sidearm management off"
                    : "Sidearms off";
            }

            if (!hasSidearmOne)
            {
                if (BestReadyBackup(pawn) != null)
                {
                    color = BackupSlotColor;
                    return "Sidearm 1 available";
                }
                color = BlockedSlotColor;
                return pawn.SidearmCandidates.Count == 0
                    ? "No Sidearm 1"
                    : "No usable Sidearm 1";
            }
            if (sidearmOneUpgrade != null)
            {
                color = BackupSlotColor;
                return "Sidearm 1 upgrade available";
            }
            if (!hasSidearmTwo)
            {
                if (BestReadySidearmTwo(pawn) != null)
                {
                    color = BackupSlotColor;
                    return "Sidearm 2 available";
                }
                bool useful = HasUsefulSidearmTwoCandidate(pawn);
                color = useful
                    ? BlockedSlotColor
                    : new Color(0.78f, 0.78f, 0.78f);
                return useful ? "No usable Sidearm 2" : "No useful Sidearm 2";
            }
            if (sidearmTwoUpgrade != null)
            {
                color = BackupSlotColor;
                return "Sidearm 2 upgrade available";
            }

            color = new Color(0.78f, 0.78f, 0.78f);
            return "Fully equipped";
        }

        private void DrawPawnDetail(Rect rect, PawnAnalysis pawn)
        {
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(rect.x, rect.y, rect.width, 30f), pawn.Pawn.LabelShort);
            Text.Font = GameFont.Small;

            float y = rect.y + 30f;
            bool handTypeEditable = !pawn.HandTypeFromSimpleSidearms;
            Rect handLine = new Rect(rect.x, y,
                handTypeEditable ? Mathf.Max(40f, rect.width - 106f) : rect.width, 22f);
            string handTypeLabel = pawn.RoleIsRanged.HasValue
                ? (pawn.RoleIsRanged.Value ? "ranged" : "melee")
                : "not set";
            string handSource = string.IsNullOrEmpty(pawn.RoleSource)
                ? string.Empty
                : " (" + pawn.RoleSource + ")";
            DrawColoredLine(handLine,
                string.Format("Hand type: {0}{1}", handTypeLabel, handSource),
                new Color(0.78f, 0.86f, 0.96f));
            TipCell(handLine, string.Format(
                "Source: {0}. Current hand weapon score: {1:0}.",
                string.IsNullOrEmpty(pawn.RoleSource) ? "automatic" : pawn.RoleSource,
                pawn.CurrentScore));
            if (handTypeEditable)
            {
                Rect typeButton = new Rect(rect.xMax - 96f, y + 1f, 96f, 20f);
                if (Widgets.ButtonText(typeButton, "Change type"))
                {
                    OpenHandTypeMenu(pawn);
                }
                TooltipHandler.TipRegion(typeButton,
                    "Choose this colonist's hand type. Auto respects a bonded weapon, then a worn shield belt, Brawler, the higher Shooting/Melee passion and finally skill; melee needs a 3-level advantage, otherwise ranged is the default. Your manual choice always wins.");
            }
            y += 22f;

            if (pawn.HandTypeMismatch && pawn.RoleIsRanged.HasValue)
            {
                string from = pawn.Current != null && pawn.Current.def != null &&
                              pawn.Current.def.IsMeleeWeapon
                    ? "melee"
                    : "ranged";
                string to = pawn.RoleIsRanged.Value ? "ranged" : "melee";
                string mismatch = pawn.TopReady == null
                    ? string.Format("Hand type mismatch: no {0} weapon available; keeping the {1} weapon.", to, from)
                    : string.Format("Hand type mismatch: switching from {0} to {1}.", from, to);
                DrawColoredLine(new Rect(rect.x, y, rect.width, 22f), mismatch,
                    new Color(1f, 0.82f, 0.45f));
                y += 22f;
            }

            if (pawn.DrawnSidearm)
            {
                ArmorySettings activeSettings = ArmoryMod.Settings;
                float sidearmThreshold = activeSettings == null
                    ? 0.1f
                    : activeSettings.upgradeThreshold;
                bool currentNoGap = pawn.Current == pawn.BestCarriedSidearmTwo &&
                                    !pawn.IsCarriedSidearmTwoUseful(sidearmThreshold);
                string text;
                if (pawn.CombatSidearmDraw)
                {
                    text = "Drawn sidearm: " + pawn.DrawnSidearmName +
                           ". Armory waits for Simple Sidearms to stow it before changing weapons.";
                }
                else if (AlignSimpleSidearmsActive())
                {
                    text = "Sidearm in hand: " + pawn.DrawnSidearmName +
                           ". Armory is aligning Simple Sidearms' default hand with " +
                           pawn.LogicalHand.LabelCap + " and restoring it.";
                    if (currentNoGap && (activeSettings == null || activeSettings.manageSidearms))
                    {
                        text += " The no-gap sidearm will then be removed.";
                    }
                }
                else if (!pawn.PlannedHandRemembered && pawn.LogicalHand != null)
                {
                    text = "Sidearm in hand: " + pawn.DrawnSidearmName +
                           ". Simple Sidearms has not remembered the planned hand " +
                           pawn.LogicalHand.LabelCap +
                           ". Click it in the Simple Sidearms gizmo to remember it; " +
                           "Armory does not rewrite that list.";
                }
                else if (currentNoGap && activeSettings != null && !activeSettings.manageSidearms)
                {
                    text = "Sidearm in hand: " + pawn.DrawnSidearmName +
                           ". It no longer fills a range gap, but sidearm management is off.";
                }
                else if (currentNoGap)
                {
                    text = "Sidearm in hand: " + pawn.DrawnSidearmName +
                           ". It no longer fills a range gap; Armory is restoring the hand " +
                           "and will remove it.";
                }
                else if (pawn.CurrentSidearmRemembered)
                {
                    text = "Sidearm in hand: " + pawn.DrawnSidearmName +
                           ". Simple Sidearms keeps this weapon in hand outside combat; " +
                           "Armory leaves it alone.";
                    if (!pawn.PlannedHandRemembered && pawn.LogicalHand != null)
                    {
                        text += " The planned hand " + pawn.LogicalHand.LabelCap +
                                " is not remembered; click it in the Simple Sidearms gizmo " +
                                "to remember it.";
                    }
                }
                else
                {
                    text = "Sidearm in hand: " + pawn.DrawnSidearmName + ". " +
                           (activeSettings != null && !activeSettings.manageSidearms
                               ? "Sidearm management is off."
                               : "Armory is restoring the hand weapon.");
                }
                DrawColoredLine(new Rect(rect.x, y, rect.width, 22f), text,
                    new Color(0.66f, 0.84f, 0.95f));
                y += 22f;
            }

            if (pawn.RoleIsRanged == true)
            {
                string roleText = string.Format("Ranged role: {0} ({1}, prefers ~{2} tiles)",
                    CombatScoring.Label(pawn.CombatRole),
                    pawn.RoleOverridden ? "manual override" : "automatic",
                    pawn.PreferredRange);
                DrawColoredLine(new Rect(rect.x, y, Mathf.Max(40f, rect.width - 106f), 22f),
                    roleText, new Color(0.78f, 0.86f, 0.96f));
                Rect roleButton = new Rect(rect.xMax - 96f, y + 1f, 96f, 20f);
                if (Widgets.ButtonText(roleButton, "Change range"))
                {
                    OpenCombatRoleMenu(pawn);
                }
                TooltipHandler.TipRegion(roleButton,
                    "Choose this colonist's preferred engagement distance. Automatic uses the accuracy curve, skill and genes.");
                y += 26f;
            }

            if (!SimpleSidearmsAdapter.Active)
            {
                DrawColoredLine(new Rect(rect.x, y, rect.width, 22f),
                    "Sidearm slots: require Simple Sidearms.",
                    new Color(0.68f, 0.72f, 0.78f));
                y += 22f;
            }
            else if (pawn.SidearmState == null)
            {
                DrawColoredLine(new Rect(rect.x, y, rect.width, 22f),
                    "Sidearm slots: Simple Sidearms sidearm data is unavailable for this colonist.",
                    new Color(0.68f, 0.72f, 0.78f));
                y += 22f;
            }

            if (!string.IsNullOrEmpty(pawn.AutomationNote))
            {
                DrawColoredLine(new Rect(rect.x, y, rect.width, 22f),
                    (pawn.AutomationBlocked ? "Automation blocked: " : "Automation paused: ") +
                    pawn.AutomationNote,
                    pawn.AutomationBlocked
                        ? new Color(1f, 0.72f, 0.55f)
                        : new Color(1f, 0.82f, 0.45f));
                y += 22f;
            }

            if (pawn.HandLocked)
            {
                string handLockText = pawn.SidearmState != null && WaitsForHandType(pawn)
                    ? "Hand locked: bonded weapon. Sidearms wait for the hand type to match."
                    : "Hand locked: bonded weapon in hand. Armory will not replace it; sidearms still run.";
                DrawColoredLine(new Rect(rect.x, y, rect.width, 22f), handLockText,
                    new Color(1f, 0.82f, 0.45f));
                y += 22f;
            }
            else if (pawn.Pawn.equipment != null && pawn.Pawn.equipment.bondedWeapon != null)
            {
                DrawColoredLine(new Rect(rect.x, y, rect.width, 22f),
                    "Bonded persona weapon not in hand: another weapon may cause a mood penalty.",
                    new Color(1f, 0.82f, 0.45f));
                y += 22f;
            }

            if (pawn.Sidearms.Count > 0)
            {
                DrawColoredLine(new Rect(rect.x, y, rect.width, 22f),
                    "Carried weapons: " + pawn.SidearmText, new Color(0.75f, 0.82f, 0.92f));
                y += 22f;
            }

            if (pawn.SidearmState != null)
            {
                bool veto = pawn.SidearmState.AutomationVeto && SimpleSidearmsAdapter.RespectEnabled;
                string summary = pawn.SidearmState.Summary();
                string first = summary;
                string second = null;
                int split = summary.IndexOf(" | ");
                if (split >= 0)
                {
                    first = summary.Substring(0, split);
                    second = summary.Substring(split + 3);
                }
                if (veto)
                {
                    first += "  -  Armory will not change the hand weapon";
                }

                Color sidearmColor = veto
                    ? new Color(1f, 0.8f, 0.42f)
                    : new Color(0.72f, 0.82f, 0.92f);
                DrawColoredLine(new Rect(rect.x, y, rect.width, 22f),
                    "Simple Sidearms · " + first, sidearmColor);
                y += 22f;

                if (second != null)
                {
                    DrawColoredLine(new Rect(rect.x + 14f, y, rect.width - 14f, 22f),
                        second, sidearmColor);
                    y += 22f;
                }
            }

            if (!pawn.Available)
            {
                DrawColoredLine(new Rect(rect.x, y, rect.width, 22f),
                    "Unavailable: " + pawn.UnavailableReason + ". Preferences are shown for reference.",
                    new Color(0.72f, 0.72f, 0.72f));
                y += 22f;
            }

            Candidate bestReady = pawn.TopReady;
            Candidate bestAny = pawn.TopOverall;
            if (bestReady != null && !IsHandReady(pawn, bestReady, out _))
            {
                bestReady = null;
            }
            float threshold = ArmoryMod.Settings == null ? 0.10f : ArmoryMod.Settings.upgradeThreshold;
            float baselineScore = pawn.HandBaselineScore;

            visibleRanked.Clear();
            bool showBlocked = (ArmoryMod.Settings == null || ArmoryMod.Settings.showBlocked) || !pawn.Available;
            for (int i = 0; i < pawn.Ranked.Count; i++)
            {
                if (showBlocked || pawn.Ranked[i].Ready)
                {
                    visibleRanked.Add(pawn.Ranked[i]);
                }
            }

            int configuredLimit = ArmoryMod.Settings == null
                ? 15
                : ArmoryMod.Settings.EffectiveMaxCandidates;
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

            float worstBackup;
            bool hasReplacementBackup = TryGetReplacementBackup(pawn, out worstBackup);
            float backupMinimum = Mathf.Max(worstBackup, 0.01f) * (1f + threshold);
            int backupLimit = Mathf.Min(pawn.SidearmCandidates.Count, SidearmDisplayLimit);
            bool manageBackups = ArmoryMod.Settings == null || ArmoryMod.Settings.manageSidearms;
            bool replaceWorse = manageBackups &&
                                (ArmoryMod.Settings == null || ArmoryMod.Settings.replaceWorseSidearms);
            string backupType = pawn.RoleIsRanged.HasValue
                ? (pawn.RoleIsRanged.Value ? "melee" : "ranged")
                : "opposite type";

            Rect scrollRect = new Rect(rect.x, y, rect.width, Mathf.Max(40f, rect.yMax - y));
            float width = scrollRect.width - 20f;
            float contentHeight = PawnDetailHeight(pawn, limit, showBlocked);
            Widgets.BeginScrollView(scrollRect, ref pawnDetailScroll, new Rect(0f, 0f, width, contentHeight));

            float cursor = 0f;
            string handType = pawn.RoleIsRanged.HasValue
                ? (pawn.RoleIsRanged.Value ? "ranged" : "melee")
                : "not set";
            SectionHeader(ref cursor, width, "Hand slot (" + handType + ")");

            if (bestReady != null)
            {
                string comparison = pawn.HandTypeMismatch
                    ? "type switch"
                    : FormatPct(pawn.TopReadyDeltaPct) + " vs current";
                DrawColoredLine(new Rect(0f, cursor, width, 22f),
                    string.Format("Best available: {0}    Score {1:0}  ({2})",
                        bestReady.Weapon.Label, bestReady.Score, comparison),
                    new Color(0.75f, 0.92f, 0.75f));
                cursor += 22f;

                bool belowThreshold = baselineScore > 0.01f &&
                                      bestReady.Score <= baselineScore * (1f + threshold);
                if (belowThreshold)
                {
                    ThingWithComps baselineWeapon = pawn.HandBaselineWeapon;
                    string baselineLabel = baselineWeapon == null
                        ? "current weapon"
                        : baselineWeapon.LabelCap +
                          (pawn.DrawnSidearm && baselineWeapon == pawn.LogicalHand
                              ? pawn.CombatSidearmDraw ? " (stowed hand)" : " (planned hand)"
                              : baselineWeapon != pawn.Current ? " (carried hand)" : string.Empty);
                    float delta = bestReady.Score / baselineScore - 1f;
                    int percent = Mathf.Max(1, Mathf.RoundToInt(Mathf.Abs(delta) * 100f));
                    int thresholdPercent = Mathf.RoundToInt(threshold * 100f);
                    string thresholdText = delta > 0f
                        ? string.Format("only {0}% better (required: {1}%)", percent, thresholdPercent)
                        : string.Format("{0}% worse", percent);
                    DrawColoredLine(new Rect(0f, cursor, width, 22f),
                        string.Format("Keeping {0}: best alternative is {1}.",
                            baselineLabel, thresholdText),
                        new Color(1f, 0.85f, 0.5f));
                    cursor += 22f;
                }
            }
            else
            {
                string text = !pawn.Available
                    ? "Cannot equip while unavailable."
                    : bestAny == null ? "No hand-slot weapons on this map." : "No usable hand weapon: every candidate is blocked.";
                DrawColoredLine(new Rect(0f, cursor, width, 22f), text,
                    new Color(1f, 0.7f, 0.7f));
                cursor += 22f;
            }

            if (bestAny != null && (bestReady == null || bestAny != bestReady))
            {
                string bestAnyReason;
                bool bestAnyReady = IsHandReady(pawn, bestAny, out bestAnyReason);
                string comparison = pawn.HandTypeMismatch
                    ? "type switch"
                    : FormatPct(pawn.DeltaPct(bestAny)) + " vs current";
                DrawColoredLine(new Rect(0f, cursor, width, 22f),
                    string.Format("Highest-scoring hand weapon: {0}    Score {1:0}  ({2})  - {3}",
                        bestAny.Weapon.Label, bestAny.Score, comparison,
                        bestAnyReady ? "can equip" : bestAnyReason),
                    bestAnyReady ? Color.white : new Color(1f, 0.8f, 0.42f));
                cursor += 22f;
            }

            Widgets.DrawLineHorizontal(0f, cursor, width);
            cursor += 8f;

            if (limit > 0)
            {
                Color columnColor = new Color(0.62f, 0.62f, 0.62f);
                DrawCell(new Rect(32f, cursor, Mathf.Max(40f, width - 332f), 18f),
                    "Weapon", TextAnchor.MiddleLeft, GameFont.Tiny, columnColor);
                DrawCell(new Rect(width - 292f, cursor, 170f, 18f),
                    "Status", TextAnchor.MiddleLeft, GameFont.Tiny, columnColor);
                DrawCell(new Rect(width - 122f, cursor, 48f, 18f),
                    "Score", TextAnchor.MiddleRight, GameFont.Tiny, columnColor);
                DrawCell(new Rect(width - 70f, cursor, 66f, 18f),
                    "vs current", TextAnchor.MiddleRight, GameFont.Tiny, columnColor);
                cursor += 18f;
            }

            for (int i = 0; i < limit; i++)
            {
                Candidate candidate = visibleRanked[i];
                Rect row = new Rect(0f, cursor, width, 22f);
                if (selectedCandidate == i)
                {
                    Widgets.DrawBoxSolid(row, new Color(1f, 1f, 1f, 0.13f));
                }
                else
                {
                    Widgets.DrawHighlightIfMouseover(row);
                }
                if (Widgets.ButtonInvisible(row))
                {
                    selectedCandidate = selectedCandidate == i ? -1 : i;
                }

                DrawCell(new Rect(4f, cursor, 24f, 22f), (i + 1) + ".", TextAnchor.MiddleRight);
                Rect candidateLabel = new Rect(32f, cursor, Mathf.Max(40f, width - 332f), 22f);
                DrawCell(candidateLabel, candidate.Weapon.Label, TextAnchor.MiddleLeft);
                TipCell(candidateLabel, candidate.Weapon.Label);
                string handReason;
                bool handReady = IsHandReady(pawn, candidate, out handReason);
                string status = handReady ? "Can equip" : handReason;
                Rect candidateStatus = new Rect(width - 292f, cursor, 170f, 22f);
                DrawCell(candidateStatus, status, TextAnchor.MiddleLeft,
                    GameFont.Small, handReady ? StatusColor(candidate) : BlockedSlotColor);
                TipCell(candidateStatus, status);
                Rect candidateScore = new Rect(width - 122f, cursor, 48f, 22f);
                DrawCell(candidateScore, candidate.Score.ToString("0"), TextAnchor.MiddleRight);
                TipCell(candidateScore, "Combat score for this colonist.");
                Rect candidateDelta = new Rect(width - 70f, cursor, 66f, 22f);
                DrawCell(candidateDelta, pawn.HandTypeMismatch
                        ? "switch"
                        : FormatPct(pawn.DeltaPct(candidate)),
                    TextAnchor.MiddleRight);
                TipCell(candidateDelta, pawn.HandTypeMismatch
                    ? "This candidate is the chosen hand type; the equipped weapon is the other type."
                    : pawn.HandBaselineScore <= 0.01f
                        ? "The colonist has no hand weapon; this would fill the empty slot."
                        : "Compared with the current hand weapon for this colonist.");
                cursor += 22f;

                if (selectedCandidate == i)
                {
                    DrawLedger(ref cursor, width, pawn, candidate);
                }
            }

            if (limit < visibleRanked.Count)
            {
                DrawCell(new Rect(32f, cursor, width - 32f, 20f),
                    string.Format("... {0} more (Settings > Armory)", visibleRanked.Count - limit),
                    TextAnchor.MiddleLeft, GameFont.Tiny, new Color(0.65f, 0.65f, 0.65f));
                cursor += 20f;
            }

            if (pawn.Incompatible.Count > 0)
            {
                cursor += 8f;
                SectionHeader(ref cursor, width, "Cannot equip (" + pawn.Incompatible.Count + ")");
                int incompatibleLimit = Mathf.Min(pawn.Incompatible.Count, 40);
                for (int i = 0; i < incompatibleLimit; i++)
                {
                    Candidate blocked = pawn.Incompatible[i];
                    DrawCell(new Rect(32f, cursor, Mathf.Max(40f, width - 244f), 22f),
                        blocked.Weapon.Label, TextAnchor.MiddleLeft);
                    DrawCell(new Rect(width - 204f, cursor, 200f, 22f), blocked.Blocker,
                        TextAnchor.MiddleLeft, GameFont.Small, new Color(1f, 0.55f, 0.55f));
                    cursor += 22f;
                }
            }

            if (pawn.SidearmState != null)
            {
                cursor += 8f;
                SectionHeader(ref cursor, width, "Sidearm 1 (" + backupType + ")");

                string waitReason = SidearmWaitReason(pawn);
                if (waitReason != null)
                {
                    DrawCell(new Rect(4f, cursor, width - 8f, 18f), waitReason,
                        TextAnchor.MiddleLeft, GameFont.Tiny, new Color(1f, 0.82f, 0.45f));
                    cursor += 18f;
                }

                string backupRule = !manageBackups
                    ? "Sidearm management is off (Settings > Armory)."
                    : "Armory keeps one " + backupType + " sidearm.";
                DrawCell(new Rect(4f, cursor, width - 8f, 18f),
                    "Carried Sidearm 1: " + CarriedLabel(pawn.Pawn, pawn.BestCarriedBackup),
                    TextAnchor.MiddleLeft, GameFont.Tiny, new Color(0.72f, 0.72f, 0.72f));
                cursor += 18f;
                if (SidearmOneExtraCount(pawn) > 0)
                {
                    DrawCell(new Rect(4f, cursor, width - 8f, 18f),
                        "Extra Sidearm 1: " + ExtraCleanupText(pawn),
                        TextAnchor.MiddleLeft, GameFont.Tiny, BlockedSlotColor);
                    cursor += 18f;
                }
                DrawCell(new Rect(4f, cursor, width - 8f, 18f), backupRule,
                    TextAnchor.MiddleLeft, GameFont.Tiny, new Color(0.68f, 0.68f, 0.68f));
                cursor += 18f;
                if (manageBackups)
                {
                    DrawCell(new Rect(4f, cursor, width - 8f, 18f),
                        replaceWorse
                            ? "Upgrades replace Sidearm 1 when a better one is available."
                            : "New sidearms are added but never upgraded.",
                        TextAnchor.MiddleLeft, GameFont.Tiny, new Color(0.68f, 0.68f, 0.68f));
                    cursor += 18f;
                }

                if (pawn.SidearmCandidates.Count == 0)
                {
                    string message = !SimpleSidearmsAdapter.CanCheckSidearms
                        ? "Simple Sidearms sidearm checks are unavailable; candidates cannot be evaluated."
                        : "No loose " + backupType + " weapons on this map.";
                    DrawCell(new Rect(4f, cursor, width - 8f, 20f), message,
                        TextAnchor.MiddleLeft, GameFont.Tiny, new Color(0.68f, 0.68f, 0.68f));
                    cursor += 20f;
                }

                if (backupLimit > 0)
                {
                    Color columnColor = new Color(0.62f, 0.62f, 0.62f);
                    DrawCell(new Rect(32f, cursor, Mathf.Max(40f, width - 304f), 18f),
                        "Weapon", TextAnchor.MiddleLeft, GameFont.Tiny, columnColor);
                    DrawCell(new Rect(width - 264f, cursor, 200f, 18f),
                        "Status", TextAnchor.MiddleLeft, GameFont.Tiny, columnColor);
                    DrawCell(new Rect(width - 56f, cursor, 48f, 18f),
                        "Score", TextAnchor.MiddleRight, GameFont.Tiny, columnColor);
                    cursor += 18f;
                }

                for (int i = 0; i < backupLimit; i++)
                {
                    SidearmCandidate candidate = pawn.SidearmCandidates[i];
                    string worldReason = null;
                    bool worldBlocked = (candidate.Ready || candidate.UpgradeAfterDrop) &&
                                        !IsSidearmWorldReady(pawn, candidate, out worldReason);
                    bool upgrade = manageBackups && hasReplacementBackup && replaceWorse &&
                                   !candidate.AlreadyCarried &&
                                   candidate.SlotScore > backupMinimum &&
                                   (candidate.Ready || candidate.UpgradeAfterDrop);
                    upgrade &= !worldBlocked;
                    bool suppressed = upgrade &&
                        ArmoryPlanner.IsUpgradeSuppressed(pawn.Pawn, candidate.Weapon.Thing);
                    upgrade &= !suppressed;
                    string status;
                    if (suppressed)
                    {
                        status = "Recent upgrade failed";
                    }
                    else if (worldBlocked)
                    {
                        status = worldReason;
                    }
                    else if (candidate.Ready)
                    {
                        status = upgrade ? "Upgrade Sidearm 1" : "Can equip";
                    }
                    else
                    {
                        status = upgrade ? "Upgrade, replaces current" : candidate.Blocker;
                    }
                    Color statusColor = upgrade
                        ? new Color(0.66f, 0.84f, 0.95f)
                        : suppressed || worldBlocked || !candidate.Ready
                            ? new Color(1f, 0.8f, 0.42f)
                            : new Color(0.7f, 0.9f, 0.7f);

                    DrawCell(new Rect(4f, cursor, 24f, 22f), (i + 1) + ".", TextAnchor.MiddleRight);
                    Rect backupLabel = new Rect(32f, cursor, Mathf.Max(40f, width - 304f), 22f);
                    DrawCell(backupLabel, candidate.Weapon.Label, TextAnchor.MiddleLeft);
                    TipCell(backupLabel, candidate.Weapon.Label);
                    Rect backupStatus = new Rect(width - 264f, cursor, 200f, 22f);
                    DrawCell(backupStatus, status, TextAnchor.MiddleLeft, GameFont.Small, statusColor);
                    TipCell(backupStatus, status);
                    Rect backupScore = new Rect(width - 56f, cursor, 48f, 22f);
                    DrawCell(backupScore, candidate.SlotScore.ToString("0"), TextAnchor.MiddleRight);
                    TipCell(backupScore, "Combat score for this colonist.");
                    cursor += 22f;
                }

                if (pawn.SidearmCandidates.Count > backupLimit)
                {
                    DrawCell(new Rect(32f, cursor, width - 32f, 18f),
                        string.Format("... {0} more (Settings > Armory)",
                            pawn.SidearmCandidates.Count - backupLimit),
                        TextAnchor.MiddleLeft, GameFont.Tiny, new Color(0.65f, 0.65f, 0.65f));
                    cursor += 18f;
                }
            }

            if (pawn.SidearmState != null)
            {
                cursor += 8f;
                SectionHeader(ref cursor, width, "Sidearm 2 (ranged complement)");
                DrawCell(new Rect(4f, cursor, width - 8f, 18f),
                    "Carried Sidearm 2: " + CarriedLabel(pawn.Pawn, pawn.BestCarriedSidearmTwo),
                    TextAnchor.MiddleLeft, GameFont.Tiny, new Color(0.72f, 0.72f, 0.72f));
                cursor += 18f;
                if (pawn.BestCarriedSidearmTwo != null)
                {
                    string coverage = string.IsNullOrEmpty(pawn.CarriedSidearmTwoText)
                        ? "No useful range gap."
                        : pawn.CarriedSidearmTwoText;
                    DrawCell(new Rect(4f, cursor, width - 8f, 18f), "Coverage: " + coverage,
                        TextAnchor.MiddleLeft, GameFont.Tiny, new Color(0.68f, 0.68f, 0.68f));
                    cursor += 18f;
                }
                if (!manageBackups)
                {
                    DrawCell(new Rect(4f, cursor, width - 8f, 18f),
                        "Sidearm management is off (Settings > Armory).",
                        TextAnchor.MiddleLeft, GameFont.Tiny, new Color(0.68f, 0.68f, 0.68f));
                    cursor += 18f;
                }
                else if (pawn.BestCarriedBackup == null)
                {
                    DrawCell(new Rect(4f, cursor, width - 8f, 18f),
                        "Sidearm 2 waits for Sidearm 1.",
                        TextAnchor.MiddleLeft, GameFont.Tiny, new Color(0.68f, 0.68f, 0.68f));
                    cursor += 18f;
                }

                int sidearmTwoLimit = Mathf.Min(pawn.SidearmTwoCandidates.Count,
                    SidearmDisplayLimit);
                if (pawn.BestCarriedBackup != null && sidearmTwoLimit > 0)
                {
                    Color columnColor = new Color(0.62f, 0.62f, 0.62f);
                    DrawCell(new Rect(32f, cursor, Mathf.Max(40f, width - 344f), 18f),
                        "Weapon", TextAnchor.MiddleLeft, GameFont.Tiny, columnColor);
                    DrawCell(new Rect(width - 304f, cursor, 240f, 18f),
                        "Status", TextAnchor.MiddleLeft, GameFont.Tiny, columnColor);
                    DrawCell(new Rect(width - 56f, cursor, 48f, 18f),
                        "Gain", TextAnchor.MiddleRight, GameFont.Tiny, columnColor);
                    cursor += 18f;
                }

                float sidearmTwoThreshold = ArmoryMod.Settings == null
                    ? 0.1f
                    : ArmoryMod.Settings.upgradeThreshold;
                for (int i = 0; i < sidearmTwoLimit; i++)
                {
                    SidearmCandidate candidate = pawn.SidearmTwoCandidates[i];
                    bool useful = IsUsefulSidearmTwo(candidate, sidearmTwoThreshold);
                    string worldReason = null;
                    bool worldBlocked = (candidate.Ready || candidate.UpgradeAfterDrop) &&
                                        !IsSidearmWorldReady(pawn, candidate, out worldReason);
                    bool upgrade = manageBackups && pawn.BestCarriedSidearmTwo != null &&
                                   IsDroppableBackup(pawn.BestCarriedSidearmTwo) &&
                                   replaceWorse && useful &&
                                   (candidate.Ready || candidate.UpgradeAfterDrop) &&
                                   candidate.SlotScore >
                                   Mathf.Max(pawn.CarriedSidearmTwoCoverage, 0.01f) *
                                   (1f + sidearmTwoThreshold);
                    upgrade &= !worldBlocked;
                    bool suppressed = upgrade &&
                        ArmoryPlanner.IsUpgradeSuppressed(pawn.Pawn, candidate.Weapon.Thing);
                    upgrade &= !suppressed;
                    string status;
                    string statusTip;
                    Color statusColor;
                    if (suppressed)
                    {
                        status = "Recent upgrade failed";
                        statusTip = "A recent drop-first upgrade failed. Automatic retries " +
                                    "for this weapon are temporarily paused.";
                        statusColor = new Color(1f, 0.8f, 0.42f);
                    }
                    else if (!useful)
                    {
                        bool lowGain = candidate.ComplementBand.HasValue;
                        status = lowGain ? "Low gain" : "No useful gap";
                        statusTip = lowGain
                            ? string.Format(
                                "Only {0} better in the {1} band, below the {2} minimum " +
                                "upgrade gain. Armory would not add it.",
                                FormatPct(candidate.ComplementGain),
                                SidearmCoverageModel.BandLabel(candidate.ComplementBand.Value),
                                FormatPct(sidearmTwoThreshold))
                            : "Armory will not add this weapon: it does not close a gap " +
                              "between the Hand and Sidearm 1 range profiles.";
                        statusColor = new Color(0.68f, 0.68f, 0.68f);
                    }
                    else if (worldBlocked)
                    {
                        status = worldReason;
                        statusTip = worldReason;
                        statusColor = new Color(1f, 0.8f, 0.42f);
                    }
                    else if (candidate.Ready)
                    {
                        status = upgrade ? "Upgrade Sidearm 2" : "Can equip";
                        statusTip = upgrade
                            ? "This weapon gives better range coverage than the carried " +
                              "Sidearm 2 and can replace it now."
                            : "Simple Sidearms allows this weapon in the Sidearm 2 slot.";
                        statusColor = upgrade
                            ? new Color(0.66f, 0.84f, 0.95f)
                            : new Color(0.7f, 0.9f, 0.7f);
                    }
                    else
                    {
                        status = upgrade ? "Upgrade, replaces current" : candidate.Blocker;
                        statusTip = upgrade
                            ? "Dropping the carried Sidearm 2 would make room for this " +
                              "better ranged complement."
                            : candidate.Blocker;
                        statusColor = upgrade
                            ? new Color(0.66f, 0.84f, 0.95f)
                            : new Color(1f, 0.8f, 0.42f);
                    }

                    DrawCell(new Rect(4f, cursor, 24f, 22f), (i + 1) + ".", TextAnchor.MiddleRight);
                    Rect label = new Rect(32f, cursor, Mathf.Max(40f, width - 344f), 22f);
                    DrawCell(label, candidate.Weapon.Label, TextAnchor.MiddleLeft);
                    TipCell(label, candidate.Weapon.Label);
                    Rect statusRect = new Rect(width - 304f, cursor, 240f, 22f);
                    DrawCell(statusRect, status, TextAnchor.MiddleLeft, GameFont.Small, statusColor);
                    TipCell(statusRect, statusTip);
                    Rect gainRect = new Rect(width - 56f, cursor, 48f, 22f);
                    string gain = candidate.ComplementBand.HasValue
                        ? FormatPct(candidate.ComplementGain)
                        : "-";
                    DrawCell(gainRect, gain, TextAnchor.MiddleRight);
                    TipCell(gainRect, candidate.ComplementBand.HasValue
                        ? "Estimated improvement in the " +
                          SidearmCoverageModel.BandLabel(candidate.ComplementBand.Value) +
                          " band (" +
                          SidearmCoverageModel.BandRangeText(candidate.ComplementBand.Value) +
                          " tiles)."
                        : "No useful range gap for this weapon.");
                    cursor += 22f;
                }

                if (pawn.SidearmTwoCandidates.Count > sidearmTwoLimit)
                {
                    DrawCell(new Rect(32f, cursor, width - 32f, 18f),
                        string.Format("... {0} more (Settings > Armory)",
                            pawn.SidearmTwoCandidates.Count - sidearmTwoLimit),
                        TextAnchor.MiddleLeft, GameFont.Tiny, new Color(0.65f, 0.65f, 0.65f));
                    cursor += 18f;
                }
            }

            Widgets.EndScrollView();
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

        private float PawnDetailHeight(PawnAnalysis pawn, int limit, bool showBlocked)
        {
            float height = 26f + 66f + limit * 22f;
            if (limit > 0)
            {
                height += 18f;
            }
            if (pawn.HandTypeMismatch)
            {
                height += 22f;
            }
            if (pawn.RoleIsRanged == true)
            {
                height += 26f;
            }
            if (!SimpleSidearmsAdapter.Active || pawn.SidearmState == null)
            {
                height += 22f;
            }
            if (limit < visibleRanked.Count)
            {
                height += 20f;
            }
            if (selectedCandidate >= 0 && selectedCandidate < limit)
            {
                height += LedgerHeight(visibleRanked[selectedCandidate]) + 24f;
            }
            if (pawn.Incompatible.Count > 0)
            {
                height += 34f + Mathf.Min(pawn.Incompatible.Count, 40) * 22f;
            }
            if (pawn.SidearmState != null)
            {
                int backupCount = Mathf.Min(pawn.SidearmCandidates.Count, SidearmDisplayLimit);
                int sidearmTwoCount = Mathf.Min(pawn.SidearmTwoCandidates.Count,
                    SidearmDisplayLimit);
                bool manageBackups = ArmoryMod.Settings == null || ArmoryMod.Settings.manageSidearms;
                height += 8f + 26f + 18f + 18f + backupCount * 22f;
                if (SidearmOneExtraCount(pawn) > 0)
                {
                    height += 18f;
                }
                if (manageBackups)
                {
                    height += 18f;
                }
                if (backupCount > 0)
                {
                    height += 18f;
                }
                if (SidearmWaitReason(pawn) != null)
                {
                    height += 18f;
                }
                if (pawn.SidearmCandidates.Count == 0)
                {
                    height += 20f;
                }
                if (pawn.SidearmCandidates.Count > backupCount)
                {
                    height += 18f;
                }

                height += 8f + 26f + 18f * 2 + sidearmTwoCount * 22f;
                if (pawn.BestCarriedSidearmTwo != null)
                {
                    height += 18f;
                }
                if (!manageBackups || pawn.BestCarriedBackup == null)
                {
                    height += 18f;
                }
                if (sidearmTwoCount > 0)
                {
                    height += 18f;
                }
                if (pawn.SidearmTwoCandidates.Count > sidearmTwoCount)
                {
                    height += 18f;
                }
            }
            return height + 20f;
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
            GUI.color = new Color(0.78f, 0.87f, 0.96f);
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
                : pawn.BestCarriedPrimary != null && pawn.BestCarriedPrimary != pawn.Current &&
                  candidate.Score <= pawn.BestCarriedPrimaryScore
                    ? "Below the best carried hand weapon, so Armory will not equip it."
                    : pawn.DeltaPct(candidate) >= 0f
                        ? "Better than the current hand weapon."
                        : "Worse than the current hand weapon.";
            DrawCell(new Rect(38f, cursor, Mathf.Max(40f, width - 46f), 18f), verdict,
                TextAnchor.MiddleLeft, GameFont.Tiny);
            cursor += 22f;
            GUI.color = Color.white;
        }

        private static float LedgerHeight(Candidate candidate)
        {
            return (candidate.Ledger ?? string.Empty).Split('\n').Length * 18f + 40f;
        }

        // -------------------------------------------------------------- Weapons

        private void DrawWeapons(Rect area, ArmorySnapshot snapshot)
        {
            if (snapshot.WeaponRows.Count == 0)
            {
                Widgets.Label(area, "No loose weapons on this map.");
                return;
            }

            BuildWeaponView(snapshot);

            float listWidth = Mathf.Floor(area.width * 0.70f);
            Rect listRect = new Rect(area.x, area.y, listWidth, area.height);
            Rect detailRect = new Rect(listRect.xMax + 8f, area.y, area.width - listWidth - 8f, area.height);

            Widgets.DrawBoxSolid(listRect, new Color(0.12f, 0.12f, 0.12f));
            Widgets.DrawBoxSolid(detailRect, new Color(0.12f, 0.12f, 0.12f));

            Rect inner = listRect.ContractedBy(6f);
            DrawCell(new Rect(inner.x, inner.y, inner.width, 18f),
                "Loose weapons only. Double-click a row to jump to it. DPSA is generic; Best use is colonist-fit.",
                TextAnchor.MiddleLeft, GameFont.Tiny, new Color(0.68f, 0.68f, 0.68f));
            Rect roleRow = new Rect(inner.x, inner.y + 20f, inner.width, 24f);
            if (DrawRoleButtons(roleRow, ref weaponRoleFilter, "weapon"))
            {
                weaponSort = WeaponSort.Best;
                weaponSortDesc = true;
                BuildWeaponView(snapshot);
            }

            Rect scrollRect = new Rect(inner.x, inner.y + 46f + HeaderHeight, inner.width,
                inner.height - 46f - HeaderHeight);
            float rowWidth = scrollRect.width - 20f;
            DrawWeaponListHeader(new Rect(inner.x, inner.y + 46f, rowWidth, HeaderHeight));

            if (weaponView.Count == 0)
            {
                Widgets.Label(new Rect(inner.x, inner.y + 76f, inner.width, 24f),
                    "No loose weapon has a fit for this role.");
                return;
            }

            Widgets.BeginScrollView(scrollRect, ref weaponListScroll,
                new Rect(0f, 0f, rowWidth, weaponView.Count * RowHeight));

            Thing jumpThing = null;
            for (int i = 0; i < weaponView.Count; i++)
            {
                WeaponAnalysis row = weaponView[i];
                Rect rowRect = new Rect(0f, i * RowHeight, rowWidth, RowHeight);
                if (i == selectedWeapon)
                {
                    Widgets.DrawBoxSolid(rowRect, new Color(1f, 1f, 1f, 0.13f));
                }
                else
                {
                    Widgets.DrawHighlightIfMouseover(rowRect);
                }
                if (IsRowDoubleClick(rowRect))
                {
                    Event.current.Use();
                    jumpThing = row.Weapon.Thing;
                }
                if (Widgets.ButtonInvisible(rowRect))
                {
                    selectedWeapon = i;
                    selectedWeaponInfo = row.Weapon;
                    selectedWeaponThingId = row.Weapon.Thing == null
                        ? -1
                        : row.Weapon.Thing.thingIDNumber;
                    weaponDetailScroll = Vector2.zero;
                }

                DrawWeaponRow(rowRect, row, snapshot);
            }

            Widgets.EndScrollView();
            if (selectedWeapon >= 0 && selectedWeapon < weaponView.Count)
            {
                DrawWeaponDetail(detailRect.ContractedBy(8f), snapshot,
                    weaponView[selectedWeapon]);
            }
            if (jumpThing != null)
            {
                JumpToThing(jumpThing);
            }
        }

        private void BuildWeaponView(ArmorySnapshot snapshot)
        {
            weaponView.Clear();
            weaponViewScores.Clear();
            for (int i = 0; i < snapshot.WeaponRows.Count; i++)
            {
                WeaponAnalysis row = snapshot.WeaponRows[i];
                float score;
                if (weaponRoleFilter == RoleFilter.All)
                {
                    score = MaxExistingScore(row);
                }
                else
                {
                    RoleBest roleBest;
                    if (!TryBestForRole(snapshot, row, weaponRoleFilter, out roleBest))
                    {
                        continue;
                    }
                    score = roleBest.Score;
                }
                weaponView.Add(row);
                weaponViewScores[row] = score;
            }

            weaponView.Sort(CompareWeaponRows);

            if (selectedWeaponInfo == null && selectedWeaponThingId < 0)
            {
                selectedWeapon = 0;
                if (weaponView.Count > 0)
                {
                    selectedWeaponInfo = weaponView[0].Weapon;
                    selectedWeaponThingId = selectedWeaponInfo.Thing == null
                        ? -1
                        : selectedWeaponInfo.Thing.thingIDNumber;
                }
                return;
            }

            int selected = -1;
            for (int i = 0; i < weaponView.Count; i++)
            {
                ThingWithComps thing = weaponView[i].Weapon.Thing;
                if ((selectedWeaponThingId >= 0 && thing != null &&
                     thing.thingIDNumber == selectedWeaponThingId) ||
                    (selectedWeaponThingId < 0 && weaponView[i].Weapon == selectedWeaponInfo))
                {
                    selected = i;
                    break;
                }
            }
            if (selected < 0)
            {
                selected = 0;
                selectedWeaponInfo = weaponView.Count > 0 ? weaponView[0].Weapon : null;
                selectedWeaponThingId = selectedWeaponInfo == null ||
                                        selectedWeaponInfo.Thing == null
                    ? -1
                    : selectedWeaponInfo.Thing.thingIDNumber;
            }
            selectedWeapon = selected;
        }

        private int CompareWeaponRows(WeaponAnalysis a, WeaponAnalysis b)
        {
            int cmp;
            switch (weaponSort)
            {
                case WeaponSort.Dps:
                    cmp = Stat(a).RawDps.CompareTo(Stat(b).RawDps);
                    break;
                case WeaponSort.Dpsa:
                    cmp = Stat(a).Dpsa.CompareTo(Stat(b).Dpsa);
                    break;
                case WeaponSort.ArmorPen:
                    cmp = Stat(a).ArmorPen.CompareTo(Stat(b).ArmorPen);
                    break;
                case WeaponSort.AccTouch:
                    cmp = Stat(a).AccuracyTouch.CompareTo(Stat(b).AccuracyTouch);
                    break;
                case WeaponSort.AccShort:
                    cmp = Stat(a).AccuracyShort.CompareTo(Stat(b).AccuracyShort);
                    break;
                case WeaponSort.AccMedium:
                    cmp = Stat(a).AccuracyMedium.CompareTo(Stat(b).AccuracyMedium);
                    break;
                case WeaponSort.AccLong:
                    cmp = Stat(a).AccuracyLong.CompareTo(Stat(b).AccuracyLong);
                    break;
                case WeaponSort.Range:
                    cmp = Stat(a).Range.CompareTo(Stat(b).Range);
                    break;
                case WeaponSort.Value:
                    cmp = a.Weapon.MarketValue.CompareTo(b.Weapon.MarketValue);
                    break;
                case WeaponSort.Best:
                    cmp = WeaponScore(a).CompareTo(WeaponScore(b));
                    break;
                case WeaponSort.Label:
                    cmp = string.Compare(a.Weapon.Label, b.Weapon.Label,
                        System.StringComparison.OrdinalIgnoreCase);
                    break;
                default:
                    cmp = a.Weapon.Power.CompareTo(b.Weapon.Power);
                    break;
            }
            if (cmp == 0)
            {
                cmp = string.Compare(a.Weapon.Label, b.Weapon.Label,
                    System.StringComparison.OrdinalIgnoreCase);
            }
            return weaponSortDesc ? -cmp : cmp;
        }

        private static float MaxExistingScore(WeaponAnalysis row)
        {
            float best = row.BestHandScore;
            if (row.BestBackupScore > best)
            {
                best = row.BestBackupScore;
            }
            if (row.BestAnyHandScore > best)
            {
                best = row.BestAnyHandScore;
            }
            if (row.BestAnyBackupScore > best)
            {
                best = row.BestAnyBackupScore;
            }
            if (row.BestSidearmTwoScore > best)
            {
                best = row.BestSidearmTwoScore;
            }
            if (row.BestAnySidearmTwoScore > best)
            {
                best = row.BestAnySidearmTwoScore;
            }
            return best;
        }

        private float WeaponScore(WeaponAnalysis row)
        {
            float score;
            return weaponViewScores.TryGetValue(row, out score) ? score : 0f;
        }

        private static WeaponPower.ComparisonStats Stat(WeaponAnalysis row)
        {
            return row.Weapon.Comparison ?? new WeaponPower.ComparisonStats();
        }

        private static string AccuracyValue(WeaponPower.ComparisonStats stats, int band)
        {
            if (stats == null || !stats.IsRanged)
            {
                return "-";
            }
            float value;
            switch (band)
            {
                case 0:
                    value = stats.AccuracyTouch;
                    break;
                case 1:
                    value = stats.AccuracyShort;
                    break;
                case 2:
                    value = stats.AccuracyMedium;
                    break;
                default:
                    value = stats.AccuracyLong;
                    break;
            }
            return (value * 100f).ToString("0") + "%";
        }

        private void DrawWeaponRow(Rect rowRect, WeaponAnalysis row,
            ArmorySnapshot snapshot)
        {
            WeaponPower.ComparisonStats stats = Stat(row);
            WeaponColumns(rowRect, out Rect label, out Rect dps, out Rect dpsa, out Rect ap,
                out Rect accC, out Rect accS, out Rect accM, out Rect accL, out Rect range,
                out Rect value, out Rect best, out Rect status);
            DrawCell(label, row.Weapon.Label, TextAnchor.MiddleLeft);
            TipCell(label, row.Weapon.Label);
            DrawCell(value, MarketValueText(row.Weapon.MarketValue), TextAnchor.MiddleRight,
                GameFont.Small, new Color(0.88f, 0.85f, 0.68f));
            TipCell(value, "Base market value in silver for this item's material, quality and condition. Before negotiator skill and buy/sell multipliers.");
            DrawCell(dps, stats.IsRanged ? stats.RawDps.ToString("0.0") : stats.RawDps.ToString("0"),
                TextAnchor.MiddleRight, GameFont.Small, new Color(0.82f, 0.82f, 0.82f));
            TipCell(dps, stats.IsRanged
                ? "Raw ranged DPS before accuracy, aim, skill or colonist fit."
                : "Average melee DPS before colonist fit.");
            DrawCell(dpsa, stats.Dpsa.ToString("0.0"), TextAnchor.MiddleRight, GameFont.Small,
                new Color(0.86f, 0.84f, 0.7f));
            TipCell(dpsa, "Generic DPSA: raw DPS x average accuracy over Close/Short/Medium/Long, counting unreachable bands as zero. Catalog comparison only; Armory's colonist score uses the pawn's real range and skill.");
            DrawCell(ap, stats.ArmorPen > 0f ? stats.ArmorPen.ToStringPercent() : "-",
                TextAnchor.MiddleRight, GameFont.Small, new Color(0.9f, 0.82f, 0.62f));
            TipCell(ap, "Armor penetration. Armory treats it as a damage multiplier; real value depends on enemy armor.");
            Color accuracyColor = new Color(0.72f, 0.82f, 0.92f);
            DrawCell(accC, AccuracyValue(stats, 0), TextAnchor.MiddleRight, GameFont.Small,
                accuracyColor);
            TipCell(accC, "Accuracy at close range (3 cells). Click the header to sort.");
            DrawCell(accS, AccuracyValue(stats, 1), TextAnchor.MiddleRight, GameFont.Small,
                accuracyColor);
            TipCell(accS, "Accuracy at short range (12 cells). Click the header to sort.");
            DrawCell(accM, AccuracyValue(stats, 2), TextAnchor.MiddleRight, GameFont.Small,
                accuracyColor);
            TipCell(accM, "Accuracy at medium range (25 cells). Click the header to sort.");
            DrawCell(accL, AccuracyValue(stats, 3), TextAnchor.MiddleRight, GameFont.Small,
                accuracyColor);
            TipCell(accL, "Accuracy at long range (40 cells). Unreachable bands count as zero in DPSA. Click the header to sort.");
            DrawCell(range, RangeText(stats.Range), TextAnchor.MiddleRight, GameFont.Small,
                new Color(0.72f, 0.82f, 0.92f));
            TipCell(range, "Maximum firing range in tiles.");

            bool hasBest = false;
            PawnAnalysis bestPawn = null;
            WeaponSlot bestSlot = WeaponSlot.Hand;
            bool bestReady = false;
            float roleBestScore = 0f;
            if (weaponRoleFilter == RoleFilter.All)
            {
                if (row.BestHandPawn != null)
                {
                    hasBest = true;
                    bestPawn = row.BestHandPawn;
                    bestSlot = WeaponSlot.Hand;
                    bestReady = true;
                }
                else if (row.BestBackupPawn != null)
                {
                    hasBest = true;
                    bestPawn = row.BestBackupPawn;
                    bestSlot = WeaponSlot.Sidearm1;
                    bestReady = true;
                }
                else if (row.BestSidearmTwoPawn != null)
                {
                    hasBest = true;
                    bestPawn = row.BestSidearmTwoPawn;
                    bestSlot = WeaponSlot.Sidearm2;
                    bestReady = true;
                }
                else if (row.BestAnyHandPawn != null)
                {
                    hasBest = true;
                    bestPawn = row.BestAnyHandPawn;
                    bestSlot = WeaponSlot.Hand;
                }
                else if (row.BestAnyBackupPawn != null)
                {
                    hasBest = true;
                    bestPawn = row.BestAnyBackupPawn;
                    bestSlot = WeaponSlot.Sidearm1;
                }
                else if (row.BestAnySidearmTwoPawn != null)
                {
                    hasBest = true;
                    bestPawn = row.BestAnySidearmTwoPawn;
                    bestSlot = WeaponSlot.Sidearm2;
                }
            }
            else
            {
                RoleBest roleBest;
                if (TryBestForRole(snapshot, row, weaponRoleFilter, out roleBest))
                {
                    hasBest = true;
                    bestPawn = roleBest.Pawn;
                    bestSlot = roleBest.Slot;
                    bestReady = roleBest.Ready;
                    roleBestScore = roleBest.Score;
                }
            }

            string bestText = hasBest ? bestPawn.Pawn.LabelShort : "-";
            if (hasBest && weaponRoleFilter != RoleFilter.All)
            {
                bestText += " · " + roleBestScore.ToString("0");
            }
            DrawCell(best, bestText, TextAnchor.MiddleLeft,
                GameFont.Small, hasBest ? Color.white : new Color(0.62f, 0.62f, 0.62f));
            TipCell(best, hasBest
                ? "Best colonist for this weapon" +
                  (weaponRoleFilter == RoleFilter.All ? "." : " in the selected role.")
                : "No colonist of this role can use this weapon.");

            string statusText;
            Color statusColor;
            if (weaponRoleFilter == RoleFilter.All)
            {
                statusText = row.Status;
                statusColor = WeaponStatusColor(row);
            }
            else if (!hasBest)
            {
                statusText = "No fit";
                statusColor = new Color(0.62f, 0.62f, 0.62f);
            }
            else
            {
                string slotLabel = bestSlot == WeaponSlot.Sidearm2
                    ? "Sidearm 2"
                    : bestSlot == WeaponSlot.Sidearm1 ? "Sidearm 1" : "Hand";
                statusText = bestReady ? slotLabel : slotLabel + " (blocked)";
                statusColor = bestReady
                    ? (bestSlot == WeaponSlot.Hand ? HandSlotColor : BackupSlotColor)
                    : BlockedSlotColor;
            }
            DrawCell(status, statusText, TextAnchor.MiddleRight, GameFont.Small, statusColor);
            TipCell(status, weaponRoleFilter == RoleFilter.All
                ? WeaponStatusTip(row)
                : "Best use for the selected role. A blocked status means that colonist cannot get it right now.");
        }

        private static Color WeaponStatusColor(WeaponAnalysis row)
        {
            if (row.BestHandPawn != null)
            {
                return HandSlotColor;
            }
            if (row.BestBackupPawn != null || row.BestSidearmTwoPawn != null)
            {
                return BackupSlotColor;
            }
            if (row.BestAnyHandPawn != null || row.BestAnyBackupPawn != null ||
                row.BestAnySidearmTwoPawn != null)
            {
                return BlockedSlotColor;
            }
            return new Color(0.62f, 0.62f, 0.62f);
        }

        private struct RoleBest
        {
            public PawnAnalysis Pawn;
            public float Score;
            public WeaponSlot Slot;
            public bool Ready;
        }

        private static bool TryBestForRole(ArmorySnapshot snapshot, WeaponAnalysis row,
            RoleFilter filter, out RoleBest best)
        {
            best = default(RoleBest);
            if (snapshot == null || row == null)
            {
                return false;
            }

            RoleBest ready = default(RoleBest);
            RoleBest any = default(RoleBest);
            bool hasReady = false;
            bool hasAny = false;
            float sidearmThreshold = ArmoryMod.Settings == null
                ? 0.1f
                : ArmoryMod.Settings.upgradeThreshold;
            for (int i = 0; i < snapshot.Pawns.Count; i++)
            {
                PawnAnalysis pawn = snapshot.Pawns[i];
                if (pawn == null || !pawn.Available || !RoleMatches(pawn, filter))
                {
                    continue;
                }

                Candidate hand = FindCandidate(pawn, row.Weapon);
                if (hand != null && !hand.Hard)
                {
                    bool readyNow = hand.Ready && IsHandReady(pawn, hand, out _);
                    ConsiderRoleCandidate(pawn, hand.Score, readyNow, WeaponSlot.Hand,
                        ref ready, ref hasReady, ref any, ref hasAny);
                }

                SidearmCandidate backup = FindSidearmCandidate(pawn, row.Weapon);
                if (backup != null && !backup.AlreadyCarried)
                {
                    bool readyNow = backup.Ready && IsSidearmReady(pawn, backup);
                    ConsiderRoleCandidate(pawn, backup.SlotScore, readyNow,
                        WeaponSlot.Sidearm1, ref ready, ref hasReady, ref any, ref hasAny);
                }

                SidearmCandidate sidearmTwo = FindSidearmTwoCandidate(pawn, row.Weapon);
                if (sidearmTwo != null && !sidearmTwo.AlreadyCarried &&
                    IsUsefulSidearmTwo(sidearmTwo, sidearmThreshold))
                {
                    bool readyNow = sidearmTwo.Ready && IsSidearmReady(pawn, sidearmTwo);
                    ConsiderRoleCandidate(pawn, sidearmTwo.SlotScore, readyNow,
                        WeaponSlot.Sidearm2, ref ready, ref hasReady, ref any, ref hasAny);
                }
            }

            if (hasReady)
            {
                best = ready;
                return true;
            }
            if (hasAny)
            {
                best = any;
                return true;
            }
            return false;
        }

        private static void ConsiderRoleCandidate(PawnAnalysis pawn, float score, bool ready,
            WeaponSlot slot, ref RoleBest bestReady, ref bool hasReady, ref RoleBest bestAny,
            ref bool hasAny)
        {
            if (score <= 0.001f)
            {
                return;
            }
            if (ready && (!hasReady || score > bestReady.Score))
            {
                bestReady = new RoleBest
                {
                    Pawn = pawn,
                    Score = score,
                    Slot = slot,
                    Ready = true
                };
                hasReady = true;
            }
            if (!hasAny || score > bestAny.Score)
            {
                bestAny = new RoleBest
                {
                    Pawn = pawn,
                    Score = score,
                    Slot = slot,
                    Ready = ready
                };
                hasAny = true;
            }
        }

        private static bool RoleMatches(PawnAnalysis pawn, RoleFilter filter)
        {
            if (pawn == null)
            {
                return false;
            }
            switch (filter)
            {
                case RoleFilter.Melee:
                    return pawn.RoleIsRanged == false;
                case RoleFilter.Cqb:
                    return pawn.RoleIsRanged == true && pawn.CombatRole == CombatRole.Cqb;
                case RoleFilter.Assault:
                    return pawn.RoleIsRanged == true && pawn.CombatRole == CombatRole.Assault;
                case RoleFilter.Line:
                    return pawn.RoleIsRanged == true && pawn.CombatRole == CombatRole.Line;
                case RoleFilter.Marksman:
                    return pawn.RoleIsRanged == true && pawn.CombatRole == CombatRole.Marksman;
                default:
                    return true;
            }
        }

        private static string RoleFilterLabel(RoleFilter filter)
        {
            switch (filter)
            {
                case RoleFilter.Melee:
                    return "Melee";
                case RoleFilter.Cqb:
                    return "CQB";
                case RoleFilter.Assault:
                    return "Assault";
                case RoleFilter.Line:
                    return "Line";
                case RoleFilter.Marksman:
                    return "Marksman";
                default:
                    return "All";
            }
        }

        private static bool DrawRoleButtons(Rect row, ref RoleFilter filter, string context)
        {
            bool changed = false;
            float x = row.x;
            RoleFilter[] values =
            {
                RoleFilter.All,
                RoleFilter.Melee,
                RoleFilter.Cqb,
                RoleFilter.Assault,
                RoleFilter.Line,
                RoleFilter.Marksman
            };
            float[] widths = { 42f, 58f, 48f, 70f, 46f, 78f };
            for (int i = 0; i < values.Length; i++)
            {
                Rect rect = new Rect(x, row.y + 1f, widths[i], row.height - 2f);
                bool selected = filter == values[i];
                if (selected)
                {
                    Widgets.DrawBoxSolidWithOutline(rect, new Color(0.24f, 0.34f, 0.44f),
                        new Color(0.7f, 0.8f, 0.9f));
                }
                else
                {
                    Widgets.DrawBoxSolid(rect, new Color(0.16f, 0.16f, 0.16f));
                }
                GameFont previousFont = Text.Font;
                Text.Font = GameFont.Tiny;
                Text.Anchor = TextAnchor.MiddleCenter;
                Widgets.Label(rect, RoleFilterLabel(values[i]));
                Text.Anchor = TextAnchor.UpperLeft;
                Text.Font = previousFont;
                string tip = values[i] == RoleFilter.All
                    ? "Show all " + context + " and use each one's best fit."
                    : "Rank " + context + " by the best " + RoleFilterLabel(values[i]) +
                      " colonist.";
                TooltipHandler.TipRegion(rect, tip);
                if (Widgets.ButtonInvisible(rect) && !selected)
                {
                    filter = values[i];
                    changed = true;
                }
                x += widths[i] + 4f;
            }
            return changed;
        }

        private static string WeaponStatusTip(WeaponAnalysis row)
        {
            if (row.BestHandPawn != null)
            {
                return "Best use is the hand slot. This is the strongest ready hand choice for at least one colonist.";
            }
            if (row.BestBackupPawn != null)
            {
                return "Best use is Sidearm 1. Hand use is blocked or not needed, but it is ready as an opposite-type sidearm.";
            }
            if (row.BestSidearmTwoPawn != null)
            {
                return "Best use is Sidearm 2. It covers a range gap that the hand and Sidearm 1 leave open.";
            }
            if (row.BestAnyHandPawn != null)
            {
                return "Best as a hand weapon, but that colonist cannot equip it right now. Open the detail for the blocker.";
            }
            if (row.BestAnyBackupPawn != null)
            {
                return "Best as Sidearm 1, but that colonist cannot carry it right now. Open the detail for the blocker.";
            }
            if (row.BestAnySidearmTwoPawn != null)
            {
                return "Best as Sidearm 2, but that colonist cannot carry it right now. Open the detail for the blocker.";
            }
            return "No colonist can use this weapon: it is not a fit, or every candidate is permanently blocked.";
        }

        private void DrawWeaponListHeader(Rect rect)
        {
            WeaponColumns(rect, out Rect label, out Rect dps, out Rect dpsa, out Rect ap,
                out Rect accC, out Rect accS, out Rect accM, out Rect accL, out Rect range,
                out Rect value, out Rect best, out Rect status);
            Color color = new Color(0.68f, 0.68f, 0.68f);
            DrawCell(label, SortLabel("Weapon", WeaponSort.Label), TextAnchor.MiddleLeft,
                GameFont.Tiny, SortColor(WeaponSort.Label, color));
            DrawCell(value, SortLabel("Value", WeaponSort.Value), TextAnchor.MiddleRight,
                GameFont.Tiny, SortColor(WeaponSort.Value, color));
            DrawCell(dps, SortLabel("DPS", WeaponSort.Dps), TextAnchor.MiddleRight,
                GameFont.Tiny, SortColor(WeaponSort.Dps, color));
            DrawCell(dpsa, SortLabel("DPSA", WeaponSort.Dpsa), TextAnchor.MiddleRight,
                GameFont.Tiny, SortColor(WeaponSort.Dpsa, color));
            DrawCell(ap, SortLabel("AP", WeaponSort.ArmorPen), TextAnchor.MiddleRight,
                GameFont.Tiny, SortColor(WeaponSort.ArmorPen, color));
            DrawCell(accC, SortLabel("aC", WeaponSort.AccTouch), TextAnchor.MiddleRight,
                GameFont.Tiny, SortColor(WeaponSort.AccTouch, color));
            DrawCell(accS, SortLabel("aS", WeaponSort.AccShort), TextAnchor.MiddleRight,
                GameFont.Tiny, SortColor(WeaponSort.AccShort, color));
            DrawCell(accM, SortLabel("aM", WeaponSort.AccMedium), TextAnchor.MiddleRight,
                GameFont.Tiny, SortColor(WeaponSort.AccMedium, color));
            DrawCell(accL, SortLabel("aL", WeaponSort.AccLong), TextAnchor.MiddleRight,
                GameFont.Tiny, SortColor(WeaponSort.AccLong, color));
            DrawCell(range, SortLabel("Range", WeaponSort.Range), TextAnchor.MiddleRight,
                GameFont.Tiny, SortColor(WeaponSort.Range, color));
            DrawCell(best, weaponRoleFilter == RoleFilter.All ? "Best colonist" : "Best " +
                RoleFilterLabel(weaponRoleFilter), TextAnchor.MiddleLeft, GameFont.Tiny,
                SortColor(WeaponSort.Best, color));
            DrawCell(status, "Best use", TextAnchor.MiddleRight, GameFont.Tiny, color);

            TooltipHandler.TipRegion(label, "Click to sort by weapon name.");
            TipCell(dps, "Raw damage per second before accuracy, aim, skill or colonist fit. Click to sort.");
            TipCell(dpsa, "Generic DPSA: raw DPS x average accuracy over Close/Short/Medium/Long, with unreachable bands counted as zero. Catalog comparison only. Click to sort.");
            TipCell(ap, "Armor penetration. Click to sort.");
            TipCell(accC, "Accuracy at close range (3 cells). Click to sort.");
            TipCell(accS, "Accuracy at short range (12 cells). Click to sort.");
            TipCell(accM, "Accuracy at medium range (25 cells). Click to sort.");
            TipCell(accL, "Accuracy at long range (40 cells). Unreachable bands count as zero in DPSA. Click to sort.");
            TipCell(range, "Maximum firing range in tiles. Click to sort.");
            TipCell(value, "Base market value in silver for this item's material, quality and condition. This is before negotiator skill and buy/sell multipliers. Click to sort.");
            TipCell(best, "Colonist with the highest score for this weapon in its best ready slot. Click to sort.");
            TipCell(status, "Where this loose weapon is the best choice: hand, Sidearm 1, Sidearm 2, or blocked in that slot.");

            if (Widgets.ButtonInvisible(label))
            {
                SetWeaponSort(WeaponSort.Label);
            }
            if (Widgets.ButtonInvisible(dps))
            {
                SetWeaponSort(WeaponSort.Dps);
            }
            if (Widgets.ButtonInvisible(dpsa))
            {
                SetWeaponSort(WeaponSort.Dpsa);
            }
            if (Widgets.ButtonInvisible(ap))
            {
                SetWeaponSort(WeaponSort.ArmorPen);
            }
            if (Widgets.ButtonInvisible(accC))
            {
                SetWeaponSort(WeaponSort.AccTouch);
            }
            if (Widgets.ButtonInvisible(accS))
            {
                SetWeaponSort(WeaponSort.AccShort);
            }
            if (Widgets.ButtonInvisible(accM))
            {
                SetWeaponSort(WeaponSort.AccMedium);
            }
            if (Widgets.ButtonInvisible(accL))
            {
                SetWeaponSort(WeaponSort.AccLong);
            }
            if (Widgets.ButtonInvisible(range))
            {
                SetWeaponSort(WeaponSort.Range);
            }
            if (Widgets.ButtonInvisible(value))
            {
                SetWeaponSort(WeaponSort.Value);
            }
            if (Widgets.ButtonInvisible(best))
            {
                SetWeaponSort(WeaponSort.Best);
            }
        }

        private void SetWeaponSort(WeaponSort sort)
        {
            if (weaponSort == sort)
            {
                weaponSortDesc = !weaponSortDesc;
            }
            else
            {
                weaponSort = sort;
                weaponSortDesc = sort != WeaponSort.Label;
            }
        }

        private string SortLabel(string text, WeaponSort sort)
        {
            return weaponSort == sort ? text + (weaponSortDesc ? " v" : " ^") : text;
        }

        private Color SortColor(WeaponSort sort, Color normal)
        {
            return weaponSort == sort ? new Color(0.95f, 0.9f, 0.68f) : normal;
        }

        private static float DrawRoleComparison(Rect rect, ArmorySnapshot snapshot,
            WeaponAnalysis row, float y)
        {
            RoleFilter[] roles =
            {
                RoleFilter.Melee,
                RoleFilter.Cqb,
                RoleFilter.Assault,
                RoleFilter.Line,
                RoleFilter.Marksman
            };
            bool wroteHeader = false;
            Color headerColor = new Color(0.6f, 0.6f, 0.6f);
            for (int i = 0; i < roles.Length; i++)
            {
                RoleBest best;
                if (!TryBestForRole(snapshot, row, roles[i], out best))
                {
                    continue;
                }
                if (!wroteHeader)
                {
                    DrawCell(new Rect(rect.x + 4f, y, rect.width - 8f, 16f), "Best by role",
                        TextAnchor.MiddleLeft, GameFont.Tiny, headerColor);
                    y += 16f;
                    wroteHeader = true;
                }

                float roleWidth = 58f;
                float nameWidth = 88f;
                float scoreWidth = 42f;
                float gap = 8f;
                DrawCell(new Rect(rect.x + 4f, y, roleWidth, 18f),
                    RoleFilterLabel(roles[i]), TextAnchor.MiddleLeft, GameFont.Tiny,
                    new Color(0.78f, 0.82f, 0.86f));
                DrawCell(new Rect(rect.x + 4f + roleWidth + gap, y, nameWidth, 18f),
                    best.Pawn.Pawn.LabelShort, TextAnchor.MiddleLeft, GameFont.Tiny);
                DrawCell(new Rect(rect.x + 4f + roleWidth + gap + nameWidth + gap, y,
                        scoreWidth, 18f), best.Score.ToString("0"), TextAnchor.MiddleRight,
                    GameFont.Tiny, new Color(0.86f, 0.82f, 0.68f));
                string slot = best.Slot == WeaponSlot.Sidearm2
                    ? "Sidearm 2"
                    : best.Slot == WeaponSlot.Sidearm1 ? "Sidearm 1" : "Hand";
                string status = best.Ready ? slot : slot + " (blocked)";
                Color statusColor = best.Ready
                    ? (best.Slot == WeaponSlot.Hand ? HandSlotColor : BackupSlotColor)
                    : BlockedSlotColor;
                float statusX = rect.x + 4f + roleWidth + gap + nameWidth + gap +
                                scoreWidth + gap;
                DrawCell(new Rect(statusX, y, Mathf.Max(40f, rect.xMax - statusX - 4f), 18f),
                    status, TextAnchor.MiddleLeft, GameFont.Tiny, statusColor);
                y += 18f;
            }
            return wroteHeader ? y + 4f : y;
        }

        private void DrawWeaponDetail(Rect rect, ArmorySnapshot snapshot, WeaponAnalysis row)
        {
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(rect.x, rect.y, rect.width, 30f), row.Weapon.Label);
            Text.Font = GameFont.Small;

            float y = rect.y + 32f;
            WeaponPower.ComparisonStats stats = row.Weapon.Comparison ??
                                                 new WeaponPower.ComparisonStats();
            Color statsColor = new Color(0.86f, 0.88f, 0.9f);
            DrawCell(new Rect(rect.x, y, rect.width, 17f),
                string.Format("{0} | DPS {1:0.0} | DPSA {2:0.0} | AP {3} | Mass {4:0.0} | Value {5}",
                    row.Weapon.IsRanged ? "Ranged" : "Melee", stats.RawDps, stats.Dpsa,
                    stats.ArmorPen.ToStringPercent(), stats.Mass,
                    MarketValueText(row.Weapon.MarketValue)),
                TextAnchor.MiddleLeft, GameFont.Tiny, statsColor);
            y += 17f;
            if (row.Weapon.IsRanged)
            {
                DrawCell(new Rect(rect.x, y, rect.width, 17f),
                    string.Format("Rng {0:0.0}t | Acc {1} | Brst {2}", stats.Range,
                        stats.AccuracyText, stats.Burst),
                    TextAnchor.MiddleLeft, GameFont.Tiny, statsColor);
                y += 17f;
                DrawCell(new Rect(rect.x, y, rect.width, 17f),
                    string.Format("Aim {0:0.0}s | Cooldown {1:0.0}s", stats.Warmup,
                        stats.Cooldown),
                    TextAnchor.MiddleLeft, GameFont.Tiny, statsColor);
                y += 17f;
            }
            GUI.color = new Color(0.66f, 0.68f, 0.64f);
            Rect formulaRect = new Rect(rect.x, y, rect.width, 22f);
            GameFont previousFormulaFont = Text.Font;
            Text.Font = GameFont.Tiny;
            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.LabelEllipses(formulaRect,
                "Score = range DPS x fit x (1+AP) x support x variety x 10");
            Text.Anchor = TextAnchor.UpperLeft;
            Text.Font = previousFormulaFont;
            TooltipHandler.TipRegion(formulaRect,
                "Armory's combat score: expected DPS around the colonist's preferred range, multiplied by pawn fit, armor penetration, the burst-support penalty and variety. The DPSA column is a generic catalog comparison only.");
            GUI.color = Color.white;
            y += 24f;

            bool handBlocked = false;
            if (row.BestHandPawn != null)
            {
                string handDelta = row.BestHandPawn.HandTypeMismatch
                    ? "type switch"
                    : row.BestHandPawn.HandBaselineScore <= 0.01f
                        ? "new slot"
                        : FormatPct(DeltaFor(row.BestHandPawn, row.BestHandScore)) + " vs current";
                DrawColoredLine(new Rect(rect.x, y, rect.width, 22f),
                    string.Format("Best hand fit: {0}  ({1})", row.BestHandPawn.Pawn.LabelShort,
                        handDelta),
                    new Color(0.75f, 0.92f, 0.75f));
            }
            else if (row.BestAnyHandPawn != null)
            {
                handBlocked = true;
                string primaryReason = ReasonFor(row.BestAnyHandPawn, row.Weapon);
                DrawColoredLine(new Rect(rect.x, y, rect.width, 22f),
                    string.Format("Best hand fit: {0}, but blocked",
                        row.BestAnyHandPawn.Pawn.LabelShort),
                    new Color(1f, 0.8f, 0.42f));
                y += 21f;
                DrawReasonLine(rect, ref y, primaryReason);
                if (IsSSRoleBlock(primaryReason))
                {
                    y += 2f;
                    bool previousWrap = Text.WordWrap;
                    Text.WordWrap = true;
                    Text.Anchor = TextAnchor.UpperLeft;
                    GUI.color = new Color(1f, 0.82f, 0.45f);
                    Widgets.Label(new Rect(rect.x, y, rect.width, 48f),
                        "This colonist's Simple Sidearms hand type is the other type. Change it in the Simple Sidearms gizmo, or turn off Respect Simple Sidearms in Armory settings.");
                    GUI.color = Color.white;
                    Text.WordWrap = previousWrap;
                    y += 44f;
                }
            }
            else
            {
                DrawColoredLine(new Rect(rect.x, y, rect.width, 22f),
                    "No colonist can use it in the hand slot.", new Color(1f, 0.7f, 0.7f));
            }
            y += handBlocked ? 8f : 24f;

            if (row.BestBackupPawn != null)
            {
                DrawColoredLine(new Rect(rect.x, y, rect.width, 22f),
                    string.Format("Best as Sidearm 1 for {0} (hand use is blocked or not needed).",
                        row.BestBackupPawn.Pawn.LabelShort),
                    new Color(0.66f, 0.84f, 0.95f));
                y += 22f;
            }
            else if (row.BestAnyBackupPawn != null)
            {
                DrawColoredLine(new Rect(rect.x, y, rect.width, 22f),
                    string.Format("Best Sidearm 1 fit: {0}, but blocked",
                        row.BestAnyBackupPawn.Pawn.LabelShort),
                    new Color(1f, 0.8f, 0.42f));
                y += 21f;
                DrawReasonLine(rect, ref y,
                    SidearmReasonFor(row.BestAnyBackupPawn, row.Weapon));
            }

            if (row.BestSidearmTwoPawn != null)
            {
                SidearmCandidate candidate = FindSidearmTwoCandidate(
                    row.BestSidearmTwoPawn, row.Weapon);
                string coverage = candidate != null && candidate.ComplementBand.HasValue
                    ? "  (" + candidate.ComplementText + ")"
                    : string.Empty;
                DrawColoredLine(new Rect(rect.x, y, rect.width, 22f),
                    string.Format("Best as Sidearm 2 for {0}{1}.",
                        row.BestSidearmTwoPawn.Pawn.LabelShort, coverage),
                    new Color(0.66f, 0.84f, 0.95f));
                y += 22f;
            }
            else if (row.BestAnySidearmTwoPawn != null)
            {
                DrawColoredLine(new Rect(rect.x, y, rect.width, 22f),
                    string.Format("Best Sidearm 2 fit: {0}, but blocked",
                        row.BestAnySidearmTwoPawn.Pawn.LabelShort),
                    new Color(1f, 0.8f, 0.42f));
                y += 21f;
                DrawReasonLine(rect, ref y,
                    SidearmReasonFor(row.BestAnySidearmTwoPawn, row.Weapon));
            }
            y += 2f;

            y = DrawRoleComparison(rect, snapshot, row, y);

            Widgets.DrawLineHorizontal(rect.x, y, rect.width);
            y += 8f;

            pawnScratch.Clear();
            for (int i = 0; i < snapshot.Pawns.Count; i++)
            {
                pawnScratch.Add(snapshot.Pawns[i]);
            }
            pawnScratch.Sort((a, b) => ScoreFor(b, row.Weapon).CompareTo(ScoreFor(a, row.Weapon)));

            Rect scrollRect = new Rect(rect.x, y, rect.width, Mathf.Max(40f, rect.yMax - y));
            float width = scrollRect.width - 20f;
            float contentHeight = 26f + 18f + pawnScratch.Count * 22f + 20f;
            Widgets.BeginScrollView(scrollRect, ref weaponDetailScroll, new Rect(0f, 0f, width, contentHeight));

            float cursor = 0f;
            float nameWidth = Mathf.Clamp(width * 0.26f, 100f, 170f);
            float scoreX = 4f + nameWidth + 8f;
            float statusX = scoreX + 52f + 8f;
            float statusWidth = Mathf.Max(120f, width - statusX - 4f);
            SectionHeader(ref cursor, width, "Colonists by score");
            Color columnColor = new Color(0.62f, 0.62f, 0.62f);
            DrawCell(new Rect(4f, cursor, nameWidth, 18f), "Colonist", TextAnchor.MiddleLeft,
                GameFont.Tiny, columnColor);
            DrawCell(new Rect(scoreX, cursor, 52f, 18f), "Score", TextAnchor.MiddleRight,
                GameFont.Tiny, columnColor);
            DrawCell(new Rect(statusX, cursor, statusWidth, 18f), "Status", TextAnchor.MiddleLeft,
                GameFont.Tiny, columnColor);
            cursor += 18f;

            for (int i = 0; i < pawnScratch.Count; i++)
            {
                PawnAnalysis pawn = pawnScratch[i];
                Candidate handCandidate = FindCandidate(pawn, row.Weapon);
                SidearmCandidate backupCandidate = FindSidearmCandidate(pawn, row.Weapon);
                SidearmCandidate sidearmTwoCandidate =
                    FindSidearmTwoCandidate(pawn, row.Weapon);
                if (handCandidate == null && backupCandidate == null &&
                    sidearmTwoCandidate == null)
                {
                    continue;
                }

                bool available = pawn.Available;
                bool holdsIt = pawn.Current == row.Weapon.Thing;
                float score = handCandidate != null
                    ? handCandidate.Score
                    : backupCandidate != null
                        ? backupCandidate.SlotScore
                        : sidearmTwoCandidate.SlotScore;

                DrawCell(new Rect(4f, cursor, nameWidth, 22f), pawn.Pawn.LabelShort,
                    TextAnchor.MiddleLeft);
                DrawCell(new Rect(scoreX, cursor, 52f, 22f), score.ToString("0"),
                    TextAnchor.MiddleRight);

                string status;
                Color color;
                if (!available)
                {
                    status = pawn.UnavailableReason;
                    color = new Color(0.6f, 0.6f, 0.6f);
                }
                else if (holdsIt)
                {
                    status = "Equipped in hand";
                    color = new Color(0.75f, 0.8f, 0.9f);
                }
                else if (handCandidate != null)
                {
                    string reason;
                    bool hard;
                    bool ready = Eligibility.Check(pawn.Pawn, row.Weapon.Thing, true, out reason, out hard);
                    status = ready ? "Can equip in hand" : reason;
                    color = ready ? HandSlotColor : new Color(1f, 0.62f, 0.62f);
                }
                else if (backupCandidate != null && backupCandidate.AlreadyCarried)
                {
                    status = "Already carried; duplicate not added";
                    color = BlockedSlotColor;
                }
                else if (backupCandidate != null)
                {
                    string reason;
                    bool hard;
                    bool ready = Eligibility.CheckSidearm(pawn.Pawn, row.Weapon.Thing, true,
                        out reason, out hard);
                    status = ready ? "Can carry as Sidearm 1" : reason;
                    color = ready ? BackupSlotColor : new Color(1f, 0.62f, 0.62f);
                }
                else
                {
                    string reason;
                    bool hard;
                    bool ready = Eligibility.CheckSidearm(pawn.Pawn, row.Weapon.Thing, true,
                        out reason, out hard);
                    float sidearmTwoThreshold = ArmoryMod.Settings == null
                        ? 0.1f
                        : ArmoryMod.Settings.upgradeThreshold;
                    bool useful = IsUsefulSidearmTwo(sidearmTwoCandidate, sidearmTwoThreshold);
                    string complement = sidearmTwoCandidate.ComplementBand.HasValue
                        ? " (" + sidearmTwoCandidate.ComplementText + ")"
                        : string.Empty;
                    if (ready && !useful)
                    {
                        status = "Allowed, but not selected: low coverage gain";
                        color = new Color(0.68f, 0.68f, 0.68f);
                    }
                    else
                    {
                        status = ready ? "Can carry as Sidearm 2" + complement : reason;
                        color = ready ? BackupSlotColor : new Color(1f, 0.62f, 0.62f);
                    }
                }
                Rect statusRect = new Rect(statusX, cursor, statusWidth, 22f);
                DrawCell(statusRect, status, TextAnchor.MiddleLeft, GameFont.Small, color);
                TipCell(statusRect, status);
                cursor += 22f;
            }

            Widgets.EndScrollView();
        }

        private static string ReasonFor(PawnAnalysis pawn, WeaponInfo weapon)
        {
            Candidate candidate = FindCandidate(pawn, weapon);
            return candidate == null || candidate.Ready ? "blocked" : candidate.Blocker;
        }

        private static float ScoreFor(PawnAnalysis pawn, WeaponInfo weapon)
        {
            Candidate candidate = FindCandidate(pawn, weapon);
            if (candidate != null)
            {
                return candidate.Score;
            }
            SidearmCandidate backup = FindSidearmCandidate(pawn, weapon);
            if (backup != null)
            {
                return backup.SlotScore;
            }
            SidearmCandidate sidearmTwo = FindSidearmTwoCandidate(pawn, weapon);
            return sidearmTwo == null ? 0f : sidearmTwo.SlotScore;
        }

        private static float DeltaFor(PawnAnalysis pawn, float score)
        {
            float baseline = pawn.HandBaselineScore;
            return baseline > 0.01f ? score / baseline - 1f : 1f;
        }

        private static Candidate FindCandidate(PawnAnalysis pawn, WeaponInfo weapon)
        {
            for (int i = 0; i < pawn.Ranked.Count; i++)
            {
                if (pawn.Ranked[i].Weapon == weapon)
                {
                    return pawn.Ranked[i];
                }
            }
            for (int i = 0; i < pawn.Incompatible.Count; i++)
            {
                if (pawn.Incompatible[i].Weapon == weapon)
                {
                    return pawn.Incompatible[i];
                }
            }
            return null;
        }

        private static SidearmCandidate FindSidearmCandidate(PawnAnalysis pawn, WeaponInfo weapon)
        {
            for (int i = 0; i < pawn.SidearmCandidates.Count; i++)
            {
                if (pawn.SidearmCandidates[i].Weapon == weapon)
                {
                    return pawn.SidearmCandidates[i];
                }
            }
            return null;
        }

        private static SidearmCandidate FindSidearmTwoCandidate(PawnAnalysis pawn,
            WeaponInfo weapon)
        {
            for (int i = 0; i < pawn.SidearmTwoCandidates.Count; i++)
            {
                if (pawn.SidearmTwoCandidates[i].Weapon == weapon)
                {
                    return pawn.SidearmTwoCandidates[i];
                }
            }
            return null;
        }

        private static string SidearmReasonFor(PawnAnalysis pawn, WeaponInfo weapon)
        {
            SidearmCandidate candidate = FindSidearmCandidate(pawn, weapon);
            if (candidate == null)
            {
                candidate = FindSidearmTwoCandidate(pawn, weapon);
            }
            return candidate == null || candidate.Ready ? "blocked" : candidate.Blocker;
        }

        // --------------------------------------------------------------- Demand

        /// <summary>Fixed column layout shared by the Demand header and rows.</summary>
        private struct DemandColumns
        {
            public const float PowerWidth = 50f;
            public const float RangeWidth = 42f;
            public const float ValueWidth = 64f;
            public const float CostWidth = 136f;
            public const float ScoreWidth = 58f;
            public const float SlotWidth = 78f;
            public const float WantedWidth = 68f;
            public const float OwnedWidth = 58f;
            public const float NeedWidth = 58f;
            public const float GainWidth = 58f;
            public const float SourceWidth = 246f;
            public const float CraftButtonWidth = 52f;
            public const float BestMarkerWidth = 20f;
            private const float Gap = 6f;

            public float WeaponX;
            public float WeaponWidth;
            public float PowerX;
            public float RangeX;
            public float ValueX;
            public float CostX;
            public float ScoreX;
            public float SlotX;
            public float WantedX;
            public float OwnedX;
            public float NeedX;
            public float GainX;
            public float SourceX;

            public static DemandColumns For(float rowWidth)
            {
                DemandColumns columns = new DemandColumns();
                columns.SourceX = rowWidth - 4f - SourceWidth;
                columns.GainX = columns.SourceX - Gap - GainWidth;
                columns.NeedX = columns.GainX - Gap - NeedWidth;
                columns.OwnedX = columns.NeedX - Gap - OwnedWidth;
                columns.WantedX = columns.OwnedX - Gap - WantedWidth;
                columns.SlotX = columns.WantedX - Gap - SlotWidth;
                columns.ScoreX = columns.SlotX - Gap - ScoreWidth;
                columns.CostX = columns.ScoreX - Gap - CostWidth;
                columns.RangeX = columns.CostX - Gap - RangeWidth;
                columns.PowerX = columns.RangeX - Gap - PowerWidth;
                columns.ValueX = columns.PowerX - Gap - ValueWidth;
                columns.WeaponX = 4f;
                columns.WeaponWidth = Mathf.Max(120f, columns.ValueX - Gap - columns.WeaponX);
                return columns;
            }
        }

        private void DrawDemand(Rect area, ArmorySnapshot snapshot)
        {
            Map map = Find.CurrentMap;
            ArmoryMapComponent component = map == null
                ? null
                : map.GetComponent<ArmoryMapComponent>();
            if (component != null)
            {
                component.EnsureDemand(snapshot);
            }
            bool demandPending = component != null &&
                                 (component.DemandUpdating || component.SnapshotUpdating);

            Widgets.DrawBoxSolid(area, new Color(0.12f, 0.12f, 0.12f));
            Rect inner = area.ContractedBy(8f);

            bool previousWrap = Text.WordWrap;
            Text.WordWrap = false;
            GUI.color = new Color(0.8f, 0.8f, 0.8f);
            Widgets.LabelEllipses(new Rect(inner.x, inner.y - 2f, inner.width, 21f),
                "Upgrade variants: material costs and owned copies. Score = sum of colonist range-aware DPS x fit x (1+AP) x support x variety x 10. Cost is per copy.");
            GUI.color = Color.white;
            if (DrawRoleButtons(new Rect(inner.x, inner.y + 21f, inner.width - 130f, 24f),
                    ref demandRoleFilter, "upgrades"))
            {
                demandScroll = Vector2.zero;
            }
            Widgets.CheckboxLabeled(new Rect(inner.xMax - 124f, inner.y + 21f, 124f, 24f),
                "Show owned", ref showOwnedDemand);
            TooltipHandler.TipRegion(new Rect(inner.xMax - 124f, inner.y + 21f, 124f, 24f),
                "Also list owned material variants in an Owned section, so craft rows can be compared with what you already have. Owned rows are shown regardless of the role filter.");
            Text.WordWrap = previousWrap;

            BuildDemandView(snapshot);
            if (demandView.Count == 0)
            {
                string message = snapshot.Demand.Count == 0
                    ? (demandPending
                        ? "Calculating upgrade demand..."
                        : (WeaponCatalog.HasObtainable
                            ? "No upgrade options were found for eligible colonists and managed slots."
                            : "No obtainable weapon defs were found. Run Armory > Log weapon snapshot and check the log."))
                    : "No upgrade rows match this role/filter. Enable Show owned or choose All.";
                GUI.color = new Color(0.72f, 0.72f, 0.72f);
                Widgets.Label(new Rect(inner.x, inner.y + 52f, inner.width, 24f), message);
                GUI.color = Color.white;
                return;
            }

            float headerY = inner.y + 50f;
            Rect scrollRect = new Rect(inner.x, headerY + HeaderHeight, inner.width,
                Mathf.Max(40f, inner.yMax - (headerY + HeaderHeight)));
            float rowWidth = scrollRect.width - 20f;
            DemandColumns columns = DemandColumns.For(rowWidth);
            DrawDemandHeader(new Rect(inner.x, headerY, rowWidth, HeaderHeight), columns);

            float contentHeight = 0f;
            DemandSection lastSection = (DemandSection)(-1);
            for (int i = 0; i < demandView.Count; i++)
            {
                DemandRow row = demandView[i];
                if (row.Section != lastSection)
                {
                    contentHeight += 28f;
                    lastSection = row.Section;
                }
                contentHeight += RowHeight;
                if (IsExpandedDemand(row))
                {
                    contentHeight += row.Wants.Count * 20f;
                }
            }

            Widgets.BeginScrollView(scrollRect, ref demandScroll,
                new Rect(0f, 0f, rowWidth, contentHeight + 4f));

            float cursor = 0f;
            lastSection = (DemandSection)(-1);
            for (int i = 0; i < demandView.Count; i++)
            {
                DemandRow row = demandView[i];
                if (row.Section != lastSection)
                {
                    SectionHeader(ref cursor, rowWidth, DemandSectionTitle(row.Section));
                    lastSection = row.Section;
                }

                Rect rowRect = new Rect(0f, cursor, rowWidth, RowHeight);
                Widgets.DrawHighlightIfMouseover(rowRect);

                Rect craftButton = new Rect(
                    columns.SourceX + DemandColumns.SourceWidth - DemandColumns.CraftButtonWidth,
                    cursor + 2f, DemandColumns.CraftButtonWidth, RowHeight - 4f);
                bool showCraft = row.CanCraft;
                Rect rowClickRect = new Rect(rowRect.x, rowRect.y,
                    rowRect.width - (showCraft ? DemandColumns.CraftButtonWidth + 4f : 0f),
                    rowRect.height);
                if (Widgets.ButtonInvisible(rowClickRect))
                {
                    if (IsExpandedDemand(row))
                    {
                        expandedDemandDef = null;
                        expandedDemandStuff = null;
                    }
                    else
                    {
                        expandedDemandDef = row.Def;
                        expandedDemandStuff = row.Stuff;
                    }
                }

                Color needColor = row.Need <= 0
                    ? new Color(0.7f, 0.9f, 0.7f)
                    : row.Section == DemandSection.Craft
                        ? new Color(1f, 0.68f, 0.5f)
                        : new Color(0.78f, 0.72f, 0.62f);

                Rect weaponCell = new Rect(columns.WeaponX, cursor, columns.WeaponWidth, RowHeight);
                if (row.BestCount > 0)
                {
                    DrawBestStar(new Rect(columns.WeaponX + 2f, cursor + 5f, 16f, 16f));
                }
                DrawCell(new Rect(columns.WeaponX + DemandColumns.BestMarkerWidth, cursor,
                        columns.WeaponWidth - DemandColumns.BestMarkerWidth, RowHeight),
                    row.Label, TextAnchor.MiddleLeft, GameFont.Small, Color.white);
                if (row.BestCount > 0)
                {
                    TooltipHandler.TipRegion(weaponCell, string.Format(
                        "Best option in this section for {0} colonist{1}. Material: {2}.",
                        row.BestCount, row.BestCount == 1 ? string.Empty : "s",
                        row.Stuff == null ? "fixed" : row.Stuff.label));
                }
                else
                {
                    TooltipHandler.TipRegion(weaponCell, row.Section == DemandSection.Owned
                        ? "Owned copy shown for comparison. Enable Show owned to keep this section visible."
                        : "An upgrade, but not the best option in this section for any colonist.");
                }

                Rect valueCell = new Rect(columns.ValueX, cursor, DemandColumns.ValueWidth, RowHeight);
                DrawCell(valueCell, MarketValueText(row.MarketValue), TextAnchor.MiddleRight,
                    GameFont.Small, new Color(0.88f, 0.85f, 0.68f));
                TipCell(valueCell, row.Section == DemandSection.Owned
                    ? "Base market value in silver for this owned copy, before negotiator skill and buy/sell multipliers."
                    : "Base market value in silver for one normal-quality copy. Actual crafted quality raises or lowers it. Before negotiator skill and buy/sell multipliers.");

                DrawCell(new Rect(columns.PowerX, cursor, DemandColumns.PowerWidth, RowHeight),
                    row.Power.ToString("0"), TextAnchor.MiddleRight, GameFont.Small,
                    new Color(0.82f, 0.82f, 0.82f));
                Rect rangeCell = new Rect(columns.RangeX, cursor, DemandColumns.RangeWidth, RowHeight);
                DrawCell(rangeCell, RangeText(row.Range), TextAnchor.MiddleRight, GameFont.Small,
                    new Color(0.72f, 0.82f, 0.92f));
                TooltipHandler.TipRegion(rangeCell, "Maximum firing range in tiles.");

                Rect costCell = new Rect(columns.CostX, cursor, DemandColumns.CostWidth, RowHeight);
                DrawDemandCost(costCell, row, snapshot.Map);

                Rect scoreCell = new Rect(columns.ScoreX, cursor, DemandColumns.ScoreWidth, RowHeight);
                float shownScore = demandRoleFilter == RoleFilter.All
                    ? row.TotalScore
                    : DemandRoleScore(row, demandRoleFilter);
                DrawCell(scoreCell, shownScore.ToString("0"), TextAnchor.MiddleRight, GameFont.Small,
                    new Color(0.9f, 0.86f, 0.7f));
                TooltipHandler.TipRegion(scoreCell,
                    demandRoleFilter == RoleFilter.All
                        ? "Range-aware expected value for the colonists who want it: effective DPS at each colonist's preferred distance, multiplied by fit and variety. This is the sum across interested colonists, not a single weapon score."
                        : "Range-aware expected value from " + RoleFilterLabel(demandRoleFilter) +
                          " colonists only. Switch to All to see the total across every interested colonist.");

                Rect slotCell = new Rect(columns.SlotX, cursor, DemandColumns.SlotWidth, RowHeight);
                DrawCell(slotCell, SlotText(row), TextAnchor.MiddleLeft, GameFont.Small,
                    SlotColor(row));
                TipCell(slotCell, SlotTooltip(row));
                DrawCell(new Rect(columns.WantedX, cursor, DemandColumns.WantedWidth, RowHeight),
                    row.Wanted.ToString(), TextAnchor.MiddleRight);
                DrawCell(new Rect(columns.OwnedX, cursor, DemandColumns.OwnedWidth, RowHeight),
                    OwnedText(row), TextAnchor.MiddleRight, GameFont.Small,
                    row.Forbidden > 0 ? new Color(1f, 0.8f, 0.42f) : Color.white);
                Rect ownedCell = new Rect(columns.OwnedX, cursor, DemandColumns.OwnedWidth, RowHeight);
                TipCell(ownedCell, row.Forbidden > 0
                    ? string.Format("{0} owned copies of this material, including {1} forbidden. Forbidden copies count as owned but cannot be used until you unforbid them.", row.Owned, row.Forbidden)
                    : string.Format("{0} owned copies of this material.", row.Owned));

                Rect needCell = new Rect(columns.NeedX, cursor, DemandColumns.NeedWidth, RowHeight);
                DrawCell(needCell, row.Need <= 0 ? "enough" : row.Need.ToString(),
                    TextAnchor.MiddleRight, GameFont.Small, needColor);
                if (row.Need <= 0)
                {
                    TooltipHandler.TipRegion(needCell,
                        "Enough copies of this material are already owned. This row is either the current ideal or an owned comparison row.");
                }
                else if (row.Forbidden > 0)
                {
                    int afterUnforbid = Mathf.Max(0, row.Wanted - row.Owned);
                    string tip;
                    if (afterUnforbid >= row.Need)
                    {
                        tip = string.Format(
                            "{0} missing after counting owned copies; {1} of them are forbidden.",
                            row.Need, row.Forbidden);
                    }
                    else if (afterUnforbid == 0)
                    {
                        tip = string.Format(
                            "{0} missing while {1} owned {2} forbidden. Unforbid instead; no extra copies are needed.",
                            row.Need, row.Forbidden,
                            row.Forbidden == 1 ? "copy is" : "copies are");
                    }
                    else
                    {
                        tip = string.Format(
                            "{0} missing while {1} owned {2} forbidden. Unforbid first; then only {3} more needed.",
                            row.Need, row.Forbidden,
                            row.Forbidden == 1 ? "copy is" : "copies are", afterUnforbid);
                    }
                    TooltipHandler.TipRegion(needCell, tip);
                }

                DrawCell(new Rect(columns.GainX, cursor, DemandColumns.GainWidth, RowHeight),
                    GainText(row, demandRoleFilter), TextAnchor.MiddleRight, GameFont.Small,
                    new Color(0.72f, 0.9f, 0.72f));
                Rect sourceTextRect = new Rect(columns.SourceX, cursor,
                    DemandColumns.SourceWidth -
                    (showCraft ? DemandColumns.CraftButtonWidth + 4f : 0f), RowHeight);
                DrawCell(sourceTextRect, SourceText(row), TextAnchor.MiddleLeft, GameFont.Small,
                    SourceColor(row));
                TipCell(sourceTextRect, SourceText(row));
                if (showCraft)
                {
                    if (Widgets.ButtonText(craftButton, "Craft"))
                    {
                        DemandCrafting.TryAddBill(row.Def, row.Stuff, snapshot.Map, out _);
                    }
                    TooltipHandler.TipRegion(craftButton,
                        (string.IsNullOrEmpty(row.CostTooltip) ? string.Empty : row.CostTooltip + "\n") +
                        "Add a 1x " + (row.Stuff == null ? string.Empty : row.Stuff.label + " ") +
                        row.Def.label + " bill at " + row.BenchLabel +
                        ". This does not equip the weapon.");
                }

                cursor += RowHeight;

                if (IsExpandedDemand(row))
                {
                    for (int j = 0; j < row.Wants.Count; j++)
                    {
                        DrawWantLine(row.Wants[j], cursor, columns);
                        cursor += 20f;
                    }
                }
            }

            Widgets.EndScrollView();
        }

        private static void DrawDemandCost(Rect cell, DemandRow row, Map map)
        {
            if (row.Section == DemandSection.Owned)
            {
                DrawCell(cell, "-", TextAnchor.MiddleRight, GameFont.Tiny,
                    new Color(0.62f, 0.62f, 0.62f));
                TipCell(cell, "Owned copy; no crafting cost applies.");
                return;
            }

            if (row.Costs.Count == 0)
            {
                DrawCell(cell, "-", TextAnchor.MiddleRight, GameFont.Tiny,
                    new Color(0.62f, 0.62f, 0.62f));
                TipCell(cell, row.CostTooltip ?? "No material cost is known for this variant.");
                return;
            }

            GameFont previousFont = Text.Font;
            Text.Font = GameFont.Tiny;
            float x = cell.x + 2f;
            float right = cell.xMax - 2f;
            int shown = 0;
            for (int i = 0; i < row.Costs.Count; i++)
            {
                ThingDefCountClass cost = row.Costs[i];
                string amount = "x" + cost.count;
                float amountWidth = Text.CalcSize(amount).x + 2f;
                float groupWidth = 20f + amountWidth + 6f;
                if (x + groupWidth > right)
                {
                    break;
                }

                Rect iconRect = new Rect(x, cell.y + 4f, 18f, 18f);
                Color previousColor = GUI.color;
                GUI.color = Color.white;
                Widgets.ThingIcon(iconRect, cost.thingDef, null, null, 1f);
                GUI.color = previousColor;
                x += 20f;

                int needed = Mathf.Max(1, row.Need);
                int stock = map == null ? int.MaxValue : map.resourceCounter.GetCount(cost.thingDef);
                bool enough = stock >= cost.count * needed;
                DrawCell(new Rect(x, cell.y, amountWidth, cell.height), amount,
                    TextAnchor.MiddleLeft, GameFont.Tiny,
                    enough ? new Color(0.78f, 0.82f, 0.72f) : BlockedSlotColor);
                x += amountWidth + 6f;
                shown++;
            }

            if (shown < row.Costs.Count)
            {
                DrawCell(new Rect(x, cell.y, Mathf.Max(20f, right - x), cell.height),
                    "+" + (row.Costs.Count - shown), TextAnchor.MiddleLeft, GameFont.Tiny,
                    new Color(0.72f, 0.72f, 0.72f));
            }
            Text.Font = previousFont;

            string costTip = row.CostTooltip ??
                             "Materials needed for one copy. Stock is read from the current map.";
            if (row.Need > 1)
            {
                List<string> totals = new List<string>();
                for (int i = 0; i < row.Costs.Count; i++)
                {
                    ThingDefCountClass cost = row.Costs[i];
                    totals.Add((cost.count * row.Need) + " " + cost.thingDef.label);
                }
                costTip += "\nFor " + row.Need + " copies: " + string.Join(", ", totals);
            }
            TipCell(cell, costTip);
        }

        private void BuildDemandView(ArmorySnapshot snapshot)
        {
            demandView.Clear();
            for (int i = 0; i < snapshot.Demand.Count; i++)
            {
                DemandRow row = snapshot.Demand[i];
                if (row.Section == DemandSection.Owned)
                {
                    if (showOwnedDemand)
                    {
                        demandView.Add(row);
                    }
                    continue;
                }
                if (!DemandMatchesRole(row, demandRoleFilter))
                {
                    continue;
                }
                demandView.Add(row);
            }

            if (demandRoleFilter != RoleFilter.All)
            {
                demandView.Sort((a, b) =>
                {
                    int bySection = a.Section.CompareTo(b.Section);
                    if (bySection != 0)
                    {
                        return bySection;
                    }
                    int byRole = DemandRoleScore(b, demandRoleFilter)
                        .CompareTo(DemandRoleScore(a, demandRoleFilter));
                    if (byRole != 0)
                    {
                        return byRole;
                    }
                    int byScore = b.TotalScore.CompareTo(a.TotalScore);
                    return byScore != 0
                        ? byScore
                        : string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase);
                });
            }
        }

        private static bool DemandMatchesRole(DemandRow row, RoleFilter filter)
        {
            if (filter == RoleFilter.All)
            {
                return true;
            }
            string role = RoleFilterLabel(filter);
            for (int i = 0; i < row.Wants.Count; i++)
            {
                if (row.Wants[i].Role == role)
                {
                    return true;
                }
            }
            return false;
        }

        private static float DemandRoleScore(DemandRow row, RoleFilter filter)
        {
            if (filter == RoleFilter.All)
            {
                return row.TotalScore;
            }
            string role = RoleFilterLabel(filter);
            float score = 0f;
            for (int i = 0; i < row.Wants.Count; i++)
            {
                if (row.Wants[i].Role == role)
                {
                    score += row.Wants[i].Score;
                }
            }
            return score;
        }

        private bool IsExpandedDemand(DemandRow row)
        {
            return row != null && expandedDemandDef == row.Def &&
                   expandedDemandStuff == row.Stuff;
        }

        private static Texture2D bestStar;

        private static Texture2D BestStar
        {
            get
            {
                if (bestStar == null)
                {
                    bestStar = ContentFinder<Texture2D>.Get("UI/Icons/ArmoryBestStar", false);
                }
                return bestStar;
            }
        }

        private static void DrawBestStar(Rect rect)
        {
            Texture2D star = BestStar;
            if (star == null)
            {
                return;
            }
            Color previous = GUI.color;
            GUI.color = Color.white;
            GUI.DrawTexture(rect, star, ScaleMode.ScaleToFit, true);
            GUI.color = previous;
        }

        private static void DrawDemandHeader(Rect rect, DemandColumns columns)
        {
            Color color = new Color(0.68f, 0.68f, 0.68f);
            DrawCell(new Rect(rect.x + columns.WeaponX + DemandColumns.BestMarkerWidth, rect.y,
                    columns.WeaponWidth - DemandColumns.BestMarkerWidth, rect.height),
                "Weapon", TextAnchor.MiddleLeft, GameFont.Tiny, color);
            Rect valueRect = new Rect(rect.x + columns.ValueX, rect.y, DemandColumns.ValueWidth,
                rect.height);
            DrawCell(valueRect, "Value", TextAnchor.MiddleRight, GameFont.Tiny, color);
            TooltipHandler.TipRegion(valueRect,
                "Base market value in silver per copy, before negotiator skill and buy/sell multipliers. Craft, Research and Buy rows assume normal quality; Owned rows use the actual best copy.");
            Rect powerRect = new Rect(rect.x + columns.PowerX, rect.y, DemandColumns.PowerWidth,
                rect.height);
            DrawCell(powerRect, "Power", TextAnchor.MiddleRight, GameFont.Tiny, color);
            TooltipHandler.TipRegion(powerRect,
                "Base strength before range and colonist fit. Craft, Research and Buy rows assume normal quality; Owned rows use the actual best copy. Score is the range-aware value used for sorting.");
            Rect rangeRect = new Rect(rect.x + columns.RangeX, rect.y, DemandColumns.RangeWidth,
                rect.height);
            DrawCell(rangeRect, "Range", TextAnchor.MiddleRight, GameFont.Tiny, color);
            TooltipHandler.TipRegion(rangeRect, "Maximum firing range in tiles.");
            Rect costRect = new Rect(rect.x + columns.CostX, rect.y, DemandColumns.CostWidth,
                rect.height);
            DrawCell(costRect, "Cost", TextAnchor.MiddleLeft, GameFont.Tiny, color);
            TooltipHandler.TipRegion(costRect,
                "Per-copy ingredients as icons with x counts. An orange count means stock cannot cover all needed copies; you can still queue the bill. Hover for the full ingredient list, current stock and total for the needed copies.");
            Rect scoreRect = new Rect(rect.x + columns.ScoreX, rect.y, DemandColumns.ScoreWidth,
                rect.height);
            DrawCell(scoreRect, "Score", TextAnchor.MiddleRight, GameFont.Tiny, color);
            TooltipHandler.TipRegion(scoreRect,
                "Expected range-aware value for the colonists who want it: effective DPS at each colonist's preferred distance, multiplied by fit and variety. Rows are sorted by this inside each section.");
            Rect slotRect = new Rect(rect.x + columns.SlotX, rect.y, DemandColumns.SlotWidth,
                rect.height);
            DrawCell(slotRect, "Slot", TextAnchor.MiddleLeft, GameFont.Tiny, color);
            TooltipHandler.TipRegion(slotRect,
                "Where the weapon is wanted: Hand, Sidearm 1, Sidearm 2, or several. Hover a slot for counts; expand a row to see each colonist.");
            Rect wantRect = new Rect(rect.x + columns.WantedX, rect.y, DemandColumns.WantedWidth,
                rect.height);
            DrawCell(wantRect, "Wanted by", TextAnchor.MiddleRight, GameFont.Tiny, color);
            TooltipHandler.TipRegion(wantRect,
                "Number of colonists who would improve with this weapon. A colonist can appear in several rows; each row is an independent option.");
            Rect ownedRect = new Rect(rect.x + columns.OwnedX, rect.y, DemandColumns.OwnedWidth,
                rect.height);
            DrawCell(ownedRect, "Owned", TextAnchor.MiddleRight, GameFont.Tiny, color);
            TooltipHandler.TipRegion(ownedRect,
                "Total owned copies, including forbidden copies. Forbidden stock counts as owned but cannot be used until you unforbid it.");
            Rect needRect = new Rect(rect.x + columns.NeedX, rect.y, DemandColumns.NeedWidth,
                rect.height);
            DrawCell(needRect, "Needed", TextAnchor.MiddleRight, GameFont.Tiny, color);
            TooltipHandler.TipRegion(needRect,
                "Copies still missing after counting owned weapons that are not forbidden. Unforbid stock before crafting more.");
            Rect gainRect = new Rect(rect.x + columns.GainX, rect.y, DemandColumns.GainWidth,
                rect.height);
            DrawCell(gainRect, "Gain", TextAnchor.MiddleRight, GameFont.Tiny, color);
            TooltipHandler.TipRegion(gainRect,
                "Improvement over the current weapon. 'new slot' means the colonist has no weapon in that slot yet; 'switch type' means they hold the other hand type. The row value is the average; expand the row to see each colonist.");
            Rect sourceRect = new Rect(rect.x + columns.SourceX, rect.y,
                DemandColumns.SourceWidth, rect.height);
            DrawCell(sourceRect, "Source", TextAnchor.MiddleLeft, GameFont.Tiny, color);
            TooltipHandler.TipRegion(sourceRect,
                "Craft: the best built bench, or the best unlocked bench if none is built yet. Research: the named project unlocks it. Buy: a trader is the only source. Owned: an existing copy shown by Show owned. Craft rows with a built bench also show a Craft button that creates one 1x bill for that row's material.");
        }

        private static string DemandSectionTitle(DemandSection section)
        {
            switch (section)
            {
                case DemandSection.Research:
                    return "Research";
                case DemandSection.Buy:
                    return "Buy";
                case DemandSection.Owned:
                    return "Owned";
                default:
                    return "Craft";
            }
        }

        private static string OwnedText(DemandRow row)
        {
            return row.Owned.ToString();
        }

        private static string SlotText(DemandRow row)
        {
            if (row.Section == DemandSection.Owned || row.Wanted <= 0)
            {
                return "-";
            }
            int kinds = (row.WantedHand > 0 ? 1 : 0) + (row.WantedBackup > 0 ? 1 : 0) +
                        (row.WantedSidearmTwo > 0 ? 1 : 0);
            if (kinds > 1)
            {
                return "Both";
            }
            if (row.WantedHand > 0)
            {
                return "Hand";
            }
            return row.WantedBackup > 0 ? "Sidearm 1" : "Sidearm 2";
        }

        private static Color SlotColor(DemandRow row)
        {
            if (row.Section == DemandSection.Owned || row.Wanted <= 0)
            {
                return new Color(0.62f, 0.62f, 0.62f);
            }
            int kinds = (row.WantedHand > 0 ? 1 : 0) + (row.WantedBackup > 0 ? 1 : 0) +
                        (row.WantedSidearmTwo > 0 ? 1 : 0);
            if (kinds > 1)
            {
                return BothSlotColor;
            }
            return row.WantedHand > 0 ? HandSlotColor : BackupSlotColor;
        }

        private static string SlotTooltip(DemandRow row)
        {
            if (row.Section == DemandSection.Owned || row.Wanted <= 0)
            {
                return "Owned copy shown for comparison; no colonist has this variant as a needed upgrade.";
            }
            int kinds = (row.WantedHand > 0 ? 1 : 0) + (row.WantedBackup > 0 ? 1 : 0) +
                        (row.WantedSidearmTwo > 0 ? 1 : 0);
            if (kinds > 1)
            {
                return string.Format(
                    "Wanted for {0} hand, {1} Sidearm 1 and {2} Sidearm 2 slot(s).",
                    row.WantedHand, row.WantedBackup, row.WantedSidearmTwo);
            }
            if (row.WantedHand > 0)
            {
                return "Wanted for the Hand slot.";
            }
            return row.WantedBackup > 0
                ? "Wanted for Sidearm 1 (the opposite-type slot)."
                : "Wanted for Sidearm 2 (the ranged complement).";
        }

        private static string GainText(DemandRow row, RoleFilter filter)
        {
            if (row.Section == DemandSection.Owned)
            {
                return "-";
            }
            if (filter != RoleFilter.All)
            {
                string role = RoleFilterLabel(filter);
                int known = 0;
                int newCount = 0;
                int switchCount = 0;
                float knownGain = 0f;
                for (int i = 0; i < row.Wants.Count; i++)
                {
                    DemandWant want = row.Wants[i];
                    if (want.Role != role)
                    {
                        continue;
                    }
                    if (want.TypeSwitch)
                    {
                        switchCount++;
                    }
                    else if (want.IsNew)
                    {
                        newCount++;
                    }
                    else
                    {
                        known++;
                        knownGain += want.Gain;
                    }
                }
                if (known > 0)
                {
                    return FormatPct(knownGain / known);
                }
                if (newCount > 0)
                {
                    return "new slot";
                }
                if (switchCount > 0)
                {
                    return "switch";
                }
                return "-";
            }
            if (row.KnownCount > 0)
            {
                return FormatPct(row.AverageGain);
            }
            if (row.NewCount > 0)
            {
                return "new slot";
            }
            if (row.TypeSwitchCount > 0)
            {
                return "switch";
            }
            return "new slot";
        }

        private static string SourceText(DemandRow row)
        {
            switch (row.Section)
            {
                case DemandSection.Research:
                    string research = row.MissingResearch ?? "locked";
                    if (row.Owned > 0 && row.Need > 0)
                    {
                        // Some copies already exist; research only unlocks additional ones.
                        research = "more: " + research;
                    }
                    return row.Buyable ? research + " · buy" : research;
                case DemandSection.Buy:
                    return "buy";
                case DemandSection.Owned:
                    return "owned";
                default:
                    if (!row.CraftableNow)
                    {
                        return "buy";
                    }
                    string craft = string.IsNullOrEmpty(row.BenchLabel)
                        ? "craft"
                        : "craft · " + row.BenchLabel;
                    return craft;
            }
        }

        private static Color SourceColor(DemandRow row)
        {
            switch (row.Section)
            {
                case DemandSection.Research:
                    return new Color(0.95f, 0.78f, 0.5f);
                case DemandSection.Buy:
                    return new Color(0.85f, 0.8f, 0.65f);
                case DemandSection.Owned:
                    return new Color(0.72f, 0.82f, 0.72f);
                default:
                    return row.MaterialsAvailable
                        ? new Color(0.7f, 0.85f, 0.95f)
                        : BlockedSlotColor;
            }
        }

        private static void DrawWantLine(DemandWant want, float cursor, DemandColumns columns)
        {
            const float nameWidth = 96f;
            float nameX = columns.WeaponX + DemandColumns.BestMarkerWidth + 8f;
            DrawCell(new Rect(nameX, cursor, nameWidth, 20f), want.Colonist,
                TextAnchor.MiddleLeft, GameFont.Small, new Color(0.78f, 0.78f, 0.78f));
            TooltipHandler.TipRegion(new Rect(nameX, cursor, nameWidth, 20f),
                want.Role == "Melee"
                    ? string.Format("{0} - Melee hand", want.Colonist)
                    : string.Format("{0} - {1}, prefers ~{2} tiles", want.Colonist,
                        want.Role ?? "role not set", want.PreferredRange));

            float currentX = nameX + nameWidth;
            float currentWidth = Mathf.Max(40f, columns.WeaponWidth - (currentX - columns.WeaponX));
            DrawCell(new Rect(currentX, cursor, currentWidth, 20f),
                "now " + want.CurrentLabel, TextAnchor.MiddleLeft, GameFont.Small,
                new Color(0.62f, 0.62f, 0.62f));

            DrawCell(new Rect(columns.ScoreX, cursor, DemandColumns.ScoreWidth, 20f),
                want.Score.ToString("0"), TextAnchor.MiddleRight, GameFont.Small,
                new Color(0.82f, 0.8f, 0.68f));
            string slot = want.Slot == WeaponSlot.Hand
                ? "Hand"
                : want.Slot == WeaponSlot.Sidearm1 ? "Sidearm 1" : "Sidearm 2";
            DrawCell(new Rect(columns.SlotX, cursor, DemandColumns.SlotWidth, 20f),
                slot, TextAnchor.MiddleLeft, GameFont.Small,
                want.Slot == WeaponSlot.Hand ? HandSlotColor : BackupSlotColor);
            DrawCell(new Rect(columns.GainX, cursor, DemandColumns.GainWidth, 20f),
                want.TypeSwitch ? "switch" : want.IsNew ? "new slot" : FormatPct(want.Gain),
                TextAnchor.MiddleRight, GameFont.Small,
                new Color(0.68f, 0.82f, 0.68f));
        }

        // ------------------------------------------------------------------ Log

        private void DrawDecisions(Rect area, ArmorySnapshot snapshot)
        {
            Widgets.DrawBoxSolid(area, new Color(0.12f, 0.12f, 0.12f));
            Rect inner = area.ContractedBy(8f);

            string status;
            Color statusColor;
            ArmorySettings settings = ArmoryMod.Settings;
            if (ArmoryMod.AutomationActive)
            {
                status = settings != null && !settings.diagnosticLogging
                    ? "Automatic equipping is ON. Persistent logging is OFF (Settings > Armory)."
                    : "Automatic equipping is ON. Decisions are written to ArmoryLogs.";
                statusColor = new Color(0.72f, 0.92f, 0.72f);
            }
            else if (settings != null && settings.autoEquipEnabled)
            {
                status = "Automatic equipping is paused while another weapon manager is loaded.";
                statusColor = new Color(1f, 0.8f, 0.42f);
            }
            else
            {
                status = "Automatic equipping is OFF. Enable it in Settings > Armory.";
                statusColor = new Color(1f, 0.8f, 0.42f);
            }

            const float buttonWidth = 104f;
            const float buttonGap = 6f;
            Rect clearButton = new Rect(inner.xMax - buttonWidth, inner.y - 2f, buttonWidth, 26f);
            Rect openButton = new Rect(clearButton.x - buttonGap - buttonWidth,
                clearButton.y, buttonWidth, clearButton.height);
            Rect snapshotButton = new Rect(openButton.x - buttonGap - buttonWidth,
                clearButton.y, buttonWidth, clearButton.height);
            DrawColoredLine(new Rect(inner.x, inner.y,
                Mathf.Max(80f, snapshotButton.x - inner.x - 8f), 22f), status, statusColor);

            if (Widgets.ButtonText(snapshotButton, "Log snapshot"))
            {
                ArmoryMapComponent.LogSnapshot(snapshot, "manual");
            }
            TooltipHandler.TipRegion(snapshotButton,
                "Write the full current plan and decision context to Player.log and the persistent Armory log.");
            if (Widgets.ButtonText(openButton, "Open logs"))
            {
                ArmoryDiagnostics.OpenLogFolder();
            }
            TooltipHandler.TipRegion(openButton,
                "Open the ArmoryLogs folder next to your save data.");
            if (Widgets.ButtonText(clearButton, "Clear log"))
            {
                ArmoryGameComponent.ClearDecisions();
            }

            List<ArmoryGameComponent.Decision> decisions = ArmoryGameComponent.Decisions;
            if (decisions == null || decisions.Count == 0)
            {
                GUI.color = new Color(0.72f, 0.72f, 0.72f);
                Widgets.Label(new Rect(inner.x, inner.y + 36f, inner.width, 24f),
                    "No automatic decisions yet. Hand and sidearm equips, drops and skips appear here with the reason.");
                GUI.color = Color.white;
                return;
            }

            float headerY = inner.y + 32f;
            Rect scrollRect = new Rect(inner.x, headerY + HeaderHeight, inner.width,
                Mathf.Max(40f, inner.yMax - (headerY + HeaderHeight)));
            float rowWidth = scrollRect.width - 20f;

            // Column layout: Ago | Colonist | Action | Weapon | Reason. The action comes
            // before the weapon so "Equip hand" / "Equip sidearm" reads as a sentence with
            // the weapon, and the reason gets the widest column.
            const float agoWidth = 60f;
            const float colonistX = 72f;
            const float colonistWidth = 120f;
            const float actionX = 204f;
            const float actionWidth = 140f;
            float weaponX = actionX + actionWidth + 12f;
            float reasonWidth = Mathf.Clamp(rowWidth - weaponX - 92f, 160f, 420f);
            float reasonX = rowWidth - 8f - reasonWidth;
            float weaponWidth = Mathf.Max(80f, reasonX - 12f - weaponX);

            Rect header = new Rect(inner.x, headerY, rowWidth, HeaderHeight);
            Color headerColor = new Color(0.68f, 0.68f, 0.68f);
            DrawCell(new Rect(header.x, header.y, agoWidth, header.height), "Ago",
                TextAnchor.MiddleRight, GameFont.Tiny, headerColor);
            DrawCell(new Rect(header.x + colonistX, header.y, colonistWidth, header.height),
                "Colonist", TextAnchor.MiddleLeft, GameFont.Tiny, headerColor);
            DrawCell(new Rect(header.x + actionX, header.y, actionWidth, header.height),
                "Action", TextAnchor.MiddleLeft, GameFont.Tiny, headerColor);
            DrawCell(new Rect(header.x + weaponX, header.y, weaponWidth, header.height),
                "Weapon", TextAnchor.MiddleLeft, GameFont.Tiny, headerColor);
            DrawCell(new Rect(header.x + reasonX, header.y, reasonWidth, header.height),
                "Reason", TextAnchor.MiddleLeft, GameFont.Tiny, headerColor);

            int now = Find.TickManager.TicksGame;
            Widgets.BeginScrollView(scrollRect, ref decisionScroll,
                new Rect(0f, 0f, rowWidth, decisions.Count * RowHeight));

            for (int i = 0; i < decisions.Count; i++)
            {
                ArmoryGameComponent.Decision decision = decisions[decisions.Count - 1 - i];
                Rect row = new Rect(0f, i * RowHeight, rowWidth, RowHeight);
                Widgets.DrawHighlightIfMouseover(row);

                int age = now - decision.Tick;
                if (age < 0)
                {
                    age = 0;
                }
                DrawCell(new Rect(0f, row.y, agoWidth, row.height), (age / 60f).ToString("0") + "s",
                    TextAnchor.MiddleRight);
                DrawCell(new Rect(colonistX, row.y, colonistWidth, row.height), decision.Colonist,
                    TextAnchor.MiddleLeft);
                DrawCell(new Rect(actionX, row.y, actionWidth, row.height),
                    DecisionLabel(decision.Kind), TextAnchor.MiddleLeft, GameFont.Small,
                    DecisionColor(decision.Kind));
                DrawCell(new Rect(weaponX, row.y, weaponWidth, row.height), decision.Weapon,
                    TextAnchor.MiddleLeft);
                DrawCell(new Rect(reasonX, row.y, reasonWidth, row.height), decision.Reason,
                    TextAnchor.MiddleLeft);
            }

            Widgets.EndScrollView();
        }

        /// <summary>Log-tab action label for a recorded decision.</summary>
        private static string DecisionLabel(DecisionKind kind)
        {
            switch (kind)
            {
                case DecisionKind.EquipHand:
                    return "Equip hand weapon";
                // Sidearm pickups are recorded when the job is queued, not completed.
                case DecisionKind.EquipBackup:
                    return "Queue Sidearm 1";
                case DecisionKind.EquipSidearmTwo:
                    return "Queue Sidearm 2";
                case DecisionKind.SkipUpgrade:
                    return "Skip upgrade";
                case DecisionKind.DropBackup:
                    return "Drop sidearm";
                case DecisionKind.DropExtraSidearm:
                    return "Drop extra sidearm";
                case DecisionKind.ForgetSidearmMemory:
                    return "Forget SS sidearm";
                case DecisionKind.RememberSidearm:
                    return "Remember SS sidearm";
                case DecisionKind.DropFailed:
                    return "Drop failed";
                case DecisionKind.RestoreBackup:
                    return "Queue sidearm restore";
                case DecisionKind.AlignSimpleSidearms:
                    return "Align SS hand";
                default:
                    return kind.ToString();
            }
        }

        private static Color DecisionColor(DecisionKind kind)
        {
            switch (kind)
            {
                case DecisionKind.EquipHand:
                    return new Color(0.72f, 0.92f, 0.72f);
                case DecisionKind.EquipBackup:
                case DecisionKind.EquipSidearmTwo:
                case DecisionKind.AlignSimpleSidearms:
                case DecisionKind.RememberSidearm:
                    return new Color(0.72f, 0.84f, 0.95f);
                case DecisionKind.DropBackup:
                case DecisionKind.DropExtraSidearm:
                case DecisionKind.ForgetSidearmMemory:
                    return new Color(0.7f, 0.8f, 0.9f);
                default:
                    return new Color(1f, 0.78f, 0.45f);
            }
        }

        // -------------------------------------------------------------- Helpers

        private static void SectionHeader(ref float cursor, float width, string label)
        {
            // Draw a full-width divider plus white text so slot sections read as table
            // headers rather than as another body line.
            Widgets.DrawBoxSolid(new Rect(0f, cursor, width, 1f), new Color(1f, 1f, 1f, 0.22f));
            DrawCell(new Rect(0f, cursor + 3f, width, 22f), label, TextAnchor.MiddleLeft,
                GameFont.Small, Color.white);
            cursor += 28f;
        }

        private static void DrawColoredLine(Rect rect, string text, Color color)
        {
            DrawCell(rect, text, TextAnchor.MiddleLeft, GameFont.Small, color);
        }

        private static void DrawReasonLine(Rect rect, ref float y, string reason)
        {
            DrawColoredLine(new Rect(rect.x + 14f, y, rect.width - 14f, 20f),
                "Reason: " + (string.IsNullOrEmpty(reason) ? "blocked" : reason),
                new Color(1f, 0.78f, 0.45f));
            y += 20f;
        }

        private static Color StatusColor(Candidate candidate)
        {
            if (candidate.Ready)
            {
                return new Color(0.7f, 0.9f, 0.7f);
            }
            return candidate.Hard ? new Color(1f, 0.55f, 0.55f) : new Color(1f, 0.8f, 0.42f);
        }

        private static void TipCell(Rect rect, string text)
        {
            if (!string.IsNullOrEmpty(text))
            {
                TooltipHandler.TipRegion(rect, TextUtil.StripTags(text));
            }
        }

        private static void DrawCell(Rect rect, string text, TextAnchor anchor)
        {
            DrawCell(rect, text, anchor, GameFont.Small, GUI.color);
        }

        private static void DrawCell(Rect rect, string text, TextAnchor anchor, GameFont font)
        {
            DrawCell(rect, text, anchor, font, GUI.color);
        }

        private static void DrawCell(Rect rect, string text, TextAnchor anchor, GameFont font, Color color)
        {
            if (text == null)
            {
                text = string.Empty;
            }

            Color previousColor = GUI.color;
            bool previousWrap = Text.WordWrap;
            GUI.color = color;
            Text.Font = font;
            Text.Anchor = anchor;
            Text.WordWrap = false;

            // Rich text (Quality Colors) is rendered as-is when the visible text fits.
            // Truncation would cut the tags, so only then fall back to plain text.
            string plain = TextUtil.StripTags(text);
            if (plain.Length > 0 && Text.CalcSize(plain).x <= rect.width - 2f)
            {
                Widgets.Label(rect, text);
            }
            else
            {
                Widgets.LabelEllipses(rect, plain);
            }

            Text.WordWrap = previousWrap;
            Text.Anchor = TextAnchor.UpperLeft;
            Text.Font = GameFont.Small;
            GUI.color = previousColor;
        }

        private static string RangeText(float range)
        {
            return range <= 0.01f ? "-" : range.ToString("0.0");
        }

        private static string MarketValueText(float value)
        {
            return value <= 0.01f ? "-" : value.ToStringMoney("N0");
        }

        private static string FormatPct(float value)
        {
            int percent = Mathf.RoundToInt(value * 100f);
            return percent > 0 ? "+" + percent + "%" : percent + "%";
        }
    }
}


