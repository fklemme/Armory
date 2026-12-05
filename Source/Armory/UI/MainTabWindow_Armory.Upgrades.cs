using System;
using System.Collections.Generic;
using Armory.Compatibility;
using RimWorld;
using UnityEngine;
using Verse;

namespace Armory
{
    public partial class MainTabWindow_Armory
    {
        /// <summary>Fixed column layout shared by the Upgrades header and rows.</summary>
        private struct UpgradeColumns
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

            public static UpgradeColumns For(float rowWidth)
            {
                UpgradeColumns columns = new UpgradeColumns();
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

        private void DrawUpgrades(Rect area, ArmorySnapshot snapshot)
        {
            Map map = Find.CurrentMap;
            ArmoryMapComponent component = map == null
                ? null
                : map.GetComponent<ArmoryMapComponent>();
            if (component != null)
            {
                component.EnsureUpgrades(snapshot);
            }
            bool demandPending = component != null &&
                                 (component.UpgradesUpdating || component.SnapshotUpdating);

            Widgets.DrawBoxSolid(area, ArmoryStyle.Panel);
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
                "Show owned", ref showOwnedUpgrades);
            TooltipHandler.TipRegion(new Rect(inner.xMax - 124f, inner.y + 21f, 124f, 24f),
                "Also list owned material variants in an Owned section, so craft rows can be compared with what you already have. Owned rows are shown regardless of the role filter.");
            Text.WordWrap = previousWrap;

            BuildUpgradeView(snapshot);
            if (demandView.Count == 0)
            {
                string message = snapshot.Upgrades.Count == 0
                    ? (demandPending
                        ? "Calculating upgrade demand..."
                        : (WeaponCatalog.HasObtainable
                            ? "No upgrade options were found for eligible colonists and managed slots."
                            : "No obtainable weapon defs were found. Run Armory > Log weapon snapshot and check the log."))
                    : "No upgrade rows match this role/filter. Enable Show owned or choose All.";
                GUI.color = ArmoryStyle.Muted;
                Widgets.Label(new Rect(inner.x, inner.y + 52f, inner.width, 24f), message);
                GUI.color = Color.white;
                return;
            }

            float headerY = inner.y + 50f;
            Rect scrollRect = new Rect(inner.x, headerY + HeaderHeight, inner.width,
                Mathf.Max(40f, inner.yMax - (headerY + HeaderHeight)));
            float rowWidth = scrollRect.width - 20f;
            UpgradeColumns columns = UpgradeColumns.For(rowWidth);
            DrawUpgradeHeader(new Rect(inner.x, headerY, rowWidth, HeaderHeight), columns);

            float contentHeight = 0f;
            UpgradeSection lastSection = (UpgradeSection)(-1);
            for (int i = 0; i < demandView.Count; i++)
            {
                UpgradeRow row = demandView[i];
                if (row.Section != lastSection)
                {
                    contentHeight += 28f;
                    lastSection = row.Section;
                }
                contentHeight += RowHeight;
                if (IsExpandedUpgrade(row))
                {
                    contentHeight += row.Wants.Count * 20f;
                }
            }

            Widgets.BeginScrollView(scrollRect, ref demandScroll,
                new Rect(0f, 0f, rowWidth, contentHeight + 4f));

            float cursor = 0f;
            lastSection = (UpgradeSection)(-1);
            for (int i = 0; i < demandView.Count; i++)
            {
                UpgradeRow row = demandView[i];
                if (row.Section != lastSection)
                {
                    SectionHeader(ref cursor, rowWidth, UpgradeSectionTitle(row.Section));
                    lastSection = row.Section;
                }

                Rect rowRect = new Rect(0f, cursor, rowWidth, RowHeight);
                Widgets.DrawHighlightIfMouseover(rowRect);

                Rect craftButton = new Rect(
                    columns.SourceX + UpgradeColumns.SourceWidth - UpgradeColumns.CraftButtonWidth,
                    cursor + 2f, UpgradeColumns.CraftButtonWidth, RowHeight - 4f);
                bool showCraft = row.CanCraft;
                Rect rowClickRect = new Rect(rowRect.x, rowRect.y,
                    rowRect.width - (showCraft ? UpgradeColumns.CraftButtonWidth + 4f : 0f),
                    rowRect.height);
                if (Widgets.ButtonInvisible(rowClickRect))
                {
                    if (IsExpandedUpgrade(row))
                    {
                        expandedUpgradeDef = null;
                        expandedUpgradeStuff = null;
                    }
                    else
                    {
                        expandedUpgradeDef = row.Def;
                        expandedUpgradeStuff = row.Stuff;
                    }
                }

                Color needColor = row.Need <= 0
                    ? ArmoryStyle.Ok
                    : row.Section == UpgradeSection.Craft
                        ? new Color(1f, 0.68f, 0.5f)
                        : new Color(0.78f, 0.72f, 0.62f);

                Rect weaponCell = new Rect(columns.WeaponX, cursor, columns.WeaponWidth, RowHeight);
                if (row.BestCount > 0)
                {
                    DrawBestStar(new Rect(columns.WeaponX + 2f, cursor + 5f, 16f, 16f));
                }
                DrawCell(new Rect(columns.WeaponX + UpgradeColumns.BestMarkerWidth, cursor,
                        columns.WeaponWidth - UpgradeColumns.BestMarkerWidth, RowHeight),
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
                    TooltipHandler.TipRegion(weaponCell, row.Section == UpgradeSection.Owned
                        ? "Owned copy shown for comparison. Enable Show owned to keep this section visible."
                        : "An upgrade, but not the best option in this section for any colonist.");
                }

                Rect valueCell = new Rect(columns.ValueX, cursor, UpgradeColumns.ValueWidth, RowHeight);
                DrawCell(valueCell, MarketValueText(row.MarketValue), TextAnchor.MiddleRight,
                    GameFont.Small, new Color(0.88f, 0.85f, 0.68f));
                TipCell(valueCell, row.Section == UpgradeSection.Owned
                    ? "Base market value in silver for this owned copy, before negotiator skill and buy/sell multipliers."
                    : "Base market value in silver for one normal-quality copy. Actual crafted quality raises or lowers it. Before negotiator skill and buy/sell multipliers.");

                DrawCell(new Rect(columns.PowerX, cursor, UpgradeColumns.PowerWidth, RowHeight),
                    row.Power.ToString("0"), TextAnchor.MiddleRight, GameFont.Small,
                    new Color(0.82f, 0.82f, 0.82f));
                Rect rangeCell = new Rect(columns.RangeX, cursor, UpgradeColumns.RangeWidth, RowHeight);
                DrawCell(rangeCell, RangeText(row.Range), TextAnchor.MiddleRight, GameFont.Small,
                    new Color(0.72f, 0.82f, 0.92f));
                TooltipHandler.TipRegion(rangeCell, "Maximum firing range in tiles.");

                Rect costCell = new Rect(columns.CostX, cursor, UpgradeColumns.CostWidth, RowHeight);
                DrawUpgradeCost(costCell, row, snapshot.Map);

                Rect scoreCell = new Rect(columns.ScoreX, cursor, UpgradeColumns.ScoreWidth, RowHeight);
                float shownScore = demandRoleFilter == RoleFilter.All
                    ? row.TotalScore
                    : UpgradeRoleScore(row, demandRoleFilter);
                DrawCell(scoreCell, shownScore.ToString("0"), TextAnchor.MiddleRight, GameFont.Small,
                    new Color(0.9f, 0.86f, 0.7f));
                TooltipHandler.TipRegion(scoreCell,
                    demandRoleFilter == RoleFilter.All
                        ? "Range-aware expected value for the colonists who want it: effective DPS at each colonist's preferred distance, multiplied by fit and variety. This is the sum across interested colonists, not a single weapon score."
                        : "Range-aware expected value from " + RoleFilterLabel(demandRoleFilter) +
                          " colonists only. Switch to All to see the total across every interested colonist.");

                Rect slotCell = new Rect(columns.SlotX, cursor, UpgradeColumns.SlotWidth, RowHeight);
                DrawCell(slotCell, SlotText(row), TextAnchor.MiddleLeft, GameFont.Small,
                    SlotColor(row));
                TipCell(slotCell, SlotTooltip(row));
                DrawCell(new Rect(columns.WantedX, cursor, UpgradeColumns.WantedWidth, RowHeight),
                    row.Wanted.ToString(), TextAnchor.MiddleRight);
                DrawCell(new Rect(columns.OwnedX, cursor, UpgradeColumns.OwnedWidth, RowHeight),
                    OwnedText(row), TextAnchor.MiddleRight, GameFont.Small,
                    row.Forbidden > 0 ? ArmoryStyle.Warn : Color.white);
                Rect ownedCell = new Rect(columns.OwnedX, cursor, UpgradeColumns.OwnedWidth, RowHeight);
                TipCell(ownedCell, row.Forbidden > 0
                    ? string.Format("{0} owned copies of this material, including {1} forbidden. Forbidden copies count as owned but cannot be used until you unforbid them.", row.Owned, row.Forbidden)
                    : string.Format("{0} owned copies of this material.", row.Owned));

                Rect needCell = new Rect(columns.NeedX, cursor, UpgradeColumns.NeedWidth, RowHeight);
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

                DrawCell(new Rect(columns.GainX, cursor, UpgradeColumns.GainWidth, RowHeight),
                    GainText(row, demandRoleFilter), TextAnchor.MiddleRight, GameFont.Small,
                    ArmoryStyle.Ok);
                Rect sourceTextRect = new Rect(columns.SourceX, cursor,
                    UpgradeColumns.SourceWidth -
                    (showCraft ? UpgradeColumns.CraftButtonWidth + 4f : 0f), RowHeight);
                DrawCell(sourceTextRect, SourceText(row), TextAnchor.MiddleLeft, GameFont.Small,
                    SourceColor(row));
                TipCell(sourceTextRect, SourceText(row));
                if (showCraft)
                {
                    if (Widgets.ButtonText(craftButton, "Craft"))
                    {
                        UpgradeCrafting.TryAddBill(row.Def, row.Stuff, snapshot.Map, out _);
                    }
                    TooltipHandler.TipRegion(craftButton,
                        (string.IsNullOrEmpty(row.CostTooltip) ? string.Empty : row.CostTooltip + "\n") +
                        "Add a 1x " + (row.Stuff == null ? string.Empty : row.Stuff.label + " ") +
                        row.Def.label + " bill at " + row.BenchLabel +
                        ". This does not equip the weapon.");
                }

                cursor += RowHeight;

                if (IsExpandedUpgrade(row))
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

        private static void DrawUpgradeCost(Rect cell, UpgradeRow row, Map map)
        {
            if (row.Section == UpgradeSection.Owned)
            {
                DrawCell(cell, "-", TextAnchor.MiddleRight, GameFont.Tiny,
                    ArmoryStyle.ColumnHeader);
                TipCell(cell, "Owned copy; no crafting cost applies.");
                return;
            }

            if (row.Costs.Count == 0)
            {
                DrawCell(cell, "-", TextAnchor.MiddleRight, GameFont.Tiny,
                    ArmoryStyle.ColumnHeader);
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
                    enough ? new Color(0.78f, 0.82f, 0.72f) : ArmoryStyle.Warn);
                x += amountWidth + 6f;
                shown++;
            }

            if (shown < row.Costs.Count)
            {
                DrawCell(new Rect(x, cell.y, Mathf.Max(20f, right - x), cell.height),
                    "+" + (row.Costs.Count - shown), TextAnchor.MiddleLeft, GameFont.Tiny,
                    ArmoryStyle.Muted);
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

        private void BuildUpgradeView(ArmorySnapshot snapshot)
        {
            demandView.Clear();
            for (int i = 0; i < snapshot.Upgrades.Count; i++)
            {
                UpgradeRow row = snapshot.Upgrades[i];
                if (row.Section == UpgradeSection.Owned)
                {
                    if (showOwnedUpgrades)
                    {
                        demandView.Add(row);
                    }
                    continue;
                }
                if (!UpgradeMatchesRole(row, demandRoleFilter))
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
                    int byRole = UpgradeRoleScore(b, demandRoleFilter)
                        .CompareTo(UpgradeRoleScore(a, demandRoleFilter));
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

        private static bool UpgradeMatchesRole(UpgradeRow row, RoleFilter filter)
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

        private static float UpgradeRoleScore(UpgradeRow row, RoleFilter filter)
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

        private bool IsExpandedUpgrade(UpgradeRow row)
        {
            return row != null && expandedUpgradeDef == row.Def &&
                   expandedUpgradeStuff == row.Stuff;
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

        private static void DrawUpgradeHeader(Rect rect, UpgradeColumns columns)
        {
            Color color = ArmoryStyle.Muted;
            DrawCell(new Rect(rect.x + columns.WeaponX + UpgradeColumns.BestMarkerWidth, rect.y,
                    columns.WeaponWidth - UpgradeColumns.BestMarkerWidth, rect.height),
                "Weapon", TextAnchor.MiddleLeft, GameFont.Tiny, color);
            Rect valueRect = new Rect(rect.x + columns.ValueX, rect.y, UpgradeColumns.ValueWidth,
                rect.height);
            DrawCell(valueRect, "Value", TextAnchor.MiddleRight, GameFont.Tiny, color);
            TooltipHandler.TipRegion(valueRect,
                "Base market value in silver per copy, before negotiator skill and buy/sell multipliers. Craft, Research and Buy rows assume normal quality; Owned rows use the actual best copy.");
            Rect powerRect = new Rect(rect.x + columns.PowerX, rect.y, UpgradeColumns.PowerWidth,
                rect.height);
            DrawCell(powerRect, "Power", TextAnchor.MiddleRight, GameFont.Tiny, color);
            TooltipHandler.TipRegion(powerRect,
                "Base strength before range and colonist fit. Craft, Research and Buy rows assume normal quality; Owned rows use the actual best copy. Score is the range-aware value used for sorting.");
            Rect rangeRect = new Rect(rect.x + columns.RangeX, rect.y, UpgradeColumns.RangeWidth,
                rect.height);
            DrawCell(rangeRect, "Range", TextAnchor.MiddleRight, GameFont.Tiny, color);
            TooltipHandler.TipRegion(rangeRect, "Maximum firing range in tiles.");
            Rect costRect = new Rect(rect.x + columns.CostX, rect.y, UpgradeColumns.CostWidth,
                rect.height);
            DrawCell(costRect, "Cost", TextAnchor.MiddleLeft, GameFont.Tiny, color);
            TooltipHandler.TipRegion(costRect,
                "Per-copy ingredients as icons with x counts. An orange count means stock cannot cover all needed copies; you can still queue the bill. Hover for the full ingredient list, current stock and total for the needed copies.");
            Rect scoreRect = new Rect(rect.x + columns.ScoreX, rect.y, UpgradeColumns.ScoreWidth,
                rect.height);
            DrawCell(scoreRect, "Score", TextAnchor.MiddleRight, GameFont.Tiny, color);
            TooltipHandler.TipRegion(scoreRect,
                "Expected range-aware value for the colonists who want it: effective DPS at each colonist's preferred distance, multiplied by fit and variety. Rows are sorted by this inside each section.");
            Rect slotRect = new Rect(rect.x + columns.SlotX, rect.y, UpgradeColumns.SlotWidth,
                rect.height);
            DrawCell(slotRect, "Slot", TextAnchor.MiddleLeft, GameFont.Tiny, color);
            TooltipHandler.TipRegion(slotRect,
                "Where the weapon is wanted: Primary, Backup, Situational, or several. Hover a slot for counts; expand a row to see each colonist.");
            Rect wantRect = new Rect(rect.x + columns.WantedX, rect.y, UpgradeColumns.WantedWidth,
                rect.height);
            DrawCell(wantRect, "Wanted by", TextAnchor.MiddleRight, GameFont.Tiny, color);
            TooltipHandler.TipRegion(wantRect,
                "Number of colonists who would improve with this weapon. A colonist can appear in several rows; each row is an independent option.");
            Rect ownedRect = new Rect(rect.x + columns.OwnedX, rect.y, UpgradeColumns.OwnedWidth,
                rect.height);
            DrawCell(ownedRect, "Owned", TextAnchor.MiddleRight, GameFont.Tiny, color);
            TooltipHandler.TipRegion(ownedRect,
                "Total owned copies, including forbidden copies. Forbidden stock counts as owned but cannot be used until you unforbid it.");
            Rect needRect = new Rect(rect.x + columns.NeedX, rect.y, UpgradeColumns.NeedWidth,
                rect.height);
            DrawCell(needRect, "Needed", TextAnchor.MiddleRight, GameFont.Tiny, color);
            TooltipHandler.TipRegion(needRect,
                "Copies still missing after counting owned weapons that are not forbidden. Unforbid stock before crafting more.");
            Rect gainRect = new Rect(rect.x + columns.GainX, rect.y, UpgradeColumns.GainWidth,
                rect.height);
            DrawCell(gainRect, "Gain", TextAnchor.MiddleRight, GameFont.Tiny, color);
            TooltipHandler.TipRegion(gainRect,
                "Improvement over the current weapon. 'new slot' means the colonist has no weapon in that slot yet; 'switch type' means they hold the other primary type. The row value is the average; expand the row to see each colonist.");
            Rect sourceRect = new Rect(rect.x + columns.SourceX, rect.y,
                UpgradeColumns.SourceWidth, rect.height);
            DrawCell(sourceRect, "Source", TextAnchor.MiddleLeft, GameFont.Tiny, color);
            TooltipHandler.TipRegion(sourceRect,
                "Craft: the best built bench, or the best unlocked bench if none is built yet. Research: the named project unlocks it. Buy: a trader is the only source. Owned: an existing copy shown by Show owned. Craft rows with a built bench also show a Craft button that creates one 1x bill for that row's material.");
        }

        private static string UpgradeSectionTitle(UpgradeSection section)
        {
            switch (section)
            {
                case UpgradeSection.Research:
                    return "Research";
                case UpgradeSection.Buy:
                    return "Buy";
                case UpgradeSection.Owned:
                    return "Owned";
                default:
                    return "Craft";
            }
        }

        private static string OwnedText(UpgradeRow row)
        {
            return row.Owned.ToString();
        }

        private static string SlotText(UpgradeRow row)
        {
            if (row.Section == UpgradeSection.Owned || row.Wanted <= 0)
            {
                return "-";
            }
            int kinds = (row.WantedHand > 0 ? 1 : 0) + (row.WantedSidearmOne > 0 ? 1 : 0) +
                        (row.WantedSidearmTwo > 0 ? 1 : 0);
            if (kinds > 1)
            {
                return "Both";
            }
            if (row.WantedHand > 0)
            {
                return "Primary";
            }
            return row.WantedSidearmOne > 0 ? "Backup" : "Situational";
        }

        private static Color SlotColor(UpgradeRow row)
        {
            if (row.Section == UpgradeSection.Owned || row.Wanted <= 0)
            {
                return ArmoryStyle.ColumnHeader;
            }
            int kinds = (row.WantedHand > 0 ? 1 : 0) + (row.WantedSidearmOne > 0 ? 1 : 0) +
                        (row.WantedSidearmTwo > 0 ? 1 : 0);
            if (kinds > 1)
            {
                return ArmoryStyle.Ok;
            }
            return row.WantedHand > 0 ? ArmoryStyle.Ok : ArmoryStyle.Ok;
        }

        private static string SlotTooltip(UpgradeRow row)
        {
            if (row.Section == UpgradeSection.Owned || row.Wanted <= 0)
            {
                return "Owned copy shown for comparison; no colonist has this variant as a needed upgrade.";
            }
            int kinds = (row.WantedHand > 0 ? 1 : 0) + (row.WantedSidearmOne > 0 ? 1 : 0) +
                        (row.WantedSidearmTwo > 0 ? 1 : 0);
            if (kinds > 1)
            {
                return string.Format(
                    "Wanted for {0} primary, {1} backup and {2} situational slot(s).",
                    row.WantedHand, row.WantedSidearmOne, row.WantedSidearmTwo);
            }
            if (row.WantedHand > 0)
            {
                return "Wanted as a primary weapon.";
            }
            return row.WantedSidearmOne > 0
                ? "Wanted as a backup (the opposite-type sidearm)."
                : "Wanted as a situational sidearm (fills a range gap).";
        }

        private static string GainText(UpgradeRow row, RoleFilter filter)
        {
            if (row.Section == UpgradeSection.Owned)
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
                    UpgradeWant want = row.Wants[i];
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

        private static string SourceText(UpgradeRow row)
        {
            switch (row.Section)
            {
                case UpgradeSection.Research:
                    string research = row.MissingResearch ?? "locked";
                    if (row.Owned > 0 && row.Need > 0)
                    {
                        // Some copies already exist; research only unlocks additional ones.
                        research = "more: " + research;
                    }
                    return row.Buyable ? research + " · buy" : research;
                case UpgradeSection.Buy:
                    return "buy";
                case UpgradeSection.Owned:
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

        private static Color SourceColor(UpgradeRow row)
        {
            switch (row.Section)
            {
                case UpgradeSection.Research:
                    return new Color(0.95f, 0.78f, 0.5f);
                case UpgradeSection.Buy:
                    return new Color(0.85f, 0.8f, 0.65f);
                case UpgradeSection.Owned:
                    return new Color(0.72f, 0.82f, 0.72f);
                default:
                    return row.MaterialsAvailable
                        ? new Color(0.7f, 0.85f, 0.95f)
                        : ArmoryStyle.Warn;
            }
        }

        private static void DrawWantLine(UpgradeWant want, float cursor, UpgradeColumns columns)
        {
            const float nameWidth = 96f;
            float nameX = columns.WeaponX + UpgradeColumns.BestMarkerWidth + 8f;
            DrawCell(new Rect(nameX, cursor, nameWidth, 20f), want.Colonist,
                TextAnchor.MiddleLeft, GameFont.Small, new Color(0.78f, 0.78f, 0.78f));
            TooltipHandler.TipRegion(new Rect(nameX, cursor, nameWidth, 20f),
                want.Role == "Melee"
                    ? string.Format("{0} - Melee primary", want.Colonist)
                    : string.Format("{0} - {1}, prefers ~{2} tiles", want.Colonist,
                        want.Role ?? "role not set", want.PreferredRange));

            float currentX = nameX + nameWidth;
            float currentWidth = Mathf.Max(40f, columns.WeaponWidth - (currentX - columns.WeaponX));
            DrawCell(new Rect(currentX, cursor, currentWidth, 20f),
                "now " + want.CurrentLabel, TextAnchor.MiddleLeft, GameFont.Small,
                ArmoryStyle.ColumnHeader);

            DrawCell(new Rect(columns.ScoreX, cursor, UpgradeColumns.ScoreWidth, 20f),
                want.Score.ToString("0"), TextAnchor.MiddleRight, GameFont.Small,
                new Color(0.82f, 0.8f, 0.68f));
            string slot = want.Slot == WeaponSlot.Hand
                ? "Primary"
                : want.Slot == WeaponSlot.Sidearm1 ? "Backup" : "Situational";
            DrawCell(new Rect(columns.SlotX, cursor, UpgradeColumns.SlotWidth, 20f),
                slot, TextAnchor.MiddleLeft, GameFont.Small,
                want.Slot == WeaponSlot.Hand ? ArmoryStyle.Ok : ArmoryStyle.Ok);
            DrawCell(new Rect(columns.GainX, cursor, UpgradeColumns.GainWidth, 20f),
                want.TypeSwitch ? "switch" : want.IsNew ? "new slot" : FormatPct(want.Gain),
                TextAnchor.MiddleRight, GameFont.Small,
                new Color(0.68f, 0.82f, 0.68f));
        }
    }
}
