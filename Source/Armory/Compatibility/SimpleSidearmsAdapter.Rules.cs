using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using RimWorld;
using Verse;
using Verse.AI;

namespace Armory.Compatibility
{
    /// <summary>
    /// Simple Sidearms rules, read only: primary-mode blockers, pickup and use checks,
    /// and the explanations Armory shows for them.
    /// </summary>
    public static partial class SimpleSidearmsAdapter
    {
        /// <summary>
        /// True while Simple Sidearms is equipping or re-equipping a sidearm for this pawn,
        /// including a sidearm job waiting in the pawn's job queue. Queued jobs matter:
        /// TryTakeOrderedJob with requestQueueing only appends, so a resting pawn can
        /// otherwise accumulate several identical pickup jobs and execute them all later.
        /// </summary>
        public static bool IsSidearmJobRunning(Pawn pawn)
        {
            if (pawn == null || pawn.jobs == null)
            {
                return false;
            }
            if (IsSidearmJob(pawn.jobs.curJob))
            {
                return true;
            }
            if (pawn.jobs.jobQueue != null)
            {
                for (int i = 0; i < pawn.jobs.jobQueue.Count; i++)
                {
                    QueuedJob queued = pawn.jobs.jobQueue[i];
                    if (queued != null && IsSidearmJob(queued.job))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool IsSidearmJob(Job job)
        {
            if (job == null || job.def == null)
            {
                return false;
            }
            string defName = job.def.defName;
            return defName == "EquipSecondary" || defName == "ReequipSecondary" ||
                   defName == "ReequipSecondaryCombat";
        }

        /// <summary>
        /// Returns why Armory must not equip this weapon as a primary, or false when there is
        /// no Simple Sidearms objection. Only consulted while <see cref="RespectEnabled"/> is on.
        /// </summary>
        public static bool TryGetPrimaryBlocker(Pawn pawn, ThingWithComps weapon, out Reason reason)
        {
            reason = null;
            if (!RespectEnabled || weapon == null || !Active)
            {
                return false;
            }

            PawnState state = GetState(pawn);
            if (state == null)
            {
                return false;
            }

            if (state.ForcedUnarmed)
            {
                reason = new Reason(ReasonCode.SimpleSidearmsForced, state.VetoReason ?? "Forced unarmed");
                return true;
            }

            if (state.ForcedWeaponDef != null)
            {
                if (!Matches(weapon, state.ForcedWeaponDef, state.ForcedWeaponStuff))
                {
                    reason = new Reason(ReasonCode.SimpleSidearmsForced, "Forced weapon: " + state.ForcedWeaponLabel);
                    return true;
                }
                return false;
            }

            if (state.PrefersUnarmed)
            {
                reason = new Reason(ReasonCode.SimpleSidearmsForced, state.VetoReason ?? "Prefers unarmed");
                return true;
            }

            // DefaultRangedWeapon / PreferredMeleeWeapon are deliberately NOT hard blockers.
            // SS only enforces them among carried weapons; Armory already includes the best
            // carried weapon of the preferred type in its upgrade baseline, so a loose weapon
            // must still beat it. Hard-blocking here locked every pawn to their default and
            // stopped all upgrades.

            if (state.PreferredPrimaryIsRanged.HasValue && state.CarriesPreferredPrimary &&
                !MatchesPrimaryType(weapon.def, state.PreferredPrimaryIsRanged.Value))
            {
                reason = new Reason(ReasonCode.WrongHandType, state.PreferredPrimaryIsRanged.Value
                    ? "Requires a ranged primary"
                    : "Requires a melee primary");
                return true;
            }

            return false;
        }

        /// <summary>
        /// Simple Sidearms' own pickup allowance (slots, mass, weapon rules) for this exact
        /// weapon. SS answers with terse localized text; it is translated back into a coded
        /// <see cref="Reason"/>. Returns true when SS is absent.
        /// </summary>
        public static bool CanPickupSidearm(Pawn pawn, ThingWithComps weapon, out Reason reason)
        {
            reason = null;
            if (!Active || canPickupSidearmMethod == null || pawn == null || weapon == null)
            {
                return true;
            }

            object[] arguments = { weapon, pawn, null };
            try
            {
                bool result = (bool)canPickupSidearmMethod.Invoke(null, arguments);
                if (!result)
                {
                    reason = ExplainPickupFailure(pawn, weapon, arguments[2] as string);
                }
                return result;
            }
            catch (Exception exception)
            {
                reason = CheckFailed;
                Disable("CanPickupSidearmInstance failed", exception);
                return false;
            }
        }

        /// <summary>
        /// Maps Simple Sidearms' localized pickup failures to coded reasons. SS's text is
        /// compared with the same translation keys; anything unrecognized is kept as an
        /// SS rule with SS's own wording.
        /// </summary>
        private static Reason ExplainPickupFailure(Pawn pawn, ThingWithComps weapon, string ssReason)
        {
            if (string.IsNullOrEmpty(ssReason))
            {
                return new Reason(ReasonCode.SimpleSidearmsRule,
                    "Simple Sidearms does not allow this sidearm");
            }
            if (MatchesTranslation(ssReason, "SidearmPickupFail_NoFreeSpace"))
            {
                if (pawn == null || weapon == null || weapon.def == null)
                {
                    return new Reason(ReasonCode.NoCarryCapacity, "No free carrying capacity");
                }
                // Match SS's own pair-aware abstract mass and free-capacity numbers.
                float mass = weapon.def.GetStatValueAbstract(StatDefOf.Mass, weapon.Stuff);
                float free = MassUtility.FreeSpace(pawn);
                return new Reason(ReasonCode.NoCarryCapacity,
                    string.Format("Can't carry ({0:0.##} kg, {1:0.##} kg free)", mass, free));
            }
            if (MatchesTranslation(ssReason, "SidearmPickupFail_AllSlotsFull"))
            {
                return Reason.AllSlotsFull;
            }
            if (MatchesTranslation(ssReason, "SidearmPickupFail_MeleeSlotsFull"))
            {
                return Reason.MeleeSlotsFull;
            }
            if (MatchesTranslation(ssReason, "SidearmPickupFail_RangedSlotsFull"))
            {
                return Reason.RangedSlotsFull;
            }
            if (MatchesTranslation(ssReason, "BladelinkBondedToSomeoneElse"))
            {
                CompBladelinkWeapon blade = weapon == null ? null : weapon.GetComp<CompBladelinkWeapon>();
                if (blade != null && blade.Biocodable && blade.CodedPawn == null)
                {
                    // Simple Sidearms compares CodedPawn (null) with the pawn and reports
                    // "bonded to someone else" for an unbonded persona weapon.
                    return Reason.PersonaBondManually;
                }
                return new Reason(ReasonCode.Bonded,
                    blade != null && !string.IsNullOrEmpty(blade.CodedPawnLabel)
                        ? "Bonded to " + blade.CodedPawnLabel
                        : "Bonded to someone else");
            }
            return new Reason(ReasonCode.SimpleSidearmsRule, ssReason.StripTags());
        }

        private static bool MatchesTranslation(string text, string key)
        {
            string translated = Translator.Translate(key);
            return !string.IsNullOrEmpty(translated) &&
                   string.Equals(text, translated, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// True only for an SS slot-count blocker that dropping this exact current
        /// sidearm necessarily resolves. Mass/free-space failures are not presumed
        /// drop-solvable without a full virtual-inventory calculation.
        /// </summary>
        public static bool SlotBlockerResolvedByDrop(Reason blocker, ThingWithComps current)
        {
            if (current == null || current.def == null || blocker == null)
            {
                return false;
            }
            switch (blocker.Code)
            {
                case ReasonCode.AllSlotsFull:
                    return true;
                case ReasonCode.MeleeSlotsFull:
                    return current.def.IsMeleeWeapon;
                case ReasonCode.RangedSlotsFull:
                    return current.def.IsRangedWeapon;
                default:
                    return false;
            }
        }

        /// <summary>
        /// SS's per-instance usability rule (biocoding, bonds, ideology role), without the
        /// slot/mass limits. Used to rule out drop-first upgrades that would still be denied.
        /// Returns true when the check is unavailable.
        /// </summary>
        public static bool CanUseSidearm(Pawn pawn, ThingWithComps weapon, out Reason reason)
        {
            reason = null;
            EnsureInitialized();
            if (!active || canUseSidearmMethod == null || pawn == null || weapon == null)
            {
                return true;
            }
            try
            {
                object[] arguments = { weapon, pawn, null };
                bool result = (bool)canUseSidearmMethod.Invoke(null, arguments);
                if (!result)
                {
                    reason = ExplainPickupFailure(pawn, weapon, arguments[2] as string);
                }
                return result;
            }
            catch (Exception exception)
            {
                reason = CheckFailed;
                Disable("canUseSidearmInstance failed", exception);
                return false;
            }
        }

        /// <summary>
        /// Full single-weapon pre-check for a drop-first upgrade. SS's `isValidSidearm`
        /// covers absolute-weight and selection limits but **not** RelativeWeight, so this
        /// adds the relative mass check from `CanPickupSidearmType`. Returns true when the
        /// check is unavailable; callers that are about to drop a weapon must also require
        /// <see cref="CanCheckRelativeLimits"/>.
        /// </summary>
        public static bool IsValidSidearmForPawn(Pawn pawn, ThingWithComps weapon, out Reason reason)
        {
            if (!IsValidSidearmType(weapon, out reason))
            {
                return false;
            }
            if (pawn == null || weapon == null || !CanCheckRelativeLimits)
            {
                return true;
            }

            if ((pawn.CombinedDisabledWorkTags & WorkTags.Violent) != 0 &&
                !IsTool(weapon.def))
            {
                reason = new Reason(ReasonCode.PacifistToolsOnly, "Pacifist: only tools allowed");
                return false;
            }

            try
            {
                object settings = settingsProperty.GetValue(null, null);
                if (settings == null)
                {
                    return true;
                }

                bool separate = (bool)separateModesField.GetValue(settings);
                bool melee = weapon.def.IsMeleeWeapon;
                FieldInfo modeField = separate
                    ? (melee ? singleMeleeModeField : singleRangedModeField)
                    : singleModeField;
                FieldInfo relativeField = separate
                    ? (melee ? singleMeleeRelativeField : singleRangedRelativeField)
                    : singleRelativeField;

                int mode = Convert.ToInt32(modeField.GetValue(settings));
                if (mode != 1) // LimitModeSingleSidearm.RelativeWeight
                {
                    return true;
                }

                float relative = Convert.ToSingle(relativeField.GetValue(settings));
                float mass = weapon.def.GetStatValueAbstract(StatDefOf.Mass, weapon.Stuff);
                float capacity = MassUtility.Capacity(pawn, null);
                if (mass >= relative * capacity)
                {
                    reason = new Reason(ReasonCode.TooHeavy, separate
                        ? (melee ? "Too heavy for a melee sidearm" : "Too heavy for a ranged sidearm")
                        : "Too heavy for a sidearm");
                    return false;
                }
                return true;
            }
            catch (Exception exception)
            {
                reason = CheckFailed;
                Disable("relative-weight sidearm check failed", exception);
                return false;
            }
        }

        private static bool IsTool(ThingDef def)
        {
            // Mirrors Simple Sidearms' own tool rule, which is broader than Armory's
            // Eligibility.IsWorkTool: SS treats any stat-offset item as a tool.
            if (def == null)
            {
                return false;
            }
            if (def.defName == "Gun_Fire_Ext" || def.defName == "VWE_Gun_FireExtinguisher")
            {
                return true;
            }
            return def.equippedStatOffsets != null && def.equippedStatOffsets.Count > 0;
        }

        /// <summary>
        /// Simple Sidearms' single-weapon sidearm rule: per-type mass, selection, and
        /// pacifist-tool limits, without the current slot count or free carrying capacity.
        /// Used to decide whether dropping an existing sidearm can make room for this weapon.
        /// Returns true when the check is unavailable.
        /// </summary>
        public static bool IsValidSidearmType(ThingWithComps weapon, out Reason reason)
        {
            reason = null;
            EnsureInitialized();
            if (!active || isValidSidearmMethod == null || pairConstructor == null ||
                weapon == null || weapon.def == null)
            {
                return true;
            }
            try
            {
                object pair = pairConstructor.Invoke(new object[] { weapon.def, weapon.Stuff });
                object[] arguments = { pair, null };
                bool result = (bool)isValidSidearmMethod.Invoke(null, arguments);
                if (!result)
                {
                    reason = ExplainPickupFailure(null, weapon, arguments[1] as string);
                }
                return result;
            }
            catch (Exception exception)
            {
                reason = CheckFailed;
                Disable("isValidSidearm failed", exception);
                return false;
            }
        }
    }
}
