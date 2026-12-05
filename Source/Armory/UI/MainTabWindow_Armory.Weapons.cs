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
        private static void WeaponColumns(Rect row, out Rect label, out Rect dps, out Rect dpsa,
            out Rect ap, out Rect accC, out Rect accS, out Rect accM, out Rect accL,
            out Rect range, out Rect value, out Rect best, out Rect status)
        {
            const float gap = 5f;
            float width = row.width;
            float x = row.x;
            // The four accuracy columns only fit a wide table; a narrow one gives their
            // space to the weapon name and shows accuracy in the DPSA tooltip instead.
            bool accuracy = ShowAccuracyColumns(width);
            float accuracyShare = accuracy ? 0.052f : 0f;
            float labelShare = accuracy ? 0.19f : 0.19f + 4f * 0.052f;
            label = new Rect(x, row.y, width * labelShare - gap, row.height);
            x += width * labelShare;
            value = new Rect(x, row.y, width * 0.085f - gap, row.height);
            x += width * 0.085f;
            dps = new Rect(x, row.y, width * 0.065f - gap, row.height);
            x += width * 0.065f;
            dpsa = new Rect(x, row.y, width * 0.065f - gap, row.height);
            x += width * 0.065f;
            ap = new Rect(x, row.y, width * 0.05f - gap, row.height);
            x += width * 0.05f;
            accC = new Rect(x, row.y, Mathf.Max(0f, width * accuracyShare - gap), row.height);
            x += width * accuracyShare;
            accS = new Rect(x, row.y, Mathf.Max(0f, width * accuracyShare - gap), row.height);
            x += width * accuracyShare;
            accM = new Rect(x, row.y, Mathf.Max(0f, width * accuracyShare - gap), row.height);
            x += width * accuracyShare;
            accL = new Rect(x, row.y, Mathf.Max(0f, width * accuracyShare - gap), row.height);
            x += width * accuracyShare;
            range = new Rect(x, row.y, width * 0.05f - gap, row.height);
            x += width * 0.05f;
            best = new Rect(x, row.y, width * 0.11f - gap, row.height);
            x += width * 0.11f;
            status = new Rect(x, row.y, width - (x - row.x), row.height);
        }

        private static bool ShowAccuracyColumns(float tableWidth)
        {
            return tableWidth >= 1050f;
        }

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

            Widgets.DrawBoxSolid(listRect, ArmoryStyle.Panel);
            Widgets.DrawBoxSolid(detailRect, ArmoryStyle.Panel);

            Rect inner = listRect.ContractedBy(6f);
            DrawCell(new Rect(inner.x, inner.y, inner.width, 18f),
                "Loose weapons only. Double-click a row to jump to it. DPSA is generic; Best use is colonist-fit.",
                TextAnchor.MiddleLeft, GameFont.Tiny, ArmoryStyle.Muted);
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
                    Widgets.DrawBoxSolid(rowRect, ArmoryStyle.Selected);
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
            if (row.BestSidearmOneScore > best)
            {
                best = row.BestSidearmOneScore;
            }
            if (row.BestAnyHandScore > best)
            {
                best = row.BestAnyHandScore;
            }
            if (row.BestAnySidearmOneScore > best)
            {
                best = row.BestAnySidearmOneScore;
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
            TipCell(dpsa, "Generic DPSA: raw DPS x average accuracy over Close/Short/Medium/Long, counting unreachable bands as zero. Catalog comparison only; Armory's colonist score uses the pawn's real range and skill." +
                (stats.IsRanged
                    ? string.Format("\n\nAccuracy close {0}, short {1}, medium {2}, long {3}.",
                        AccuracyValue(stats, 0), AccuracyValue(stats, 1), AccuracyValue(stats, 2),
                        AccuracyValue(stats, 3))
                    : string.Empty));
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
                else if (row.BestSidearmOnePawn != null)
                {
                    hasBest = true;
                    bestPawn = row.BestSidearmOnePawn;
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
                else if (row.BestAnySidearmOnePawn != null)
                {
                    hasBest = true;
                    bestPawn = row.BestAnySidearmOnePawn;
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
                GameFont.Small, hasBest ? Color.white : ArmoryStyle.ColumnHeader);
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
                statusColor = ArmoryStyle.ColumnHeader;
            }
            else
            {
                string slotLabel = bestSlot == WeaponSlot.Sidearm2
                    ? "Situational"
                    : bestSlot == WeaponSlot.Sidearm1 ? "Backup" : "Primary";
                statusText = bestReady ? slotLabel : slotLabel + " (blocked)";
                statusColor = bestReady
                    ? (bestSlot == WeaponSlot.Hand ? ArmoryStyle.Ok : ArmoryStyle.Ok)
                    : ArmoryStyle.Warn;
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
                return ArmoryStyle.Ok;
            }
            if (row.BestSidearmOnePawn != null || row.BestSidearmTwoPawn != null)
            {
                return ArmoryStyle.Ok;
            }
            if (row.BestAnyHandPawn != null || row.BestAnySidearmOnePawn != null ||
                row.BestAnySidearmTwoPawn != null)
            {
                return ArmoryStyle.Warn;
            }
            return ArmoryStyle.ColumnHeader;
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

                SidearmCandidate sidearm = FindSidearmCandidate(pawn, row.Weapon);
                if (sidearm != null && !sidearm.AlreadyCarried)
                {
                    bool readyNow = sidearm.Ready && IsSidearmReady(pawn, sidearm);
                    ConsiderRoleCandidate(pawn, sidearm.SlotScore, readyNow,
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
                return "Best use is the primary slot. This is the strongest ready primary choice for at least one colonist.";
            }
            if (row.BestSidearmOnePawn != null)
            {
                return "Best use is the backup. Primary use is blocked or not needed, but it is ready as an opposite-type sidearm.";
            }
            if (row.BestSidearmTwoPawn != null)
            {
                return "Best use is the situational sidearm. It covers a range gap that the primary and backup leave open.";
            }
            if (row.BestAnyHandPawn != null)
            {
                return "Best as a primary weapon, but that colonist cannot equip it right now. Open the detail for the blocker.";
            }
            if (row.BestAnySidearmOnePawn != null)
            {
                return "Best as backup, but that colonist cannot carry it right now. Open the detail for the blocker.";
            }
            if (row.BestAnySidearmTwoPawn != null)
            {
                return "Best as situational sidearm, but that colonist cannot carry it right now. Open the detail for the blocker.";
            }
            return "No colonist can use this weapon: it is not a fit, or every candidate is permanently blocked.";
        }

        private void DrawWeaponListHeader(Rect rect)
        {
            WeaponColumns(rect, out Rect label, out Rect dps, out Rect dpsa, out Rect ap,
                out Rect accC, out Rect accS, out Rect accM, out Rect accL, out Rect range,
                out Rect value, out Rect best, out Rect status);
            Color color = ArmoryStyle.Muted;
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
            TipCell(status, "Where this loose weapon is the best choice: primary, backup, situational, or blocked in that slot.");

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
            Color headerColor = ArmoryStyle.Dim;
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
                    ? "Situational"
                    : best.Slot == WeaponSlot.Sidearm1 ? "Backup" : "Primary";
                string status = best.Ready ? slot : slot + " (blocked)";
                Color statusColor = best.Ready
                    ? (best.Slot == WeaponSlot.Hand ? ArmoryStyle.Ok : ArmoryStyle.Ok)
                    : ArmoryStyle.Warn;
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
                    string.Format("Best primary fit: {0}  ({1})", row.BestHandPawn.Pawn.LabelShort,
                        handDelta),
                    ArmoryStyle.Ok);
            }
            else if (row.BestAnyHandPawn != null)
            {
                handBlocked = true;
                string primaryReason = ReasonFor(row.BestAnyHandPawn, row.Weapon);
                DrawColoredLine(new Rect(rect.x, y, rect.width, 22f),
                    string.Format("Best primary fit: {0}, but blocked",
                        row.BestAnyHandPawn.Pawn.LabelShort),
                    ArmoryStyle.Warn);
                y += 21f;
                DrawReasonLine(rect, ref y, primaryReason);
                if (IsSSRoleBlock(primaryReason))
                {
                    y += 2f;
                    bool previousWrap = Text.WordWrap;
                    Text.WordWrap = true;
                    Text.Anchor = TextAnchor.UpperLeft;
                    GUI.color = ArmoryStyle.Warn;
                    Widgets.Label(new Rect(rect.x, y, rect.width, 48f),
                        "This colonist's Simple Sidearms primary type is the other type. Change it in the Simple Sidearms gizmo, or turn off Respect Simple Sidearms in Armory settings.");
                    GUI.color = Color.white;
                    Text.WordWrap = previousWrap;
                    y += 44f;
                }
            }
            else
            {
                DrawColoredLine(new Rect(rect.x, y, rect.width, 22f),
                    "No colonist can use it in the primary slot.", ArmoryStyle.Bad);
            }
            y += handBlocked ? 8f : 24f;

            if (row.BestSidearmOnePawn != null)
            {
                DrawColoredLine(new Rect(rect.x, y, rect.width, 22f),
                    string.Format("Best as backup for {0} (primary use is blocked or not needed).",
                        row.BestSidearmOnePawn.Pawn.LabelShort),
                    ArmoryStyle.Action);
                y += 22f;
            }
            else if (row.BestAnySidearmOnePawn != null)
            {
                DrawColoredLine(new Rect(rect.x, y, rect.width, 22f),
                    string.Format("Best backup fit: {0}, but blocked",
                        row.BestAnySidearmOnePawn.Pawn.LabelShort),
                    ArmoryStyle.Warn);
                y += 21f;
                DrawReasonLine(rect, ref y,
                    SidearmReasonFor(row.BestAnySidearmOnePawn, row.Weapon));
            }

            if (row.BestSidearmTwoPawn != null)
            {
                SidearmCandidate candidate = FindSidearmTwoCandidate(
                    row.BestSidearmTwoPawn, row.Weapon);
                string coverage = candidate != null && candidate.ComplementBand.HasValue
                    ? "  (" + candidate.ComplementText + ")"
                    : string.Empty;
                DrawColoredLine(new Rect(rect.x, y, rect.width, 22f),
                    string.Format("Best as situational sidearm for {0}{1}.",
                        row.BestSidearmTwoPawn.Pawn.LabelShort, coverage),
                    ArmoryStyle.Action);
                y += 22f;
            }
            else if (row.BestAnySidearmTwoPawn != null)
            {
                DrawColoredLine(new Rect(rect.x, y, rect.width, 22f),
                    string.Format("Best situational fit: {0}, but blocked",
                        row.BestAnySidearmTwoPawn.Pawn.LabelShort),
                    ArmoryStyle.Warn);
                y += 21f;
                DrawReasonLine(rect, ref y,
                    SidearmReasonFor(row.BestAnySidearmTwoPawn, row.Weapon));
            }
            y += 2f;

            y = DrawRoleComparison(rect, snapshot, row, y);

            ArmoryStyle.HLine(rect.x, y, rect.width);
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
            Color columnColor = ArmoryStyle.ColumnHeader;
            DrawCell(new Rect(4f, cursor, nameWidth, 18f), "Colonist", TextAnchor.MiddleLeft,
                GameFont.Tiny, columnColor);
            DrawCell(new Rect(scoreX, cursor, 52f, 18f), "Score", TextAnchor.MiddleRight,
                GameFont.Tiny, columnColor);
            DrawCell(new Rect(statusX, cursor, statusWidth, 18f), "Status", TextAnchor.MiddleLeft,
                GameFont.Tiny, columnColor);
            cursor += 18f;

            string previousStatus = null;
            for (int i = 0; i < pawnScratch.Count; i++)
            {
                PawnAnalysis pawn = pawnScratch[i];
                Candidate handCandidate = FindCandidate(pawn, row.Weapon);
                SidearmCandidate sidearmOneCandidate = FindSidearmCandidate(pawn, row.Weapon);
                SidearmCandidate sidearmTwoCandidate =
                    FindSidearmTwoCandidate(pawn, row.Weapon);
                if (handCandidate == null && sidearmOneCandidate == null &&
                    sidearmTwoCandidate == null)
                {
                    continue;
                }

                bool available = pawn.Available;
                bool holdsIt = pawn.Current == row.Weapon.Thing;
                float score = handCandidate != null
                    ? handCandidate.Score
                    : sidearmOneCandidate != null
                        ? sidearmOneCandidate.SlotScore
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
                    color = ArmoryStyle.Dim;
                }
                else if (holdsIt)
                {
                    status = "Equipped as primary";
                    color = new Color(0.75f, 0.8f, 0.9f);
                }
                else if (handCandidate != null)
                {
                    string reason;
                    bool ready = IsHandReady(pawn, handCandidate, out reason);
                    status = ready ? "Can equip as primary" : reason;
                    color = ready ? ArmoryStyle.Ok : ArmoryStyle.Bad;
                }
                else if (sidearmOneCandidate != null && sidearmOneCandidate.AlreadyCarried)
                {
                    status = "Already carried; duplicate not added";
                    color = ArmoryStyle.Warn;
                }
                else if (sidearmOneCandidate != null)
                {
                    bool ready = IsSidearmReady(pawn, sidearmOneCandidate);
                    string reason = SidearmReason(pawn, sidearmOneCandidate);
                    status = ready ? "Can carry as backup" : reason;
                    color = ready ? ArmoryStyle.Ok : ArmoryStyle.Bad;
                }
                else
                {
                    bool ready = IsSidearmReady(pawn, sidearmTwoCandidate);
                    string reason = SidearmReason(pawn, sidearmTwoCandidate);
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
                        color = ArmoryStyle.Muted;
                    }
                    else
                    {
                        status = ready ? "Can carry as situational" + complement : reason;
                        color = ready ? ArmoryStyle.Ok : ArmoryStyle.Bad;
                    }
                }
                Rect statusRect = new Rect(statusX, cursor, statusWidth, 22f);
                // Many colonists often share one reason; repeat it only when it changes.
                bool repeated = status == previousStatus;
                DrawCell(statusRect, repeated ? "same as above" : status, TextAnchor.MiddleLeft,
                    GameFont.Small, repeated ? ArmoryStyle.Dim : color);
                TipCell(statusRect, status);
                previousStatus = status;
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
            SidearmCandidate sidearm = FindSidearmCandidate(pawn, weapon);
            if (sidearm != null)
            {
                return sidearm.SlotScore;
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
    }
}
