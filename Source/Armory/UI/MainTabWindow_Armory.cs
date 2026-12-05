using System;
using System.Collections.Generic;
using Armory.Compatibility;
using RimWorld;
using UnityEngine;
using Verse;

namespace Armory
{
    public partial class MainTabWindow_Armory : MainTabWindow
    {
        private enum ArmoryView
        {
            Colonists,
            Weapons,
            Upgrades,
            Readiness,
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
        private Vector2 readinessScroll;
        private ThingDef expandedUpgradeDef;
        private ThingDef expandedUpgradeStuff;
        private bool showOwnedUpgrades;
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
        private readonly List<UpgradeRow> demandView = new List<UpgradeRow>();

        private const float RowHeight = 26f;
        private const float HeaderHeight = 22f;
        private const float PawnRowHeight = 26f;


        public override Vector2 RequestedTabSize
        {
            get
            {
                // Grow with the screen so wide or high-resolution displays get room for
                // the detail panes; 1280x720 is the floor (1080p at UI scale 1).
                float width = Mathf.Clamp(UI.screenWidth * 0.7f, 1280f, 2200f);
                float height = Mathf.Clamp(UI.screenHeight * 0.72f, 720f, 1000f);
                return new Vector2(Mathf.Min(width, UI.screenWidth),
                    Mathf.Min(height, UI.screenHeight - 35f));
            }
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
                    DrawUpgrades(content, snapshot);
                    break;
                case ArmoryView.Readiness:
                    DrawReadiness(content, snapshot);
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
                    "Each colonist's primary weapon, backup and situational sidearm, status and ranked alternatives. Listed in colonist-bar order; drag portraits to reorder. Double-click a row to jump to that colonist on the map."))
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
            if (TabButton(new Rect(x, rect.y, 110f, rect.height), "Readiness", view == ArmoryView.Readiness,
                    "How well each colonist is armed compared with the best weapons the colony can craft, plus the squad's firepower by range and its roles."))
            {
                view = ArmoryView.Readiness;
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
            GUI.color = ArmoryStyle.Muted;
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
        /// Test/diagnostic hook: switch to a view by name (Colonists, Weapons, Upgrades, Readiness,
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
                pawnListScroll.y = Mathf.Max(0f, (selectedPawn - 3) * PawnRowHeight);
            }
            return true;
        }

        // -------------------------------------------------------------- Helpers

        private static void SectionHeader(ref float cursor, float width, string label)
        {
            ArmoryStyle.SectionBar(new Rect(0f, cursor, width, ArmoryStyle.BarHeight), label, null);
            cursor += ArmoryStyle.BarHeight + 4f;
        }

        private static void DrawColoredLine(Rect rect, string text, Color color)
        {
            DrawCell(rect, text, TextAnchor.MiddleLeft, GameFont.Small, color);
        }

        private static void DrawReasonLine(Rect rect, ref float y, string reason)
        {
            DrawColoredLine(new Rect(rect.x + 14f, y, rect.width - 14f, 20f),
                "Reason: " + (string.IsNullOrEmpty(reason) ? "blocked" : reason),
                ArmoryStyle.Warn);
            y += 20f;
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
            ArmoryStyle.Label(rect, text, anchor, font, color);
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


