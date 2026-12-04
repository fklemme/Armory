using System.Collections.Generic;
using Verse;

namespace Armory
{
    /// <summary>What Armory intends to do in one slot.</summary>
    public enum PlanAction
    {
        None,
        /// <summary>Put the carried hand weapon back in hand (a sidearm is held).</summary>
        RestoreHand,
        /// <summary>Walk to a loose weapon and equip it as the hand weapon.</summary>
        EquipHand,
        /// <summary>Drop a carried weapon that has no place in the loadout.</summary>
        DropSidearm,
        /// <summary>Pick up a loose weapon into an empty sidearm slot.</summary>
        AddSidearm,
        /// <summary>Replace the carried sidearm in this slot with a better loose one.</summary>
        UpgradeSidearm
    }

    /// <summary>One concrete action the planner can execute.</summary>
    public sealed class PlanStep
    {
        public PlanAction Action;
        public WeaponSlot Slot;
        /// <summary>Weapon to equip or pick up.</summary>
        public ThingWithComps Target;
        /// <summary>Weapon to drop (DropSidearm, or the old weapon of an upgrade).</summary>
        public ThingWithComps Drop;
        /// <summary>
        /// Upgrade only: Simple Sidearms has no free slot, so the old weapon must be dropped
        /// immediately before the pickup. Otherwise the new one is added first and the old
        /// one is cleaned up as an extra afterwards, so the slot is never empty.
        /// </summary>
        public bool DropFirst;
        public DecisionKind Kind;
        /// <summary>Why, for the log and the UI ("42% better than carried Steel gladius").</summary>
        public string Detail;
        /// <summary>
        /// Set when the step must happen on the spot (putting the hand weapon back, or a
        /// drop-first upgrade) and the colonist cannot be interrupted now: asleep, in bed
        /// or on a job that must not be interrupted. Steps that only queue a pickup never
        /// wait. The planner checks this again with live state before acting.
        /// </summary>
        public Reason Wait;

        /// <summary>True for steps that act on the spot instead of queueing a job.</summary>
        public bool NeedsColonistNow
        {
            get { return Action == PlanAction.RestoreHand || Action == PlanAction.UpgradeSidearm && DropFirst; }
        }

        public bool IsHandStep
        {
            get { return Action == PlanAction.RestoreHand || Action == PlanAction.EquipHand; }
        }

        public string Describe()
        {
            string weapon = Target != null ? Target.LabelCap.StripTags()
                : Drop != null ? Drop.LabelCap.StripTags() : "?";
            return Action + " " + weapon + (string.IsNullOrEmpty(Detail) ? "" : " (" + Detail + ")") +
                   (Wait == null ? "" : " [waits: " + Wait.Text + "]");
        }
    }

    /// <summary>The plan for one slot: what is carried, what changes, and why not otherwise.</summary>
    public sealed class SlotPlan
    {
        public readonly WeaponSlot Slot;
        public ThingWithComps Carried;
        /// <summary>The change Armory wants for this slot, or null to keep it.</summary>
        public PlanStep Step;
        /// <summary>
        /// When nothing changes although the slot is empty or a better weapon exists: the
        /// best such weapon and what blocks it. Null when the slot is simply fine.
        /// </summary>
        public Thing BlockedThing;
        public string BlockedWeapon;
        public Reason Blocked;
        /// <summary>Short state note when there is no step and no blocker ("No useful range gap").</summary>
        public string Note;

        public SlotPlan(WeaponSlot slot)
        {
            Slot = slot;
        }
    }

    /// <summary>
    /// Armory's complete intent for one colonist, built once per snapshot. The planner
    /// executes it (after live checks) and the UI, log and test dump display it, so what
    /// the tab promises and what the automation does come from the same decision.
    /// </summary>
    public sealed class PawnPlan
    {
        public readonly SlotPlan Hand = new SlotPlan(WeaponSlot.Hand);
        public readonly SlotPlan Sidearm1 = new SlotPlan(WeaponSlot.Sidearm1);
        public readonly SlotPlan Sidearm2 = new SlotPlan(WeaponSlot.Sidearm2);

        /// <summary>
        /// Why the colonist is not acted on right now (unavailable, drafted, paused,
        /// forced by Simple Sidearms, automation off). The steps still show what Armory
        /// would do once the hold ends.
        /// </summary>
        public Reason Hold;

        /// <summary>Steps in execution priority. The planner executes at most one per pass.</summary>
        public readonly List<PlanStep> Steps = new List<PlanStep>();

        /// <summary>
        /// Every blocker the builder found for a specific weapon, including the expensive
        /// ones (no path, reserved, claimed). The UI reads these instead of re-running checks.
        /// </summary>
        public readonly Dictionary<Thing, Reason> CheckedReasons = new Dictionary<Thing, Reason>();

        /// <summary>The blocker found for this weapon, or null when it was not blocked.</summary>
        public Reason ReasonFor(Thing weapon)
        {
            Reason reason;
            return weapon != null && CheckedReasons.TryGetValue(weapon, out reason) ? reason : null;
        }

        public bool HasAction(PlanAction action)
        {
            for (int i = 0; i < Steps.Count; i++)
            {
                if (Steps[i].Action == action)
                {
                    return true;
                }
            }
            return false;
        }

        public PlanStep Next
        {
            get { return Steps.Count == 0 ? null : Steps[0]; }
        }

        public SlotPlan For(WeaponSlot slot)
        {
            switch (slot)
            {
                case WeaponSlot.Sidearm1:
                    return Sidearm1;
                case WeaponSlot.Sidearm2:
                    return Sidearm2;
                default:
                    return Hand;
            }
        }

        public void Add(PlanStep step)
        {
            Steps.Add(step);
            SlotPlan slot = For(step.Slot);
            if (slot.Step == null)
            {
                slot.Step = step;
            }
        }
    }
}
