using System.Collections.Generic;
using System.Text;
using Armory.Compatibility;
using RimWorld;
using Verse;

namespace Armory.Testing
{
    /// <summary>
    /// Compact, grep-friendly description of every colonist's live weapon state next to
    /// Armory's plan. Used by the test driver and the "Dump colonist state" debug action,
    /// so a human or an agent can compare what a pawn holds with what Armory wants.
    /// Read-only: never mutates game, SS or planner state.
    /// </summary>
    public static class ArmoryStateDump
    {
        public static List<string> Build(Map map, ArmorySnapshot snapshot)
        {
            List<string> lines = new List<string>();
            if (map == null || snapshot == null)
            {
                lines.Add("no map or snapshot");
                return lines;
            }
            ArmorySettings settings = ArmoryMod.Settings;
            int now = Find.TickManager.TicksGame;
            lines.Add(string.Format("tick {0} | colonists {1} | loose weapons {2} | automation {3} | sidearms {4} | SS {5}",
                now, snapshot.Pawns.Count, snapshot.Weapons.Count,
                ArmoryMod.AutomationActive ? "on" : "off",
                settings != null && settings.manageSidearms ? "on" : "off",
                SimpleSidearmsAdapter.Active ? "active" : "inactive"));

            for (int i = 0; i < snapshot.Pawns.Count; i++)
            {
                AppendPawn(lines, map, snapshot.Pawns[i], settings, now);
            }
            return lines;
        }

        private static void AppendPawn(List<string> lines, Map map, PawnAnalysis analysis,
            ArmorySettings settings, int now)
        {
            Pawn pawn = analysis.Pawn;
            if (pawn == null)
            {
                return;
            }
            bool hard;
            string note = ArmoryPlanner.GetAutomationNote(pawn, map, settings, now, out hard);
            string role = !analysis.RoleIsRanged.HasValue
                ? "none"
                : analysis.RoleIsRanged.Value ? "ranged " + analysis.CombatRole : "melee";
            lines.Add(string.Format("pawn {0} | role {1} | {2} | job {3} | drafted {4}",
                pawn.LabelShort, role,
                string.IsNullOrEmpty(note) ? "managed" : (hard ? "blocked: " : "paused: ") + note,
                pawn.CurJobDef == null ? "-" : pawn.CurJobDef.defName,
                pawn.Drafted ? "yes" : "no"));

            PawnPlan plan = analysis.Plan;
            if (plan != null)
            {
                lines.Add(string.Format("  plan   hold {0} | next {1}",
                    plan.Hold == null ? "-" : plan.Hold.Code + " (" + plan.Hold.Text + ")",
                    plan.Next == null ? "-" : plan.Next.Describe()));
                lines.Add(string.Format("  slots  hand {0} | side1 {1} | side2 {2}",
                    DescribeSlot(plan.Hand), DescribeSlot(plan.Sidearm1), DescribeSlot(plan.Sidearm2)));
            }

            Candidate best = analysis.Ranked.Count > 0 ? analysis.Ranked[0] : null;
            lines.Add(string.Format("  hand   current {0} | logical {1} | best {2}{3}",
                Label(analysis.Current), Label(analysis.LogicalHand),
                best == null || best.Weapon == null ? "-" : Label(best.Weapon.Thing),
                best == null || string.IsNullOrEmpty(best.Blocker) ? "" : " [" + best.Blocker + "]"));
            if (analysis.SidearmState != null)
            {
                lines.Add(string.Format("  side1  {0}", Label(analysis.BestCarriedSidearmOne)));
                lines.Add(string.Format("  side2  {0}{1}", Label(analysis.BestCarriedSidearmTwo),
                    analysis.BestCarriedSidearmTwo == null
                        ? ""
                        : string.Format(" | coverage {0:0.0} gain {1:0}% band {2}",
                            analysis.CarriedSidearmTwoCoverage, analysis.CarriedSidearmTwoGain * 100f,
                            analysis.CarriedSidearmTwoBand.HasValue
                                ? analysis.CarriedSidearmTwoBand.Value.ToString()
                                : "none")));
            }
            lines.Add("  holds  " + DescribeHeld(pawn));

            SimpleSidearmsAdapter.MemoryInfo memory = SimpleSidearmsAdapter.GetMemoryInfo(pawn);
            if (memory != null)
            {
                List<SimpleSidearmsAdapter.MissingMemory> missing =
                    SimpleSidearmsAdapter.GetMissingRememberedWeapons(pawn);
                List<string> missingLabels = new List<string>();
                for (int i = 0; i < missing.Count; i++)
                {
                    missingLabels.Add(missing[i].Label);
                }
                lines.Add(string.Format(
                    "  ss     mode {0} | remembered {1} | missing {2} | default {3} | preferred {4} | forced {5}{6}",
                    memory.PrimaryMode ?? "?",
                    Join(memory.Remembered), Join(missingLabels),
                    memory.DefaultRanged ?? "-", memory.PreferredMelee ?? "-",
                    memory.Forced ?? (memory.ForcedUnarmed ? "unarmed" : "-"),
                    memory.PreferredUnarmed ? " | prefers unarmed" : ""));
            }
        }

        private static string DescribeSlot(SlotPlan slot)
        {
            if (slot.Step != null)
            {
                return slot.Step.Describe();
            }
            if (slot.Blocked != null)
            {
                return (slot.Carried != null ? "keep; better " : "empty; best ") +
                       (slot.BlockedWeapon ?? "?").StripTags() + " blocked: " +
                       slot.Blocked.Code + " (" + slot.Blocked.Text + ")";
            }
            return string.IsNullOrEmpty(slot.Note) ? "ok" : slot.Note;
        }

        /// <summary>Equipment, inventory weapons and hauling cargo, marked so they can be told apart.</summary>
        public static string DescribeHeld(Pawn pawn)
        {
            List<string> parts = new List<string>();
            if (pawn.equipment != null && pawn.equipment.Primary != null)
            {
                parts.Add("[equipped] " + Label(pawn.equipment.Primary));
            }
            if (pawn.inventory != null && pawn.inventory.innerContainer != null)
            {
                HashSet<Thing> hauled = PickUpAndHaulAdapter.GetHauledItems(pawn);
                int otherItems = 0;
                for (int i = 0; i < pawn.inventory.innerContainer.Count; i++)
                {
                    Thing thing = pawn.inventory.innerContainer[i];
                    bool cargo = hauled != null && hauled.Contains(thing);
                    if (thing.def.IsWeapon)
                    {
                        parts.Add((cargo ? "[cargo] " : "") + Label(thing));
                    }
                    else
                    {
                        otherItems++;
                    }
                }
                if (otherItems > 0)
                {
                    parts.Add("+" + otherItems + " non-weapon items");
                }
            }
            if (pawn.carryTracker != null && pawn.carryTracker.CarriedThing != null)
            {
                parts.Add("[carrying] " + Label(pawn.carryTracker.CarriedThing));
            }
            return parts.Count == 0 ? "-" : string.Join("; ", parts.ToArray());
        }

        public static string Label(Thing thing)
        {
            if (thing == null)
            {
                return "-";
            }
            string label = thing.LabelCap.StripTags();
            // Named unique weapons hide their type ("The Disciplined Burngun"), but SS
            // memory lists the type; show both so the two can be matched.
            if (thing.def.label != null && label.IndexOf(thing.def.label,
                    System.StringComparison.OrdinalIgnoreCase) < 0)
            {
                label += " {" + thing.def.label + "}";
            }
            return label + " #" + thing.thingIDNumber;
        }

        private static string Join(List<string> values)
        {
            if (values == null || values.Count == 0)
            {
                return "-";
            }
            StringBuilder builder = new StringBuilder();
            for (int i = 0; i < values.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append(", ");
                }
                builder.Append(values[i]);
            }
            return builder.ToString();
        }
    }
}
