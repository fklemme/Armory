using System;
using System.Collections.Generic;
using Armory.Compatibility;
using RimWorld;
using UnityEngine;
using Verse;

namespace Armory
{
    /// <summary>
    /// Colonists tab, candidate table of the selected slot (Hand, Sidearm 1 or Sidearm 2),
    /// with the factor ledger of the selected row.
    /// </summary>
    public partial class MainTabWindow_Armory
    {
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
            float worstSidearmOne;
            bool hasReplacementSidearmOne = pawn.TryGetSidearmOneReplacement(out worstSidearmOne, out _);
            float sidearmOneMinimum = Mathf.Max(worstSidearmOne, 0.01f) * (1f + threshold);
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
                bool upgrade = manage && hasReplacementSidearmOne && replaceWorse &&
                               !candidate.AlreadyCarried && candidate.SlotScore > sidearmOneMinimum &&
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
            if (pawn.BestCarriedSidearmOne == null)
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
                               Eligibility.IsDroppableSidearm(pawn.BestCarriedSidearmTwo) && replaceWorse && useful &&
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
    }
}
