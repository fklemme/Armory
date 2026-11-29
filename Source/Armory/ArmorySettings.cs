using UnityEngine;
using Verse;

namespace Armory
{
    public class ArmorySettings : ModSettings
    {
        public float upgradeThreshold = 0.10f;
        public int maxCandidates;
        public int maxSidearmCandidates;
        public int scanIntervalTicks = 120;
        public bool showBlocked = true;
        public bool debugLogging;
        public bool diagnosticLogging = true;
        public float rangedWeight = 1f;
        public float meleeWeight = 1f;
        public int engagementOffset;
        public float varietyStrength = 0.5f;

        public bool autoEquipEnabled = true;
        public bool overrideCompetitor;
        public int plannerIntervalTicks = 250;
        public int swapCooldownTicks = 2500;
        public int minimumAge = 3;
        public bool respectManualEquip = true;
        public bool respectSimpleSidearms = true;
        public bool manageSidearms = true;
        public bool replaceWorseSidearms = true;
        public int manualCooldownTicks = 15000;
        public bool reclaimDroppedWeapons = true;

        /// <summary>
        /// Hand-list limit. Zero means automatic: 15 without Simple Sidearms, 5 with it.
        /// </summary>
        public int EffectiveMaxCandidates
        {
            get
            {
                if (maxCandidates > 0)
                {
                    return Mathf.Clamp(maxCandidates, 1, 50);
                }
                return ArmoryMod.SimpleSidearmsLoaded ? 5 : 15;
            }
        }

        /// <summary>Sidearm-list limit. Zero means the automatic default of 5.</summary>
        public int EffectiveMaxSidearmCandidates
        {
            get
            {
                return maxSidearmCandidates > 0
                    ? Mathf.Clamp(maxSidearmCandidates, 1, 50)
                    : 5;
            }
        }

        private Vector2 scrollPosition;
        private float contentHeight = 1200f;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref upgradeThreshold, "upgradeThreshold", 0.10f);
            Scribe_Values.Look(ref maxCandidates, "maxCandidates", 0);
            Scribe_Values.Look(ref maxSidearmCandidates, "maxSidearmCandidates", 0);
            Scribe_Values.Look(ref scanIntervalTicks, "scanIntervalTicks", 120);
            Scribe_Values.Look(ref showBlocked, "showBlocked", true);
            Scribe_Values.Look(ref debugLogging, "debugLogging", false);
            Scribe_Values.Look(ref diagnosticLogging, "diagnosticLogging", true);
            Scribe_Values.Look(ref rangedWeight, "rangedWeight", 1f);
            Scribe_Values.Look(ref meleeWeight, "meleeWeight", 1f);
            Scribe_Values.Look(ref engagementOffset, "engagementOffset", 0);
            Scribe_Values.Look(ref varietyStrength, "varietyStrength", 0.5f);

            Scribe_Values.Look(ref autoEquipEnabled, "autoEquipEnabled", true);
            Scribe_Values.Look(ref overrideCompetitor, "overrideCompetitor", false);
            Scribe_Values.Look(ref plannerIntervalTicks, "plannerIntervalTicks", 250);
            Scribe_Values.Look(ref swapCooldownTicks, "swapCooldownTicks", 2500);
            Scribe_Values.Look(ref minimumAge, "minimumAge", 3);
            Scribe_Values.Look(ref respectManualEquip, "respectManualEquip", true);
            Scribe_Values.Look(ref respectSimpleSidearms, "respectSimpleSidearms", true);
            Scribe_Values.Look(ref manageSidearms, "manageSidearms", true);
            Scribe_Values.Look(ref replaceWorseSidearms, "replaceWorseSidearms", true);
            Scribe_Values.Look(ref manualCooldownTicks, "manualCooldownTicks", 15000);
            Scribe_Values.Look(ref reclaimDroppedWeapons, "reclaimDroppedWeapons", true);
        }

        public void DoWindowContents(Rect inRect)
        {
            Rect viewRect = new Rect(0f, 0f, inRect.width - 18f, contentHeight);
            Widgets.BeginScrollView(inRect, ref scrollPosition, viewRect);

            Listing_Standard listing = new Listing_Standard();
            // Without this, Listing_Standard moves overflow controls into a second column
            // (off the right edge of the settings window) once the content grows past the
            // measured scroll height. Toggling a setting could therefore hide everything
            // below it.
            listing.maxOneColumn = true;
            listing.Begin(viewRect);

            listing.Label("Automation");
            listing.GapLine();
            listing.CheckboxLabeled("Enable automatic equipping", ref autoEquipEnabled);

            if (ArmoryMod.CompetitorLoaded)
            {
                listing.CheckboxLabeled("Run anyway while another weapon manager is loaded", ref overrideCompetitor);
                listing.Label("Two managers issuing equip jobs can fight over the same colonist. Enable only one unless you are testing.");
            }

            if (autoEquipEnabled)
            {
                listing.Label(string.Format("Check for upgrades every {0} ticks ({1:0.0}s)",
                    plannerIntervalTicks, plannerIntervalTicks / 60f));
                plannerIntervalTicks = Mathf.RoundToInt(listing.Slider(plannerIntervalTicks, 120f, 600f));

                listing.Label(string.Format("Wait after a weapon swap: {0} ticks ({1:0}s)",
                    swapCooldownTicks, swapCooldownTicks / 60f));
                swapCooldownTicks = Mathf.RoundToInt(listing.Slider(swapCooldownTicks, 600f, 10000f));

                listing.Label(string.Format("Minimum colonist age: {0}  (vanilla has no weapon age gate)", minimumAge));
                minimumAge = Mathf.RoundToInt(listing.Slider(minimumAge, 0f, 18f));

                listing.CheckboxLabeled("Respect manual weapon changes", ref respectManualEquip);
                if (respectManualEquip)
                {
                    listing.Label(string.Format("Pause after a manual weapon change: {0:0.#} in-game hours", manualCooldownTicks / 2500f));
                    manualCooldownTicks = Mathf.RoundToInt(listing.Slider(manualCooldownTicks, 2500f, 30000f));
                }

                listing.Label("Drafted colonists are never re-armed. A manual change means equipping a weapon from the map that Armory did not choose; Simple Sidearms switching between carried weapons is not a manual change.");

                listing.CheckboxLabeled("Reclaim weapons dropped when a colonist is downed", ref reclaimDroppedWeapons);
                listing.Label("A downed colonist drops their weapons and the game forbids them. When the colonist can act again (within one day and while the map is calm), Armory unforbids exactly those weapons so they can be picked up again. Armory never unforbids anything else.");
            }

            listing.GapLine();
            listing.Label("Simple Sidearms");
            listing.GapLine();
            if (ArmoryMod.SimpleSidearmsLoaded)
            {
                listing.CheckboxLabeled("Respect Simple Sidearms hand type and forced weapons",
                    ref respectSimpleSidearms);
                listing.Label(respectSimpleSidearms
                    ? "Armory follows the colonist's Simple Sidearms hand type and leaves forced weapons alone. It also makes its chosen hand weapon Simple Sidearms' default ranged or preferred melee weapon, so both mods agree on the hand."
                    : "Armory ignores Simple Sidearms' hand type and forced states. Expect the two mods to fight over the hand weapon.");
                listing.Label("Simple Sidearms' primary mode is per colonist. Changing the mod's default only affects newly generated colonists; use the Simple Sidearms gizmo on an existing colonist to switch that colonist to melee or by skill.");

                listing.CheckboxLabeled("Manage sidearms", ref manageSidearms);
                if (manageSidearms)
                {
                    listing.Label("Armory keeps one hand weapon, one opposite-type Sidearm 1, and an optional ranged Sidearm 2. Sidearm 2 is added only when it closes a real range gap and Simple Sidearms has room for it. Melee colonists can carry two ranged sidearms.");
                    listing.CheckboxLabeled("Upgrade sidearms when a better valid one is available",
                        ref replaceWorseSidearms);
                    listing.Label("Armory drops duplicate and extra sidearms automatically. It keeps one usable fallback until a legal replacement is ready. Upgrades replace Sidearm 1 or Sidearm 2 in their own slot; Armory never drops one slot to fill the other. When Simple Sidearms has no free slot, the old weapon is dropped right before the colonist walks to the new one, and only while the colonist is not sleeping or busy with something that cannot be interrupted. Dropped weapons stay on the ground.");

                }
            }
            else
            {
                listing.Label("Simple Sidearms is not loaded. Hand-type coexistence and sidearm management are inactive.");
            }

            listing.GapLine();
            listing.Label("Ranking");
            listing.GapLine();

            listing.Label(string.Format("Minimum upgrade gain: {0}%", Mathf.RoundToInt(upgradeThreshold * 100f)));
            upgradeThreshold = listing.Slider(upgradeThreshold, 0f, 0.5f);
            listing.Label("A weapon must be at least this much better before Armory recommends or equips it.");

            listing.Label(string.Format("Ranged score weight: x{0:0.00}", rangedWeight));
            rangedWeight = listing.Slider(rangedWeight, 0.5f, 2f);

            listing.Label(string.Format("Melee score weight: x{0:0.00}", meleeWeight));
            meleeWeight = listing.Slider(meleeWeight, 0.5f, 2f);
            listing.Label("Weights multiply the final score. 1.00 is neutral; raise one to favour that weapon class.");

            string bias = engagementOffset > 0 ? "+" + engagementOffset : engagementOffset.ToString();
            listing.Label(string.Format("Combat distance bias: {0} tiles", bias));
            engagementOffset = Mathf.RoundToInt(listing.Slider(engagementOffset, -5f, 5f));
            listing.Label("Negative prefers closer fights (killbox), positive prefers longer fights (open field). Default 0 is balanced.");

            listing.Label(string.Format("Squad variety: {0}%", Mathf.RoundToInt(varietyStrength * 100f)));
            varietyStrength = listing.Slider(varietyStrength, 0f, 1f);
            listing.Label("Adds a small per-colonist weapon preference and makes duplicate top choices less attractive. Set to 0% to disable both.");

            bool autoHandCandidates = maxCandidates <= 0;
            listing.CheckboxLabeled("Automatic hand candidate limit", ref autoHandCandidates);
            if (autoHandCandidates)
            {
                maxCandidates = 0;
                listing.Label(string.Format(
                    "Hand candidates shown per colonist: {0}  (15 without Simple Sidearms, 5 with it)",
                    EffectiveMaxCandidates));
            }
            else
            {
                if (maxCandidates < 1)
                {
                    maxCandidates = EffectiveMaxCandidates;
                }
                listing.Label(string.Format("Hand candidates shown per colonist: {0}", maxCandidates));
                maxCandidates = Mathf.RoundToInt(listing.Slider(maxCandidates, 1f, 50f));
            }

            bool autoSidearmCandidates = maxSidearmCandidates <= 0;
            listing.CheckboxLabeled("Automatic sidearm candidate limit", ref autoSidearmCandidates);
            if (autoSidearmCandidates)
            {
                maxSidearmCandidates = 0;
                listing.Label(string.Format(
                    "Sidearm candidates shown per colonist: {0}  (automatic; Simple Sidearms only)",
                    EffectiveMaxSidearmCandidates));
            }
            else
            {
                if (maxSidearmCandidates < 1)
                {
                    maxSidearmCandidates = EffectiveMaxSidearmCandidates;
                }
                listing.Label(string.Format(
                    "Sidearm candidates shown per colonist (Simple Sidearms only): {0}",
                    maxSidearmCandidates));
                maxSidearmCandidates = Mathf.RoundToInt(listing.Slider(maxSidearmCandidates, 1f, 50f));
            }

            listing.CheckboxLabeled("Show blocked candidates by default", ref showBlocked);

            listing.GapLine();
            listing.Label("Performance");
            listing.Label(string.Format("Snapshot refresh interval: {0} ticks ({1:0.0}s game time)",
                scanIntervalTicks, scanIntervalTicks / 60f));
            scanIntervalTicks = Mathf.RoundToInt(listing.Slider(scanIntervalTicks, 30f, 600f));
            float minRealtime = Mathf.Max(1f, scanIntervalTicks / 60f);
            listing.Label(string.Format(
                "The combat snapshot is rebuilt at most once per {0:0.0}s real time, so faster game speeds do not multiply the cost. Armory recalculates the Upgrades demand only while that tab is open.",
                minRealtime));

            listing.GapLine();
            listing.Label("Diagnostics");
            listing.CheckboxLabeled("Write a persistent diagnostic log", ref diagnosticLogging);
            listing.Label("Saves one log per session in ArmoryLogs next to your save data and keeps the newest five. Decisions and map-load snapshots are included; this is the file to attach to a bug report.");
            if (listing.ButtonText("Open Armory log folder"))
            {
                ArmoryDiagnostics.OpenLogFolder();
            }
            listing.CheckboxLabeled("Also write the verbose snapshot to Player.log", ref debugLogging);

            float measuredHeight = listing.CurHeight;
            listing.End();
            contentHeight = Mathf.Max(400f, measuredHeight + 20f);
            Widgets.EndScrollView();
        }
    }
}

