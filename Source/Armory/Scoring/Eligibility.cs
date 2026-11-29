using Armory.Compatibility;
using RimWorld;
using Verse;
using Verse.AI;

namespace Armory
{
    /// <summary>Blockers are reported as reasons, never folded into the score.</summary>
    public static class Eligibility
    {
        /// <param name="deep">
        /// Adds reachability and reservation checks. These are relatively expensive, so bulk
        /// ranking uses the cheap gates and the plan asks for the deep answer once.
        /// </param>
        /// <param name="hard">
        /// True when the blocker is permanent (biocoded, bonded, role). Soft blockers such as
        /// forbidden, allowed area, reachability, and reservations can be fixed by the player.
        /// </param>
        public static bool Check(Pawn pawn, ThingWithComps weapon, bool deep, out Reason reason, out bool hard)
        {
            if (!CheckEquippable(pawn, weapon, out reason, out hard))
            {
                return false;
            }

            // Simple Sidearms has the final say on this pawn's primary type and forced states.
            // These are player intents, not permanent restrictions, so they stay soft blockers.
            Reason sidearmReason;
            if (SimpleSidearmsAdapter.TryGetPrimaryBlocker(pawn, weapon, out sidearmReason))
            {
                reason = sidearmReason;
                return false;
            }

            return CheckWorld(pawn, weapon, deep, out reason);
        }

        /// <summary>
        /// Sidearm variant: Simple Sidearms' slot/mass/selection rules are checked, but its
        /// primary-mode and forced-primary blockers do not apply. Hard failures (biocoded,
        /// bonded elsewhere, role) mean the weapon is not a sidearm candidate at all.
        /// </summary>
        public static bool CheckSidearm(Pawn pawn, ThingWithComps weapon, bool deep, out Reason reason, out bool hard)
        {
            if (!CheckSidearmRules(pawn, weapon, out reason, out hard))
            {
                return false;
            }
            return CheckWorld(pawn, weapon, deep, out reason);
        }

        /// <summary>
        /// Equippability plus Simple Sidearms' allowance check. Excludes reachability and
        /// reservations, so the planner can tell "SS has no room right now" apart from
        /// "the pawn cannot walk to it".
        /// </summary>
        public static bool CheckSidearmRules(Pawn pawn, ThingWithComps weapon, out Reason reason, out bool hard)
        {
            if (!CheckEquippable(pawn, weapon, out reason, out hard))
            {
                return false;
            }
            return SimpleSidearmsAdapter.CanPickupSidearm(pawn, weapon, out reason);
        }

        /// <summary>World-only gate: forbidden, allowed area, reachability, reservation.</summary>
        public static bool CheckWorld(Pawn pawn, ThingWithComps weapon, bool deep, out Reason reason)
        {
            reason = null;

            if (ForbidUtility.IsForbidden(weapon, pawn))
            {
                reason = Reason.Forbidden;
                return false;
            }

            if (weapon.Spawned)
            {
                Area allowed = pawn.playerSettings == null
                    ? null
                    : pawn.playerSettings.EffectiveAreaRestrictionInPawnCurrentMap;
                if (allowed != null && !allowed[weapon.Position])
                {
                    reason = Reason.OutsideArea;
                    return false;
                }

                if (deep)
                {
                    if (!pawn.CanReach(weapon, PathEndMode.ClosestTouch, Danger.Deadly))
                    {
                        reason = Reason.Unreachable;
                        return false;
                    }
                    if (pawn.Map != null &&
                        !pawn.Map.reservationManager.CanReserve(pawn, weapon, 1, -1, null, false))
                    {
                        reason = Reason.Reserved;
                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>
        /// Lightweight check for a weapon already in a pawn's inventory: can this pawn
        /// legally use it? Does not apply Simple Sidearms slot/mass rules, because the
        /// weapon is already carried.
        /// </summary>
        public static bool CanUseCarriedWeapon(Pawn pawn, ThingWithComps weapon,
            out Reason reason, out bool hard)
        {
            return CheckEquippable(pawn, weapon, out reason, out hard);
        }

        /// <summary>Convenience form when only the yes/no answer matters.</summary>
        public static bool CanUseCarriedWeapon(Pawn pawn, ThingWithComps weapon)
        {
            Reason reason;
            bool hard;
            return CheckEquippable(pawn, weapon, out reason, out hard);
        }

        private static bool CheckEquippable(Pawn pawn, ThingWithComps weapon, out Reason reason, out bool hard)
        {
            reason = null;
            hard = false;

            if (weapon == null || weapon.Destroyed || weapon.def == null)
            {
                reason = Reason.Destroyed;
                hard = true;
                return false;
            }

            CompBiocodable bio = weapon.GetComp<CompBiocodable>();
            if (bio != null && bio.Biocoded && bio.CodedPawn != pawn)
            {
                // CodedPawn is null once the owner is gone; the comp keeps the label.
                string owner = bio.CodedPawn != null ? bio.CodedPawn.LabelShort : bio.CodedPawnLabel;
                reason = new Reason(ReasonCode.Biocoded, string.IsNullOrEmpty(owner)
                    ? "Biocoded to someone else"
                    : "Biocoded to " + owner);
                hard = true;
                return false;
            }

            if (IsUnbondedPersona(weapon))
            {
                // Bonding is permanent. Let the player choose the pawn and equip it
                // manually instead of having the planner create a bond as a side effect.
                reason = Reason.PersonaBondManually;
                return false;
            }

            string equipReason;
            if (!EquipmentUtility.CanEquip(weapon, pawn, out equipReason, true))
            {
                reason = new Reason(ReasonCode.CannotEquip,
                    string.IsNullOrEmpty(equipReason) ? "Cannot equip" : equipReason.StripTags());
                hard = true;
                return false;
            }

            return true;
        }

        /// <summary>
        /// Work tools such as fire extinguishers and stat-boost items. Simple Sidearms can
        /// use some of them, but Armory does not add or drop them automatically. A real
        /// ranged/melee weapon is not a tool just because a weapon trait gives it stat
        /// offsets; many unique and modded weapons do.
        /// </summary>
        public static bool IsWorkTool(ThingDef def)
        {
            if (def == null)
            {
                return false;
            }
            if (def.defName == "Gun_Fire_Ext" || def.defName == "VWE_Gun_FireExtinguisher")
            {
                return true;
            }
            if (ContainsToolWord(def.defName) || ContainsToolWord(def.label))
            {
                return true;
            }
            if (def.weaponTags != null)
            {
                for (int i = 0; i < def.weaponTags.Count; i++)
                {
                    if (ContainsToolWord(def.weaponTags[i]))
                    {
                        return true;
                    }
                }
            }
            return !def.IsRangedWeapon && !def.IsMeleeWeapon &&
                   def.equippedStatOffsets != null && def.equippedStatOffsets.Count > 0;
        }

        /// <summary>True when Armory may automatically remove this carried sidearm.</summary>
        public static bool IsDroppableSidearm(ThingWithComps thing)
        {
            // Stacks are not dropped: SS splits off one item and the remainder would
            // look like a failed drop, so leave modded stackable weapons to the player.
            return thing != null && !thing.Destroyed && thing.def != null &&
                   thing.stackCount <= 1 &&
                   (thing.def.IsRangedWeapon || thing.def.IsMeleeWeapon) &&
                   !thing.def.destroyOnDrop && thing.GetComp<CompBladelinkWeapon>() == null &&
                   !IsWorkTool(thing.def);
        }

        private static bool ContainsToolWord(string text)
        {
            return !string.IsNullOrEmpty(text) &&
                   text.IndexOf("tool", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// True for a persona weapon that has not bonded yet. Equipping one is permanent,
        /// so Armory displays it but leaves the bonding decision to the player.
        /// </summary>
        public static bool IsUnbondedPersona(ThingWithComps weapon)
        {
            CompBladelinkWeapon blade = weapon == null ? null : weapon.GetComp<CompBladelinkWeapon>();
            return blade != null && blade.Biocodable && blade.CodedPawn == null;
        }
    }
}
