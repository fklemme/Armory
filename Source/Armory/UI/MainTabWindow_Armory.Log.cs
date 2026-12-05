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
        private void DrawDecisions(Rect area, ArmorySnapshot snapshot)
        {
            Widgets.DrawBoxSolid(area, ArmoryStyle.Panel);
            Rect inner = area.ContractedBy(8f);

            string status;
            Color statusColor;
            ArmorySettings settings = ArmoryMod.Settings;
            if (ArmoryMod.AutomationActive)
            {
                status = settings != null && !settings.diagnosticLogging
                    ? "Automatic equipping is ON. Persistent logging is OFF (Settings > Armory)."
                    : "Automatic equipping is ON. Decisions are written to ArmoryLogs.";
                statusColor = ArmoryStyle.Ok;
            }
            else if (settings != null && settings.autoEquipEnabled)
            {
                status = "Automatic equipping is paused while another weapon manager is loaded.";
                statusColor = ArmoryStyle.Warn;
            }
            else
            {
                status = "Automatic equipping is OFF. Enable it in Settings > Armory.";
                statusColor = ArmoryStyle.Warn;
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
                GUI.color = ArmoryStyle.Muted;
                Widgets.Label(new Rect(inner.x, inner.y + 36f, inner.width, 24f),
                    "No automatic decisions yet. Primary and sidearm equips, drops and skips appear here with the reason.");
                GUI.color = Color.white;
                return;
            }

            float headerY = inner.y + 32f;
            Rect scrollRect = new Rect(inner.x, headerY + HeaderHeight, inner.width,
                Mathf.Max(40f, inner.yMax - (headerY + HeaderHeight)));
            float rowWidth = scrollRect.width - 20f;

            // Column layout: Ago | Colonist | Action | Weapon | Reason. The action comes
            // before the weapon so "Equip primary" / "Equip sidearm" reads as a sentence with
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
            Color headerColor = ArmoryStyle.Muted;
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
                    return "Equip primary weapon";
                // Sidearm pickups are recorded when the job is queued, not completed.
                case DecisionKind.EquipSidearmOne:
                    return "Queue backup";
                case DecisionKind.EquipSidearmTwo:
                    return "Queue situational";
                case DecisionKind.SkipUpgrade:
                    return "Skip upgrade";
                case DecisionKind.DropForUpgrade:
                    return "Drop sidearm";
                case DecisionKind.DropExtraSidearm:
                    return "Drop extra sidearm";
                case DecisionKind.ForgetSidearmMemory:
                    return "Forget SS sidearm";
                case DecisionKind.RememberSidearm:
                    return "Remember SS sidearm";
                case DecisionKind.DropFailed:
                    return "Drop failed";
                case DecisionKind.RestoreSidearm:
                    return "Queue sidearm restore";
                case DecisionKind.AlignSimpleSidearms:
                    return "Align SS primary";
                case DecisionKind.ManualPause:
                    return "Manual change: pause";
                case DecisionKind.ReclaimDropped:
                    return "Reclaim dropped weapon";
                default:
                    return kind.ToString();
            }
        }

        private static Color DecisionColor(DecisionKind kind)
        {
            switch (kind)
            {
                case DecisionKind.EquipHand:
                    return ArmoryStyle.Ok;
                case DecisionKind.EquipSidearmOne:
                case DecisionKind.EquipSidearmTwo:
                case DecisionKind.AlignSimpleSidearms:
                case DecisionKind.RememberSidearm:
                case DecisionKind.ReclaimDropped:
                    return new Color(0.72f, 0.84f, 0.95f);
                case DecisionKind.DropForUpgrade:
                case DecisionKind.DropExtraSidearm:
                case DecisionKind.ForgetSidearmMemory:
                    return new Color(0.7f, 0.8f, 0.9f);
                default:
                    return ArmoryStyle.Warn;
            }
        }
    }
}
