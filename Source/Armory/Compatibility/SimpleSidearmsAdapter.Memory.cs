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
    /// Simple Sidearms memory: what SS remembers per colonist, and the only SS calls that
    /// change state (remember, forget, drop, equip from inventory, align the hand). They
    /// all require live ownership of the weapon.
    /// </summary>
    public static partial class SimpleSidearmsAdapter
    {
        /// <summary>
        /// True when Simple Sidearms has this carried weapon in its remembered list.
        /// Armory uses this only to avoid restoring a hand SS treats as temporary and
        /// would immediately replace again. Missing SS or a reflection failure returns true.
        /// </summary>
        public static bool IsRemembered(Pawn pawn, ThingWithComps weapon)
        {
            if (!Active || weapon == null || weapon.def == null)
            {
                return true;
            }
            object comp = GetMemoryComp(pawn);
            if (comp == null || rememberedWeaponsField == null || pairThingField == null)
            {
                return true;
            }
            try
            {
                IEnumerable memories = rememberedWeaponsField.GetValue(comp) as IEnumerable;
                if (memories == null)
                {
                    return true;
                }
                for (IEnumerator enumerator = memories.GetEnumerator(); enumerator.MoveNext();)
                {
                    object entry = enumerator.Current;
                    if (entry == null)
                    {
                        continue;
                    }
                    ThingDef def = pairThingField.GetValue(entry) as ThingDef;
                    if (def != weapon.def)
                    {
                        continue;
                    }
                    ThingDef stuff = pairStuffField == null
                        ? null
                        : pairStuffField.GetValue(entry) as ThingDef;
                    if (stuff == weapon.Stuff)
                    {
                        return true;
                    }
                }
                return false;
            }
            catch (Exception exception)
            {
                Disable("reading rememberedWeapons failed", exception);
                return true;
            }
        }

        /// <summary>Final ownership/cargo guard for APIs that mutate a carried item.</summary>
        private static bool OwnsNonHauledInventoryItem(Pawn pawn, ThingWithComps weapon)
        {
            if (pawn == null || pawn.inventory == null ||
                pawn.inventory.innerContainer == null || weapon == null ||
                weapon.holdingOwner != pawn.inventory.innerContainer ||
                !pawn.inventory.innerContainer.Contains(weapon) ||
                PickUpAndHaulAdapter.CargoStateUnknown(pawn))
            {
                return false;
            }
            return !PickUpAndHaulAdapter.IsHauled(pawn, weapon);
        }

        /// <summary>
        /// Adds a carried sidearm to Simple Sidearms' remembered list through SS's own
        /// method, without equipping or dropping it. Used to repair a sidearm whose
        /// memory was lost (for example when hauling cargo was mistaken for a sidearm).
        /// </summary>
        public static bool RememberSidearm(Pawn pawn, ThingWithComps weapon)
        {
            if (!CanRememberSidearm || !OwnsNonHauledInventoryItem(pawn, weapon))
            {
                return false;
            }
            object comp = GetMemoryComp(pawn);
            if (comp == null)
            {
                return false;
            }
            try
            {
                informOfAddedSidearmMethod.Invoke(comp, new object[] { weapon });
                return true;
            }
            catch (Exception exception)
            {
                Disable("InformOfAddedSidearm failed", exception);
                return false;
            }
        }

        /// <summary>
        /// Removes a remembered sidearm from Simple Sidearms without dropping the item.
        /// The item stays in the pawn's inventory; only SS's sidearm memory changes.
        /// Returns false when the API or the pawn's memory comp is unavailable.
        /// </summary>
        public static bool ForgetRememberedSidearm(Pawn pawn, ThingWithComps weapon)
        {
            if (!CanForgetSidearmMemory || pawn == null || weapon == null ||
                weapon.def == null)
            {
                return false;
            }
            return ForgetRememberedPair(pawn, weapon.def, weapon.Stuff);
        }

        /// <summary>
        /// Removes one remembered def + material entry through SS's own
        /// <c>ForgetSidearmMemory</c> (the same call as the gizmo's right-click
        /// "forget"). SS removes a single list entry; only when no copy remains does it
        /// also clear a forced / default / preferred setting for that pair.
        /// </summary>
        public static bool ForgetRememberedPair(Pawn pawn, ThingDef def, ThingDef stuff)
        {
            if (!CanForgetSidearmMemory || pawn == null || def == null)
            {
                return false;
            }
            object comp = GetMemoryComp(pawn);
            if (comp == null)
            {
                return false;
            }
            try
            {
                object pair = pairConstructor.Invoke(new object[] { def, stuff });
                forgetSidearmMemoryMethod.Invoke(comp, new[] { pair });
                return true;
            }
            catch (Exception exception)
            {
                Disable("ForgetSidearmMemory failed", exception);
                return false;
            }
        }

        /// <summary>A remembered SS entry with no matching item on the pawn.</summary>
        public struct MissingMemory
        {
            public ThingDef Def;
            public ThingDef Stuff;
            public string Label;
        }

        /// <summary>
        /// Remembered SS entries that no held item accounts for. Simple Sidearms shows
        /// these as faded "missing" gizmo icons ("Right click to forget about ...") and
        /// may try to retrieve a matching weapon. Matching is a multiset: two remembered
        /// copies of a pair need two held items. Everything the pawn holds counts
        /// (equipment, all inventory including hauling cargo, the carried thing), so a
        /// weapon that is only moving between containers is never reported. Entries
        /// that are SS's forced weapon (normal or drafted) are skipped, because
        /// forgetting the last copy would also clear that player lock.
        /// Returns an empty list when SS is missing or the memory cannot be read.
        /// </summary>
        public static List<MissingMemory> GetMissingRememberedWeapons(Pawn pawn)
        {
            List<MissingMemory> result = new List<MissingMemory>();
            if (!Active || pawn == null)
            {
                return result;
            }
            object comp = GetMemoryComp(pawn);
            if (comp == null || rememberedWeaponsField == null || pairThingField == null)
            {
                return result;
            }
            try
            {
                IEnumerable memories = rememberedWeaponsField.GetValue(comp) as IEnumerable;
                if (memories == null)
                {
                    return result;
                }

                List<Thing> held = new List<Thing>();
                if (pawn.equipment != null && pawn.equipment.Primary != null)
                {
                    held.Add(pawn.equipment.Primary);
                }
                if (pawn.inventory != null && pawn.inventory.innerContainer != null)
                {
                    for (int i = 0; i < pawn.inventory.innerContainer.Count; i++)
                    {
                        held.Add(pawn.inventory.innerContainer[i]);
                    }
                }
                if (pawn.carryTracker != null && pawn.carryTracker.CarriedThing != null)
                {
                    held.Add(pawn.carryTracker.CarriedThing);
                }

                // A forced weapon is an explicit player lock and stays. A default
                // ranged / preferred melee pair whose weapon is gone is stale: SS draws
                // it with the "D" marker and would keep retrieving it, so it is a
                // phantom like any other (forgetting it clears that default).
                object[] protectedPairs =
                {
                    ReadPair(forcedWeaponProperty, comp),
                    ReadPair(forcedWeaponDraftedProperty, comp)
                };

                for (IEnumerator enumerator = memories.GetEnumerator(); enumerator.MoveNext();)
                {
                    object entry = enumerator.Current;
                    if (entry == null)
                    {
                        continue;
                    }
                    ThingDef def = pairThingField.GetValue(entry) as ThingDef;
                    ThingDef stuff = pairStuffField == null
                        ? null
                        : pairStuffField.GetValue(entry) as ThingDef;
                    if (def == null)
                    {
                        continue;
                    }

                    int match = -1;
                    for (int i = 0; i < held.Count; i++)
                    {
                        if (held[i] != null && held[i].def == def && held[i].Stuff == stuff)
                        {
                            match = i;
                            break;
                        }
                    }
                    if (match >= 0)
                    {
                        held[match] = null;
                        continue;
                    }

                    bool isProtected = false;
                    for (int i = 0; i < protectedPairs.Length; i++)
                    {
                        if (PairEquals(protectedPairs[i], def, stuff))
                        {
                            isProtected = true;
                            break;
                        }
                    }
                    if (!isProtected)
                    {
                        result.Add(new MissingMemory
                        {
                            Def = def,
                            Stuff = stuff,
                            Label = PairLabel(def, stuff)
                        });
                    }
                }
                return result;
            }
            catch (Exception exception)
            {
                Disable("reading rememberedWeapons failed", exception);
                return new List<MissingMemory>();
            }
        }

        /// <summary>Read-only labels of a pawn's SS memory, for diagnostics.</summary>
        public sealed class MemoryInfo
        {
            public readonly List<string> Remembered = new List<string>();
            public string Forced;
            public string ForcedDrafted;
            public string DefaultRanged;
            public string PreferredMelee;
            public bool ForcedUnarmed;
            public bool PreferredUnarmed;
            public string PrimaryMode;
        }

        /// <summary>
        /// Labels of everything SS remembers for this pawn. Null when SS is missing or
        /// the memory cannot be read. Never mutates SS state.
        /// </summary>
        public static MemoryInfo GetMemoryInfo(Pawn pawn)
        {
            if (!Active || pawn == null)
            {
                return null;
            }
            object comp = GetMemoryComp(pawn);
            if (comp == null || rememberedWeaponsField == null || pairThingField == null)
            {
                return null;
            }
            try
            {
                MemoryInfo info = new MemoryInfo();
                IEnumerable memories = rememberedWeaponsField.GetValue(comp) as IEnumerable;
                if (memories != null)
                {
                    for (IEnumerator enumerator = memories.GetEnumerator(); enumerator.MoveNext();)
                    {
                        string label = DescribePair(enumerator.Current);
                        if (label != null)
                        {
                            info.Remembered.Add(label);
                        }
                    }
                }
                info.Forced = DescribePair(ReadPair(forcedWeaponProperty, comp));
                info.ForcedDrafted = DescribePair(ReadPair(forcedWeaponDraftedProperty, comp));
                info.DefaultRanged = DescribePair(ReadPair(defaultRangedProperty, comp));
                info.PreferredMelee = DescribePair(ReadPair(preferredMeleeProperty, comp));
                info.ForcedUnarmed = ReadBool(forcedUnarmedProperty, comp);
                info.PreferredUnarmed = ReadBool(preferredUnarmedProperty, comp);
                object mode = primaryModeField == null ? null : primaryModeField.GetValue(comp);
                info.PrimaryMode = mode == null ? null : mode.ToString();
                return info;
            }
            catch (Exception exception)
            {
                Disable("reading SS memory for diagnostics failed", exception);
                return null;
            }
        }

        private static string DescribePair(object pair)
        {
            if (pair == null || pairThingField == null)
            {
                return null;
            }
            ThingDef def = pairThingField.GetValue(pair) as ThingDef;
            if (def == null)
            {
                return null;
            }
            ThingDef stuff = pairStuffField == null ? null : pairStuffField.GetValue(pair) as ThingDef;
            return PairLabel(def, stuff);
        }

        /// <summary>Number of remembered SS entries for this def + material pair.</summary>
        public static int CountRemembered(Pawn pawn, ThingDef def, ThingDef stuff)
        {
            if (!Active || pawn == null || def == null)
            {
                return 0;
            }
            object comp = GetMemoryComp(pawn);
            if (comp == null || rememberedWeaponsField == null || pairThingField == null)
            {
                return 0;
            }
            try
            {
                IEnumerable memories = rememberedWeaponsField.GetValue(comp) as IEnumerable;
                int count = 0;
                if (memories != null)
                {
                    for (IEnumerator enumerator = memories.GetEnumerator(); enumerator.MoveNext();)
                    {
                        if (PairEquals(enumerator.Current, def, stuff))
                        {
                            count++;
                        }
                    }
                }
                return count;
            }
            catch (Exception exception)
            {
                Disable("reading rememberedWeapons failed", exception);
                return 0;
            }
        }

        private static bool PairEquals(object pair, ThingDef def, ThingDef stuff)
        {
            if (pair == null || pairThingField == null)
            {
                return false;
            }
            ThingDef pairDef = pairThingField.GetValue(pair) as ThingDef;
            ThingDef pairStuff = pairStuffField == null
                ? null
                : pairStuffField.GetValue(pair) as ThingDef;
            return pairDef == def && pairStuff == stuff;
        }

        /// <summary>
        /// Uses Simple Sidearms' own sidearm drop so the weapon is dropped and forgotten. Returns
        /// false when the method is unavailable or fails; callers should then leave the sidearm
        /// alone rather than risk SS retrieving it again.
        /// </summary>
        public static bool DropSidearm(Pawn pawn, ThingWithComps weapon, bool intentionalDrop, bool unmemorise)
        {
            if (!CanDropSidearms || pawn == null || weapon == null ||
                PickUpAndHaulAdapter.CargoStateUnknown(pawn))
            {
                return false;
            }
            if (PickUpAndHaulAdapter.IsHauled(pawn, weapon))
            {
                return false;
            }
            try
            {
                dropSidearmMethod.Invoke(null, new object[] { pawn, weapon, intentionalDrop, unmemorise });
                return true;
            }
            catch (Exception exception)
            {
                Disable("DropSidearm failed", exception);
                return false;
            }
        }

        /// <summary>
        /// Equips a weapon that is already in the pawn's inventory through Simple Sidearms'
        /// own swap helper. The current weapon goes to the inventory, so this does not drop
        /// anything. Used only to restore the planned hand after SS left a sidearm in hand
        /// outside combat.
        /// </summary>
        public static bool EquipFromInventory(Pawn pawn, ThingWithComps weapon)
        {
            if (!CanEquipFromInventory || pawn == null || weapon == null ||
                pawn.equipment == null || pawn.equipment.Primary == weapon ||
                !OwnsNonHauledInventoryItem(pawn, weapon))
            {
                return false;
            }
            try
            {
                return (bool)equipFromInventoryMethod.Invoke(null,
                    new object[] { pawn, weapon, false, false });
            }
            catch (Exception exception)
            {
                Disable("equipSpecificWeaponFromInventory failed", exception);
                return false;
            }
        }

        /// <summary>
        /// Aligns Simple Sidearms' per-pawn hand preference with Armory's chosen hand. Uses
        /// SS's own InformOfAddedPrimary / SetRangedWeaponTypeAsDefault /
        /// SetMeleeWeaponTypeAsPreferred methods, never direct memory edits. Forced states are
        /// a hard veto. Returns true when the preference is aligned after the call.
        /// </summary>
        public static bool TryAlignHand(Pawn pawn, ThingWithComps weapon, bool ranged,
            out bool changed, out bool addedToMemory)
        {
            changed = false;
            addedToMemory = false;
            if (!CanAlignHand || !RespectEnabled || pawn == null || pawn.Drafted ||
                weapon == null || weapon.def == null)
            {
                return false;
            }
            bool equipped = pawn.equipment != null && pawn.equipment.Primary == weapon;
            if (!equipped && !OwnsNonHauledInventoryItem(pawn, weapon))
            {
                return false;
            }

            PawnState state = GetState(pawn);
            if (state == null || state.AutomationVeto)
            {
                return false;
            }

            object comp = GetMemoryComp(pawn);
            if (comp == null)
            {
                return false;
            }
            PropertyInfo preference = ranged ? defaultRangedProperty : preferredMeleeProperty;
            if (preference == null)
            {
                return false;
            }

            bool remembered = IsRemembered(pawn, weapon);
            bool aligned = PairMatches(preference.GetValue(comp), weapon);
            if (aligned && remembered)
            {
                return true;
            }

            try
            {
                if (!remembered)
                {
                    // SS's own API: adds the hand to rememberedWeapons and sets the
                    // default ranged / preferred melee preference in one step.
                    informOfAddedPrimaryMethod.Invoke(comp, new object[] { weapon });
                    addedToMemory = true;
                    changed = true;
                    return true;
                }

                MethodInfo setter = ranged ? setRangedDefaultMethod : setMeleePreferredMethod;
                object pair = pairConstructor.Invoke(new object[] { weapon.def, weapon.Stuff });
                setter.Invoke(comp, new object[] { pair });
                changed = true;
                return true;
            }
            catch (Exception exception)
            {
                Disable("aligning the Simple Sidearms primary preference failed", exception);
                return false;
            }
        }
    }
}
