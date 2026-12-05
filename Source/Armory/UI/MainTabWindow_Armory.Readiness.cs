using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Verse;

namespace Armory
{
    /// <summary>
    /// The Readiness tab: one card per colonist with a thick Primary bar and thin Backup
    /// and Situational bars, plus the squad's firepower by range and its roles.
    /// </summary>
    public partial class MainTabWindow_Armory
    {
        private const float CardMinWidth = 320f;
        private const float CardGap = 6f;
        private const float CardPad = 8f;
        private const float CardHeader = 22f;
        private const float SlotLabelWidth = 72f;
        private const float SlotPctWidth = 42f;
        private const float PrimaryLine = 18f;
        private const float SidearmLine = 14f;
        private const float WeaponLine = 16f;
        private const float WeakShare = 0.25f;

        private void DrawReadiness(Rect area, ArmorySnapshot snapshot)
        {
            Map map = Find.CurrentMap;
            ArmoryMapComponent component = map == null
                ? null
                : map.GetComponent<ArmoryMapComponent>();
            if (component != null)
            {
                component.EnsureReadiness(snapshot);
            }
            ReadinessReport report = snapshot.Readiness ??
                                     (component == null ? null : component.LastReadiness);

            Widgets.DrawBoxSolid(area, ArmoryStyle.Panel);
            Rect inner = area.ContractedBy(8f);
            if (report == null)
            {
                DrawCell(inner, "Calculating readiness...", TextAnchor.MiddleCenter,
                    GameFont.Small, ArmoryStyle.Muted);
                return;
            }

            float chartsWidth = Mathf.Clamp(inner.width * 0.36f, 360f, 620f);
            Rect left = new Rect(inner.x, inner.y, inner.width - chartsWidth - 10f, inner.height);
            Rect right = new Rect(left.xMax + 10f, inner.y, chartsWidth, inner.height);

            DrawReadinessLegend(new Rect(left.x, left.y, left.width, 20f));
            DrawReadinessCards(new Rect(left.x, left.y + 26f, left.width, left.height - 26f),
                report, snapshot);
            DrawSquadCharts(right, report);
        }

        // ---------------------------------------------------------------- Cards

        private void DrawReadinessCards(Rect rect, ReadinessReport report, ArmorySnapshot snapshot)
        {
            int columns = Mathf.Clamp(Mathf.FloorToInt((rect.width - 16f + CardGap) /
                                                       (CardMinWidth + CardGap)), 1, 3);
            float cardHeight = CardPad * 2f + CardHeader + PrimaryLine + WeaponLine +
                               (report.AnySidearms ? 2f * (SidearmLine + WeaponLine) : 0f);
            int rows = (report.Pawns.Count + columns - 1) / columns;
            float contentHeight = rows * (cardHeight + CardGap);
            bool scroll = contentHeight > rect.height;
            float width = rect.width - (scroll ? 16f : 0f);
            float cardWidth = (width - (columns - 1) * CardGap) / columns;

            Rect view = new Rect(0f, 0f, width, contentHeight);
            Widgets.BeginScrollView(rect, ref readinessScroll, view);
            for (int i = 0; i < report.Pawns.Count; i++)
            {
                int row = i / columns;
                int column = i % columns;
                Rect card = new Rect(column * (cardWidth + CardGap), row * (cardHeight + CardGap),
                    cardWidth, cardHeight);
                if (card.yMax < readinessScroll.y || card.y > readinessScroll.y + rect.height)
                {
                    continue;
                }
                DrawReadinessCard(card, report.Pawns[i], snapshot);
            }
            Widgets.EndScrollView();
        }

        private void DrawReadinessCard(Rect card, PawnReadiness entry, ArmorySnapshot snapshot)
        {
            Widgets.DrawBoxSolid(card, ArmoryStyle.Card);
            Rect inner = card.ContractedBy(CardPad);
            Pawn pawn = entry.Analysis == null ? null : entry.Analysis.Pawn;
            bool armed = entry.NotArmed == null;

            Rect header = new Rect(inner.x, inner.y, inner.width, CardHeader);
            float roleWidth = Mathf.Min(inner.width * 0.5f, 170f);
            DrawCell(new Rect(header.x, header.y, header.width - roleWidth, header.height),
                pawn == null ? "?" : pawn.LabelShort, TextAnchor.UpperLeft, GameFont.Small,
                armed ? ArmoryStyle.Body : ArmoryStyle.Dim);
            DrawCell(new Rect(header.xMax - roleWidth, header.y + 2f, roleWidth, header.height),
                armed ? entry.RoleText : string.Empty, TextAnchor.UpperRight, GameFont.Tiny,
                ArmoryStyle.Muted);
            if (Mouse.IsOver(header))
            {
                Widgets.DrawHighlight(header);
            }
            TooltipHandler.TipRegion(header, "Click to open this colonist in the Colonists tab.");
            if (Widgets.ButtonInvisible(header) && pawn != null)
            {
                OpenColonist(pawn, snapshot);
            }

            float y = header.yMax;
            if (!armed)
            {
                DrawCell(new Rect(inner.x, y, inner.width, WeaponLine), "Not armed: " +
                    entry.NotArmed.UncapitalizeFirst(), TextAnchor.MiddleLeft, GameFont.Tiny,
                    ArmoryStyle.Dim);
                return;
            }

            DrawSlotRow(inner.x, ref y, inner.width, "Primary", entry.Primary, true);
            if (entry.Backup.Shown)
            {
                DrawSlotRow(inner.x, ref y, inner.width, "Backup", entry.Backup, false);
            }
            if (entry.Situational.Shown)
            {
                DrawSlotRow(inner.x, ref y, inner.width, "Situational", entry.Situational, false);
            }
        }

        private void OpenColonist(Pawn pawn, ArmorySnapshot snapshot)
        {
            for (int i = 0; i < snapshot.Pawns.Count; i++)
            {
                if (snapshot.Pawns[i].Pawn == pawn)
                {
                    selectedPawn = i;
                    selectedCandidate = -1;
                    pawnDetailScroll = Vector2.zero;
                    pawnListScroll.y = Mathf.Max(0f, (i - 3) * PawnRowHeight);
                    view = ArmoryView.Colonists;
                    return;
                }
            }
        }

        private static void DrawSlotRow(float x, ref float y, float width, string label,
            SlotReadiness slot, bool primary)
        {
            float line = primary ? PrimaryLine : SidearmLine;
            Rect row = new Rect(x, y, width, line);
            DrawCell(new Rect(x, y, SlotLabelWidth, line), label, TextAnchor.MiddleLeft,
                GameFont.Tiny, ArmoryStyle.ColumnHeader);
            float barX = x + SlotLabelWidth;
            float barWidth = width - SlotLabelWidth - SlotPctWidth - 6f;

            if (slot.Note != null)
            {
                DrawCell(new Rect(barX, y, barWidth + SlotPctWidth, line), "- " + slot.Note,
                    TextAnchor.MiddleLeft, GameFont.Tiny, ArmoryStyle.Dim);
                y += line + WeaponLine;
                return;
            }

            float barHeight = primary ? 12f : 6f;
            Rect track = new Rect(barX, y + (line - barHeight) / 2f, barWidth, barHeight);
            DrawReadinessBar(track, slot);

            float ratio = slot.Ratio;
            string pct = ratio < 0f ? "-" : Mathf.RoundToInt(ratio * 100f) + "%";
            DrawCell(new Rect(row.xMax - SlotPctWidth, y, SlotPctWidth, line), pct,
                TextAnchor.MiddleRight, GameFont.Tiny,
                ratio > 1.005f ? ArmoryStyle.ReadyAbove : ArmoryStyle.Body);

            Rect weaponRect = new Rect(barX, y + line - 1f, width - SlotLabelWidth, WeaponLine);
            if (slot.Weapon == null && slot.Blocked != null)
            {
                DrawCell(weaponRect, slot.Blocked, TextAnchor.UpperLeft, GameFont.Tiny,
                    ArmoryStyle.Warn);
            }
            else
            {
                DrawCell(weaponRect, slot.Weapon == null ? "empty" : slot.Weapon.LabelCap,
                    TextAnchor.UpperLeft, GameFont.Tiny,
                    slot.Weapon == null ? ArmoryStyle.Dim : ArmoryStyle.Muted);
            }

            Rect hover = new Rect(x, y, width, line + WeaponLine);
            if (Mouse.IsOver(hover))
            {
                Widgets.DrawHighlight(hover);
            }
            TooltipHandler.TipRegion(hover, SlotTooltip(label, slot));
            y += line + WeaponLine;
        }

        /// <summary>
        /// The track spans the best weapon at all (research, missing materials). Solid: the current weapon.
        /// Hatched: what crafting could add now. Tick: the best craftable now (100%).
        /// Gold: the part of the current weapon above that.
        /// </summary>
        private static void DrawReadinessBar(Rect track, SlotReadiness slot)
        {
            Widgets.DrawBoxSolid(track, ArmoryStyle.Bar);
            float scale = Mathf.Max(slot.Ceiling, Mathf.Max(slot.Now, slot.Current));
            if (scale <= 0.01f)
            {
                return;
            }
            float current = Mathf.Clamp01(slot.Current / scale) * track.width;
            float now = Mathf.Clamp01(slot.Now / scale) * track.width;
            bool hasNow = slot.Now > 0.01f;

            float solid = hasNow ? Mathf.Min(current, now) : current;
            if (solid > 0f)
            {
                Widgets.DrawBoxSolid(new Rect(track.x, track.y, solid, track.height),
                    ArmoryStyle.ReadyFill);
            }
            if (hasNow && now > current + 0.5f)
            {
                DrawHatch(new Rect(track.x + current, track.y, now - current, track.height));
            }
            if (hasNow && current > now + 0.5f)
            {
                Widgets.DrawBoxSolid(new Rect(track.x + now, track.y, current - now, track.height),
                    ArmoryStyle.ReadyAbove);
            }
            if (hasNow)
            {
                ArmoryStyle.VLine(track.x + Mathf.Min(now, track.width - ArmoryStyle.Pixel),
                    track.y - 2f, track.height + 4f, Color.white);
            }
        }

        /// <summary>
        /// Hatching as thin vertical stripes. Drawn with boxes, because RimWorld's GUI
        /// does not repeat a tiled texture.
        /// </summary>
        private static void DrawHatch(Rect rect)
        {
            const float step = 4f;
            float stripe = Mathf.Max(ArmoryStyle.Pixel, 1.5f);
            for (float x = rect.x; x < rect.xMax; x += step)
            {
                Widgets.DrawBoxSolid(new Rect(x, rect.y, Mathf.Min(stripe, rect.xMax - x),
                    rect.height), ArmoryStyle.ReadyHatch);
            }
        }

        private static string SlotTooltip(string label, SlotReadiness slot)
        {
            StringBuilder text = new StringBuilder();
            text.Append(label).Append(": ");
            text.Append(slot.Weapon == null
                ? "nothing"
                : TextUtil.StripTags(slot.Weapon.LabelCap));
            if (slot.Weapon != null)
            {
                text.AppendFormat(" (score {0:0})", slot.Current);
            }
            if (slot.Blocked != null)
            {
                text.Append("\n").Append(slot.Blocked).Append('.');
            }

            text.Append("\n\nBest craftable now: ");
            if (slot.Now > 0.01f)
            {
                text.AppendFormat("{0} (score {1:0}). That is 100%; this colonist is at {2:0}%.",
                    slot.NowLabel, slot.Now, slot.Ratio * 100f);
            }
            else
            {
                text.Append("nothing for this slot with the current research and materials.");
            }

            if (slot.Ceiling > slot.Now + 0.01f)
            {
                bool research = slot.CeilingResearch != null;
                bool stuff = slot.CeilingMissingStuff != null;
                text.AppendFormat("\nBest {0}: {1} (score {2:0}), needs ",
                    research ? "after research" : "with other materials", slot.CeilingLabel,
                    slot.Ceiling);
                if (research)
                {
                    text.Append(slot.CeilingResearch);
                }
                if (research && stuff)
                {
                    text.Append(" and ");
                }
                if (stuff)
                {
                    text.Append(slot.CeilingMissingStuff).Append(", which is not in stock");
                }
                text.Append('.');
            }
            else if (slot.Now > 0.01f)
            {
                text.Append("\nNeither research nor other materials would improve on it.");
            }

            text.Append(label == "Situational"
                ? "\n\nThe situational score measures how well a ranged weapon closes the range gaps of the primary and backup, not the weapon alone."
                : "\n\nScores compare normal-quality weapons for this colonist; better quality or a unique weapon can go above 100%.");
            return text.ToString();
        }

        private static void DrawReadinessLegend(Rect rect)
        {
            float x = rect.x;
            float y = rect.y + (rect.height - 8f) / 2f;

            Widgets.DrawBoxSolid(new Rect(x, y, 16f, 8f), ArmoryStyle.ReadyFill);
            x = LegendText(x + 20f, rect, "current");
            Widgets.DrawBoxSolid(new Rect(x, y, 16f, 8f), ArmoryStyle.Bar);
            DrawHatch(new Rect(x, y, 16f, 8f));
            x = LegendText(x + 20f, rect, "craftable now");
            ArmoryStyle.VLine(x + 2f, y - 2f, 12f, Color.white);
            x = LegendText(x + 8f, rect, "best now = 100%");
            Widgets.DrawBoxSolid(new Rect(x, y, 16f, 8f), ArmoryStyle.ReadyAbove);
            x = LegendText(x + 20f, rect, "above 100%");
            Widgets.DrawBoxSolid(new Rect(x, y, 16f, 8f), ArmoryStyle.Bar);
            LegendText(x + 20f, rect, "after research or with other materials");

            TooltipHandler.TipRegion(rect,
                "Each bar spans the best normal-quality weapon this colonist could have after research or with materials that are not in stock. The solid part is the current weapon, the hatched part is what crafting could add now, and the white tick is the best weapon craftable now (100%). Gold means better than anything craftable, for example a legendary or unique weapon.");
        }

        private static float LegendText(float x, Rect rect, string text)
        {
            Text.Font = GameFont.Tiny;
            float width = Text.CalcSize(text).x + 2f;
            Text.Font = GameFont.Small;
            DrawCell(new Rect(x, rect.y, width, rect.height), text, TextAnchor.MiddleLeft,
                GameFont.Tiny, ArmoryStyle.Muted);
            return x + width + 14f;
        }

        // --------------------------------------------------------------- Charts

        private static void DrawSquadCharts(Rect rect, ReadinessReport report)
        {
            float y = rect.y;
            ArmoryStyle.SectionBar(new Rect(rect.x, y, rect.width, ArmoryStyle.BarHeight),
                "Firepower by range",
                "Expected ranged damage per second of the whole squad at each distance: every colonist's best carried ranged weapon for that distance, weighted by the weapon's and the colonist's hit chance. Hover a column for the biggest contributors.");
            y += ArmoryStyle.BarHeight + 6f;
            Rect chart = new Rect(rect.x, y, rect.width,
                Mathf.Clamp((rect.height - 140f) * 0.6f, 190f, 360f));
            DrawFirepowerChart(chart, report);
            y = chart.yMax + 4f;
            DrawCell(new Rect(rect.x, y, rect.width, 20f), WeakRangeText(report),
                TextAnchor.MiddleLeft, GameFont.Tiny, ArmoryStyle.Warn);
            y += 30f;

            int total = 0;
            for (int i = 0; i < report.RoleCounts.Length; i++)
            {
                total += report.RoleCounts[i];
            }
            ArmoryStyle.SectionBar(new Rect(rect.x, y, rect.width, ArmoryStyle.BarHeight),
                "Roles (" + total + " armed colonists)",
                "Each armed colonist's role: the ranged role from their preferred distance, or melee. Hover a segment for the names.");
            y += ArmoryStyle.BarHeight + 8f;
            DrawRoleBar(new Rect(rect.x, y, rect.width, 16f), report, total);
        }

        private static void DrawFirepowerChart(Rect rect, ReadinessReport report)
        {
            const float top = 16f;
            const float bottom = 16f;
            const float leftPad = 4f;
            int maxDistance = CombatScoring.MaxDistance;
            float columnWidth = (rect.width - leftPad) / (maxDistance + 1);
            Rect plot = new Rect(rect.x + leftPad, rect.y + top, rect.width - leftPad,
                rect.height - top - bottom);

            float peak = 0f;
            for (int d = CombatScoring.MinDistance; d <= maxDistance; d++)
            {
                peak = Mathf.Max(peak, report.SquadDps[d]);
            }

            // Role bands: dashed boundaries and labels above the plot.
            int[] bounds = { CombatScoring.MinDistance, 13, 23, 31, maxDistance + 1 };
            string[] bandLabels = { "CQB", "Assault", "Line", "Marksman" };
            for (int i = 0; i < bandLabels.Length; i++)
            {
                float bandX = plot.x + bounds[i] * columnWidth;
                float bandEnd = plot.x + bounds[i + 1] * columnWidth;
                DrawCell(new Rect(bandX, rect.y, bandEnd - bandX, top), bandLabels[i],
                    TextAnchor.UpperCenter, GameFont.Tiny, ArmoryStyle.ColumnHeader);
                if (i > 0)
                {
                    for (float dy = plot.y; dy < plot.yMax; dy += 6f)
                    {
                        ArmoryStyle.VLine(bandX - 1f, dy, Mathf.Min(3f, plot.yMax - dy),
                            ArmoryStyle.Rule);
                    }
                }
            }

            for (int d = CombatScoring.MinDistance; d <= maxDistance; d++)
            {
                float value = report.SquadDps[d];
                Rect column = new Rect(plot.x + d * columnWidth, plot.y,
                    Mathf.Max(1f, columnWidth - 2f), plot.height);
                if (peak > 0.001f && value > 0f)
                {
                    float height = value / peak * plot.height;
                    Widgets.DrawBoxSolid(new Rect(column.x, plot.yMax - height, column.width,
                            height),
                        value < peak * WeakShare ? ArmoryStyle.Warn : ArmoryStyle.ReadyFill);
                }
                if (Mouse.IsOver(column))
                {
                    Widgets.DrawHighlight(column);
                }
                TooltipHandler.TipRegion(column, FirepowerTooltip(report, d));
            }

            ArmoryStyle.HLine(plot.x, plot.yMax, plot.width, ArmoryStyle.Muted);
            for (int d = 0; d <= maxDistance - 8; d += 10)
            {
                float labelX = plot.x + d * columnWidth;
                DrawCell(new Rect(labelX - 2f, plot.yMax + 1f, 40f, bottom), d.ToString(),
                    TextAnchor.UpperLeft, GameFont.Tiny, ArmoryStyle.Muted);
            }
            DrawCell(new Rect(plot.xMax - 60f, plot.yMax + 1f, 60f, bottom),
                maxDistance + " tiles", TextAnchor.UpperRight, GameFont.Tiny, ArmoryStyle.Muted);

            if (peak <= 0.001f)
            {
                DrawCell(plot, "No ranged weapons carried.", TextAnchor.MiddleCenter,
                    GameFont.Small, ArmoryStyle.Dim);
            }
        }

        private static string FirepowerTooltip(ReadinessReport report, int distance)
        {
            StringBuilder text = new StringBuilder();
            text.AppendFormat("{0} tiles: {1:0.0} expected damage per second", distance,
                report.SquadDps[distance]);
            List<FirepowerProfile> contributors = new List<FirepowerProfile>();
            for (int i = 0; i < report.Firepower.Count; i++)
            {
                if (report.Firepower[i].Dps[distance] > 0.01f)
                {
                    contributors.Add(report.Firepower[i]);
                }
            }
            contributors.Sort((a, b) => b.Dps[distance].CompareTo(a.Dps[distance]));
            int shown = Mathf.Min(5, contributors.Count);
            for (int i = 0; i < shown; i++)
            {
                FirepowerProfile profile = contributors[i];
                ThingWithComps weapon = profile.Weapon[distance];
                text.AppendFormat("\n  {0}: {1:0.0} ({2})", profile.Name, profile.Dps[distance],
                    weapon == null ? "?" : TextUtil.StripTags(weapon.LabelCap));
            }
            if (contributors.Count > shown)
            {
                text.AppendFormat("\n  and {0} more", contributors.Count - shown);
            }
            if (contributors.Count == 0)
            {
                text.Append("\nNobody can shoot at this distance.");
            }
            return text.ToString();
        }

        /// <summary>"Weak at 3-7 and 35-45 tiles": runs of columns below a quarter of the peak.</summary>
        private static string WeakRangeText(ReadinessReport report)
        {
            float peak = 0f;
            for (int d = CombatScoring.MinDistance; d <= CombatScoring.MaxDistance; d++)
            {
                peak = Mathf.Max(peak, report.SquadDps[d]);
            }
            if (peak <= 0.001f)
            {
                return string.Empty;
            }

            List<string> runs = new List<string>();
            int start = -1;
            for (int d = CombatScoring.MinDistance; d <= CombatScoring.MaxDistance + 1; d++)
            {
                bool weak = d <= CombatScoring.MaxDistance && report.SquadDps[d] < peak * WeakShare;
                if (weak && start < 0)
                {
                    start = d;
                }
                else if (!weak && start >= 0)
                {
                    runs.Add(start == d - 1 ? start.ToString() : start + "-" + (d - 1));
                    start = -1;
                }
            }
            return runs.Count == 0
                ? string.Empty
                : "Weak at " + string.Join(" and ", runs.ToArray()) +
                  " tiles (under a quarter of the peak).";
        }

        private static void DrawRoleBar(Rect rect, ReadinessReport report, int total)
        {
            if (total <= 0)
            {
                DrawCell(rect, "No armed colonists.", TextAnchor.MiddleLeft, GameFont.Small,
                    ArmoryStyle.Dim);
                return;
            }
            Color[] colors =
            {
                new Color(0.54f, 0.61f, 0.71f), ArmoryStyle.ReadyFill,
                new Color(0.50f, 0.58f, 0.72f), new Color(0.77f, 0.82f, 0.90f),
                ArmoryStyle.ReadyMelee
            };
            float x = rect.x;
            for (int i = 0; i < report.RoleCounts.Length; i++)
            {
                int count = report.RoleCounts[i];
                if (count <= 0)
                {
                    continue;
                }
                float width = rect.width * count / total;
                Rect segment = new Rect(x, rect.y, Mathf.Max(1f, width - 1f), rect.height);
                Widgets.DrawBoxSolid(segment, colors[i]);
                TooltipHandler.TipRegion(segment, ReadinessReport.RoleLabels[i] + ": " +
                    string.Join(", ", report.RoleNames[i].ToArray()));
                x += width;
            }

            // Legend line below: a swatch, the role and its count, for every role present.
            float legendX = rect.x;
            float legendY = rect.yMax + 6f;
            for (int i = 0; i < report.RoleCounts.Length; i++)
            {
                int count = report.RoleCounts[i];
                if (count <= 0)
                {
                    continue;
                }
                string text = ReadinessReport.RoleLabels[i] + " " + count;
                Text.Font = GameFont.Tiny;
                float textWidth = Text.CalcSize(text).x + 2f;
                Text.Font = GameFont.Small;
                if (legendX + 14f + textWidth > rect.xMax)
                {
                    legendX = rect.x;
                    legendY += 18f;
                }
                Widgets.DrawBoxSolid(new Rect(legendX, legendY + 4f, 10f, 8f), colors[i]);
                Rect label = new Rect(legendX + 14f, legendY, textWidth, 16f);
                DrawCell(label, text, TextAnchor.MiddleLeft, GameFont.Tiny, ArmoryStyle.Muted);
                TooltipHandler.TipRegion(new Rect(legendX, legendY, textWidth + 14f, 16f),
                    ReadinessReport.RoleLabels[i] + ": " +
                    string.Join(", ", report.RoleNames[i].ToArray()));
                legendX += 14f + textWidth + 14f;
            }
        }
    }
}
