using System;
using System.Collections.Generic;
using System.Reflection;
using RimWorld;
using Verse;

namespace Armory.Compatibility
{
    /// <summary>
    /// Optional, reflection-based view of Pick Up And Haul. PUAH stores hauling cargo
    /// in the pawn's inventory and tracks it in CompHauledToInventory. Those items
    /// look like carried sidearms to Armory, so they must never be scored, remembered,
    /// or dropped as part of the loadout.
    /// </summary>
    public static class PickUpAndHaulAdapter
    {
        private const string PackageId = "Mehni.PickUpAndHaul";
        private const string CompTypeName = "PickUpAndHaul.CompHauledToInventory";

        private static bool initialized;
        private static bool active;
        private static bool failed;
        private static Type compType;
        private static MethodInfo getHashSetMethod;

        public static bool Active
        {
            get
            {
                EnsureInitialized();
                return active;
            }
        }

        /// <summary>
        /// The items PUAH is currently hauling in this pawn's inventory. Null when PUAH
        /// is absent, the pawn has no memory comp, or the API is unavailable.
        /// </summary>
        public static HashSet<Thing> GetHauledItems(Pawn pawn)
        {
            if (!Active || failed || pawn == null || pawn.AllComps == null ||
                compType == null || getHashSetMethod == null)
            {
                return null;
            }

            for (int i = 0; i < pawn.AllComps.Count; i++)
            {
                ThingComp comp = pawn.AllComps[i];
                if (comp == null || !compType.IsInstanceOfType(comp))
                {
                    continue;
                }
                try
                {
                    return getHashSetMethod.Invoke(comp, null) as HashSet<Thing>;
                }
                catch (Exception exception)
                {
                    Disable("GetHashSet failed", exception);
                    return null;
                }
            }
            return null;
        }

        public static bool IsHauled(Pawn pawn, Thing thing)
        {
            if (thing == null)
            {
                return false;
            }
            HashSet<Thing> hauled = GetHauledItems(pawn);
            return hauled != null && hauled.Contains(thing);
        }

        private static void EnsureInitialized()
        {
            if (initialized)
            {
                return;
            }
            initialized = true;

            if (!IsModActive())
            {
                return;
            }

            compType = FindType(CompTypeName);
            if (compType == null)
            {
                Log.Warning("[Armory] Pick Up And Haul is loaded but " + CompTypeName +
                            " was not found; hauled items will be treated as carried.");
                return;
            }

            getHashSetMethod = compType.GetMethod(
                "GetHashSet",
                BindingFlags.Public | BindingFlags.Instance,
                null,
                Type.EmptyTypes,
                null);
            if (getHashSetMethod == null)
            {
                Log.Warning("[Armory] Pick Up And Haul is loaded but GetHashSet was not found; " +
                            "hauled items will be treated as carried.");
                return;
            }

            active = true;
        }

        private static bool IsModActive()
        {
            List<ModContentPack> mods = LoadedModManager.RunningModsListForReading;
            if (mods == null)
            {
                return false;
            }
            for (int i = 0; i < mods.Count; i++)
            {
                if (mods[i] != null &&
                    string.Equals(mods[i].PackageId, PackageId, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static Type FindType(string fullName)
        {
            Type type = Type.GetType(fullName + ", PickUpAndHaul", false);
            if (type != null)
            {
                return type;
            }

            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                try
                {
                    type = assemblies[i].GetType(fullName, false);
                }
                catch
                {
                    type = null;
                }
                if (type != null)
                {
                    return type;
                }
            }
            return null;
        }

        private static void Disable(string context, Exception exception)
        {
            if (!failed)
            {
                Log.Warning("[Armory] Pick Up And Haul " + context + " failed; " +
                            "hauled items will be treated as carried: " +
                            exception.GetType().Name + ": " + exception.Message);
            }
            failed = true;
            active = false;
        }
    }
}
