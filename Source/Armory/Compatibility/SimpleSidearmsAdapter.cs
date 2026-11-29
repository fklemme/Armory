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
    /// Reflection-based bridge to Simple Sidearms. There is deliberately no compile-time
    /// reference: Armory must load and run in a Core-only game, and must not break when
    /// Simple Sidearms changes its internals. Every entry point checks <see cref="Active"/>;
    /// any reflection failure disables the integration for the session.
    ///
    /// This file: binding (types, members, initialisation) and the per-colonist
    /// <see cref="PawnState"/> (forced states, preferences, primary mode).
    /// SimpleSidearmsAdapter.Rules.cs: read-only pickup/use rules and their explanations.
    /// SimpleSidearmsAdapter.Memory.cs: SS memory and the few SS calls that change state.
    /// </summary>
    public static partial class SimpleSidearmsAdapter
    {
        private const string PackageId = "PeteTimesSix.SimpleSidearms";
        private const string MemoryTypeName = "SimpleSidearms.rimworld.CompSidearmMemory";
        private const string StatCalculatorTypeName = "PeteTimesSix.SimpleSidearms.Utilities.StatCalculator";
        private const string WeaponAssignmentTypeName = "PeteTimesSix.SimpleSidearms.Utilities.WeaponAssingment";
        private const string ExtensionsTypeName = "PeteTimesSix.SimpleSidearms.Extensions";
        private const string PairTypeName = "SimpleSidearms.rimworld.ThingDefStuffDefPair";
        private const string SimpleSidearmsTypeName = "PeteTimesSix.SimpleSidearms.SimpleSidearms";

        /// <summary>SS state that matters for primary coexistence. Null when SS has no memory comp for the pawn.</summary>
        public sealed class PawnState
        {
            public bool ForcedUnarmed;

            public ThingDef ForcedWeaponDef;
            public ThingDef ForcedWeaponStuff;
            public string ForcedWeaponLabel;

            /// <summary>True when the pawn is marked "prefer unarmed" in Simple Sidearms.</summary>
            public bool PrefersUnarmed;

            /// <summary>Carried default-ranged / preferred-melee pair that SS will switch to.</summary>
            public ThingDef PreferredPairDef;
            public ThingDef PreferredPairStuff;
            public string PreferredPairLabel;
            public string PreferredPairReason;

            /// <summary>"always ranged", "always melee", "by best skill (ranged)", "chosen when generated", ...</summary>
            public string PrimaryModeLabel = "unknown";

            /// <summary>Effective preferred primary type. Null when Simple Sidearms has no opinion (chosen when generated).</summary>
            public bool? PreferredPrimaryIsRanged;

            /// <summary>True when the pawn carries a weapon of the preferred type, so SS would switch back.</summary>
            public bool CarriesPreferredPrimary;

            /// <summary>True when Armory must leave this pawn's primary alone.</summary>
            public bool AutomationVeto
            {
                get { return ForcedUnarmed || ForcedWeaponDef != null || PrefersUnarmed; }
            }

            public string VetoReason;

            public string Summary()
            {
                string text = "primary mode: " + PrimaryModeLabel;
                if (AutomationVeto)
                {
                    text += " | " + VetoReason;
                }
                else if (PreferredPairLabel != null)
                {
                    text += " | " + PreferredPairReason;
                }
                return text;
            }
        }

        private static bool initialized;
        private static bool active;
        private static bool failed;

        private static Type memoryType;
        private static Type statCalculatorType;
        private static Type extensionsType;

        private static MethodInfo getMemoryMethod;
        private static MethodInfo canPickupSidearmMethod;
        private static MethodInfo canUseSidearmMethod;
        private static MethodInfo dropSidearmMethod;
        private static MethodInfo equipFromInventoryMethod;
        private static MethodInfo informOfAddedPrimaryMethod;
        private static MethodInfo informOfAddedSidearmMethod;
        private static MethodInfo setRangedDefaultMethod;
        private static MethodInfo setMeleePreferredMethod;
        private static MethodInfo forgetSidearmMemoryMethod;
        private static MethodInfo isValidSidearmMethod;
        private static ConstructorInfo pairConstructor;
        private static MethodInfo skillPreferenceMethod;
        private static PropertyInfo settingsProperty;
        private static FieldInfo separateModesField;
        private static FieldInfo singleModeField;
        private static FieldInfo singleMeleeModeField;
        private static FieldInfo singleRangedModeField;
        private static FieldInfo singleRelativeField;
        private static FieldInfo singleMeleeRelativeField;
        private static FieldInfo singleRangedRelativeField;

        private static PropertyInfo forcedUnarmedProperty;
        private static PropertyInfo forcedWeaponProperty;
        private static PropertyInfo forcedUnarmedDraftedProperty;
        private static PropertyInfo forcedWeaponDraftedProperty;
        private static PropertyInfo preferredUnarmedProperty;
        private static PropertyInfo defaultRangedProperty;
        private static PropertyInfo preferredMeleeProperty;
        private static FieldInfo primaryModeField;

        private static FieldInfo pairThingField;
        private static FieldInfo pairStuffField;
        private static FieldInfo rememberedWeaponsField;

        public static bool Active
        {
            get
            {
                EnsureInitialized();
                return active;
            }
        }

        /// <summary>True when SS's sidearm allowance method resolved, so sidearm jobs can be validated.</summary>
        public static bool CanCheckSidearms
        {
            get
            {
                EnsureInitialized();
                return active && canPickupSidearmMethod != null;
            }
        }

        /// <summary>True when SS's own sidearm drop method resolved, so replacement can unmemorise cleanly.</summary>
        public static bool CanDropSidearms
        {
            get
            {
                EnsureInitialized();
                return active && dropSidearmMethod != null;
            }
        }

        /// <summary>
        /// True when SS's own "equip this carried weapon" helper resolved. Armory uses it only
        /// to put a planned hand weapon back after a sidearm was left in hand outside combat.
        /// </summary>
        public static bool CanEquipFromInventory
        {
            get
            {
                EnsureInitialized();
                return active && equipFromInventoryMethod != null;
            }
        }

        /// <summary>
        /// True when Armory can align SS's default ranged / preferred melee weapon with the
        /// planned hand through SS's own memory methods.
        /// </summary>
        public static bool CanAlignHand
        {
            get
            {
                EnsureInitialized();
                return active && pairConstructor != null &&
                       informOfAddedPrimaryMethod != null &&
                       setRangedDefaultMethod != null &&
                       setMeleePreferredMethod != null &&
                       defaultRangedProperty != null && preferredMeleeProperty != null;
            }
        }

        /// <summary>
        /// True when Armory can add a carried sidearm back to SS's remembered list
        /// without equipping or dropping it.
        /// </summary>
        public static bool CanRememberSidearm
        {
            get
            {
                EnsureInitialized();
                return active && informOfAddedSidearmMethod != null;
            }
        }

        /// <summary>True when SS's single-weapon sidearm rule resolved.</summary>
        public static bool CanCheckSidearmType
        {
            get
            {
                EnsureInitialized();
                return active && isValidSidearmMethod != null;
            }
        }

        /// <summary>
        /// True when Armory can remove a stale remembered sidearm without dropping the
        /// item. Used to stop SS from treating drugs or other non-weapons as sidearms.
        /// </summary>
        public static bool CanForgetSidearmMemory
        {
            get
            {
                EnsureInitialized();
                return active && forgetSidearmMemoryMethod != null && pairConstructor != null;
            }
        }

        /// <summary>True when SS's per-instance sidearm usability rule resolved.</summary>
        public static bool CanCheckSidearmUse
        {
            get
            {
                EnsureInitialized();
                return active && canUseSidearmMethod != null;
            }
        }

        /// <summary>
        /// True when SS's relative-weight limit fields resolved. SS's `isValidSidearm`
        /// helper does not implement RelativeWeight, so Armory must check it separately.
        /// </summary>
        public static bool CanCheckRelativeLimits
        {
            get
            {
                EnsureInitialized();
                return active && settingsProperty != null && separateModesField != null &&
                       singleModeField != null && singleMeleeModeField != null &&
                       singleRangedModeField != null && singleRelativeField != null &&
                       singleMeleeRelativeField != null && singleRangedRelativeField != null;
            }
        }

        /// <summary>Player setting; defaults to on so Armory never silently fights Simple Sidearms.</summary>
        public static bool RespectEnabled
        {
            get { return ArmoryMod.Settings == null || ArmoryMod.Settings.respectSimpleSidearms; }
        }

        private static object GetMemoryComp(Pawn pawn)
        {
            if (!Active || failed || pawn == null || pawn.RaceProps == null ||
                !pawn.RaceProps.Humanlike || getMemoryMethod == null)
            {
                return null;
            }
            try
            {
                return getMemoryMethod.Invoke(null, new object[] { pawn, true });
            }
            catch (Exception exception)
            {
                Disable("GetMemoryCompForPawn failed", exception);
                return null;
            }
        }

        /// <summary>Reads the pawn's Simple Sidearms memory. Returns null when the comp is absent.</summary>
        public static PawnState GetState(Pawn pawn)
        {
            object comp = GetMemoryComp(pawn);
            if (comp == null)
            {
                return null;
            }

            try
            {
                PawnState state = new PawnState();

                bool forcedUnarmed = ReadBool(forcedUnarmedProperty, comp);
                bool forcedUnarmedDrafted = ReadBool(forcedUnarmedDraftedProperty, comp);
                object forcedWeapon = ReadPair(forcedWeaponProperty, comp);
                object forcedWeaponDrafted = ReadPair(forcedWeaponDraftedProperty, comp);

                // Mirrors Simple Sidearms' own precedence: drafted unarmed, drafted weapon,
                // then the normal forced unarmed / forced weapon state.
                object chosenPair = null;
                if (pawn.Drafted && forcedUnarmedDrafted)
                {
                    state.ForcedUnarmed = true;
                }
                else if (pawn.Drafted && forcedWeaponDrafted != null)
                {
                    chosenPair = forcedWeaponDrafted;
                }
                else if (forcedUnarmed)
                {
                    state.ForcedUnarmed = true;
                }
                else if (forcedWeapon != null)
                {
                    chosenPair = forcedWeapon;
                }

                if (chosenPair != null)
                {
                    ThingDef def = pairThingField == null ? null : pairThingField.GetValue(chosenPair) as ThingDef;
                    ThingDef stuff = pairStuffField == null ? null : pairStuffField.GetValue(chosenPair) as ThingDef;
                    if (def != null)
                    {
                        state.ForcedWeaponDef = def;
                        state.ForcedWeaponStuff = stuff;
                        state.ForcedWeaponLabel = PairLabel(def, stuff);
                    }
                }

                state.VetoReason = state.ForcedUnarmed
                    ? "Forced unarmed"
                    : state.ForcedWeaponDef != null
                        ? "Forced weapon: " + state.ForcedWeaponLabel
                        : null;

                state.PrefersUnarmed = ReadBool(preferredUnarmedProperty, comp);
                if (state.PrefersUnarmed && state.VetoReason == null)
                {
                    state.VetoReason = "Prefers unarmed";
                }

                ResolvePrimaryMode(pawn, comp, state);

                // SS enforces the carried default ranged / preferred melee weapon when its
                // mode selects that role. Respect the pair instead of fighting it.
                if (!state.AutomationVeto && state.PreferredPrimaryIsRanged.HasValue)
                {
                    object preferredPair = state.PreferredPrimaryIsRanged.Value
                        ? ReadPair(defaultRangedProperty, comp)
                        : ReadPair(preferredMeleeProperty, comp);
                    if (preferredPair != null)
                    {
                        ThingDef def = pairThingField == null ? null : pairThingField.GetValue(preferredPair) as ThingDef;
                        ThingDef stuff = pairStuffField == null ? null : pairStuffField.GetValue(preferredPair) as ThingDef;
                        if (def != null && CarriesPair(pawn, def, stuff))
                        {
                            state.PreferredPairDef = def;
                            state.PreferredPairStuff = stuff;
                            state.PreferredPairLabel = PairLabel(def, stuff);
                            state.PreferredPairReason = state.PreferredPrimaryIsRanged.Value
                                ? "Default ranged weapon: " + state.PreferredPairLabel + " (carried)"
                                : "Preferred melee weapon: " + state.PreferredPairLabel + " (carried)";
                        }
                    }
                }

                return state;
            }
            catch (Exception exception)
            {
                Disable("reading CompSidearmMemory failed", exception);
                return null;
            }
        }

        private static readonly Reason CheckFailed =
            new Reason(ReasonCode.SimpleSidearmsUnavailable, "Simple Sidearms check failed");

        private static void ResolvePrimaryMode(Pawn pawn, object comp, PawnState state)
        {
            if (primaryModeField == null)
            {
                return;
            }

            int mode = Convert.ToInt32(primaryModeField.GetValue(comp));
            switch (mode)
            {
                case 0: // Ranged
                    state.PrimaryModeLabel = "always ranged";
                    state.PreferredPrimaryIsRanged = true;
                    break;
                case 1: // Melee
                    state.PrimaryModeLabel = "always melee";
                    state.PreferredPrimaryIsRanged = false;
                    break;
                case 2: // BySkill: Simple Sidearms resolves this per pawn at runtime
                    int preference = ReadSkillPreference(pawn);
                    if (preference == 0)
                    {
                        state.PrimaryModeLabel = "by best skill (ranged)";
                        state.PreferredPrimaryIsRanged = true;
                    }
                    else if (preference == 1)
                    {
                        state.PrimaryModeLabel = "by best skill (melee)";
                        state.PreferredPrimaryIsRanged = false;
                    }
                    else
                    {
                        state.PrimaryModeLabel = "by best skill";
                    }
                    break;
                case 3: // ByGenerated: no stable preference to respect
                    state.PrimaryModeLabel = "chosen when generated";
                    break;
                default:
                    state.PrimaryModeLabel = "unknown";
                    break;
            }

            if (state.PreferredPrimaryIsRanged.HasValue)
            {
                state.CarriesPreferredPrimary = CarriesType(pawn, state.PreferredPrimaryIsRanged.Value);
            }
        }

        private static int ReadSkillPreference(Pawn pawn)
        {
            if (skillPreferenceMethod == null)
            {
                return -1;
            }
            try
            {
                return Convert.ToInt32(skillPreferenceMethod.Invoke(null, new object[] { pawn }));
            }
            catch (Exception exception)
            {
                Disable("getSkillWeaponPreference failed", exception);
                return -1;
            }
        }

        private static bool CarriesType(Pawn pawn, bool ranged)
        {
            if (pawn == null)
            {
                return false;
            }
            if (pawn.equipment != null && pawn.equipment.Primary != null &&
                MatchesPrimaryType(pawn.equipment.Primary.def, ranged))
            {
                return true;
            }
            if (PickUpAndHaulAdapter.CargoStateUnknown(pawn))
            {
                return false;
            }
            if (pawn.inventory != null && pawn.inventory.innerContainer != null)
            {
                for (int i = 0; i < pawn.inventory.innerContainer.Count; i++)
                {
                    ThingWithComps weapon = pawn.inventory.innerContainer[i] as ThingWithComps;
                    if (weapon != null && !PickUpAndHaulAdapter.IsHauled(pawn, weapon) &&
                        MatchesPrimaryType(weapon.def, ranged))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool Matches(ThingWithComps weapon, ThingDef def, ThingDef stuff)
        {
            return weapon.def == def && weapon.Stuff == stuff;
        }

        private static bool PairMatches(object pair, ThingWithComps weapon)
        {
            if (pair == null || weapon == null || pairThingField == null)
            {
                return false;
            }
            ThingDef def = pairThingField.GetValue(pair) as ThingDef;
            ThingDef stuff = pairStuffField == null
                ? null
                : pairStuffField.GetValue(pair) as ThingDef;
            return def == weapon.def && stuff == weapon.Stuff;
        }

        private static bool CarriesPair(Pawn pawn, ThingDef def, ThingDef stuff)
        {
            if (pawn == null)
            {
                return false;
            }
            if (pawn.equipment != null && pawn.equipment.Primary != null &&
                Matches(pawn.equipment.Primary, def, stuff))
            {
                return true;
            }
            if (PickUpAndHaulAdapter.CargoStateUnknown(pawn))
            {
                return false;
            }
            if (pawn.inventory != null && pawn.inventory.innerContainer != null)
            {
                for (int i = 0; i < pawn.inventory.innerContainer.Count; i++)
                {
                    ThingWithComps weapon = pawn.inventory.innerContainer[i] as ThingWithComps;
                    if (weapon != null && !PickUpAndHaulAdapter.IsHauled(pawn, weapon) &&
                        Matches(weapon, def, stuff))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>True when the weapon counts as Simple Sidearms' preferred primary type.</summary>
        public static bool MatchesPrimaryType(ThingDef def, bool ranged)
        {
            if (def == null)
            {
                return false;
            }
            if (ranged)
            {
                return def.IsRangedWeapon;
            }
            // Simple Sidearms counts ranged weapons with a melee tool as melee-capable.
            return def.IsMeleeWeapon || def.IsWeapon && def.tools != null && def.tools.Count > 0;
        }

        private static string PairLabel(ThingDef def, ThingDef stuff)
        {
            string label = stuff != null ? stuff.LabelAsStuff + " " + def.label : def.label;
            return GenText.CapitalizeFirst(label);
        }

        private static bool ReadBool(PropertyInfo property, object instance)
        {
            return property != null && (bool)property.GetValue(instance, null);
        }

        private static object ReadPair(PropertyInfo property, object instance)
        {
            return property == null ? null : property.GetValue(instance, null);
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

            try
            {
                memoryType = FindType(MemoryTypeName);
                if (memoryType == null)
                {
                    Log.Warning("[Armory] Simple Sidearms is loaded but " + MemoryTypeName +
                                " was not found; coexistence is disabled.");
                    return;
                }

                getMemoryMethod = memoryType.GetMethod(
                    "GetMemoryCompForPawn",
                    BindingFlags.Public | BindingFlags.Static,
                    null,
                    new[] { typeof(Pawn), typeof(bool) },
                    null);
                forcedUnarmedProperty = memoryType.GetProperty("ForcedUnarmed");
                forcedWeaponProperty = memoryType.GetProperty("ForcedWeapon");
                forcedUnarmedDraftedProperty = memoryType.GetProperty("ForcedUnarmedWhileDrafted");
                forcedWeaponDraftedProperty = memoryType.GetProperty("ForcedWeaponWhileDrafted");
                preferredUnarmedProperty = memoryType.GetProperty("PreferredUnarmed");
                defaultRangedProperty = memoryType.GetProperty("DefaultRangedWeapon");
                preferredMeleeProperty = memoryType.GetProperty("PreferredMeleeWeapon");
                primaryModeField = memoryType.GetField("primaryWeaponMode");

                Type nullablePair = forcedWeaponProperty == null ? null : forcedWeaponProperty.PropertyType;
                Type pairType = nullablePair == null ? null : Nullable.GetUnderlyingType(nullablePair) ?? nullablePair;
                if (pairType != null)
                {
                    pairThingField = pairType.GetField("thing");
                    pairStuffField = pairType.GetField("stuff");
                }
                rememberedWeaponsField = memoryType.GetField("rememberedWeapons");

                statCalculatorType = FindType(StatCalculatorTypeName);
                if (statCalculatorType != null)
                {
                    canPickupSidearmMethod = statCalculatorType.GetMethod(
                        "CanPickupSidearmInstance",
                        BindingFlags.Public | BindingFlags.Static,
                        null,
                        new[] { typeof(ThingWithComps), typeof(Pawn), typeof(string).MakeByRefType() },
                        null);
                    canUseSidearmMethod = statCalculatorType.GetMethod(
                        "canUseSidearmInstance",
                        BindingFlags.Public | BindingFlags.Static,
                        null,
                        new[] { typeof(ThingWithComps), typeof(Pawn), typeof(string).MakeByRefType() },
                        null);
                }

                Type sidearmPairType = FindType(PairTypeName);
                if (sidearmPairType != null)
                {
                    pairConstructor = sidearmPairType.GetConstructor(new[] { typeof(ThingDef), typeof(ThingDef) });
                    if (pairConstructor != null)
                    {
                        informOfAddedPrimaryMethod = memoryType.GetMethod(
                            "InformOfAddedPrimary",
                            BindingFlags.Public | BindingFlags.Instance,
                            null,
                            new[] { typeof(Thing) },
                            null);
                        informOfAddedSidearmMethod = memoryType.GetMethod(
                            "InformOfAddedSidearm",
                            BindingFlags.Public | BindingFlags.Instance,
                            null,
                            new[] { typeof(Thing) },
                            null);
                        setRangedDefaultMethod = memoryType.GetMethod(
                            "SetRangedWeaponTypeAsDefault",
                            BindingFlags.Public | BindingFlags.Instance,
                            null,
                            new[] { sidearmPairType },
                            null);
                        setMeleePreferredMethod = memoryType.GetMethod(
                            "SetMeleeWeaponTypeAsPreferred",
                            BindingFlags.Public | BindingFlags.Instance,
                            null,
                            new[] { sidearmPairType },
                            null);
                        forgetSidearmMemoryMethod = memoryType.GetMethod(
                            "ForgetSidearmMemory",
                            BindingFlags.Public | BindingFlags.Instance,
                            null,
                            new[] { sidearmPairType },
                            null);
                    }
                    if (statCalculatorType != null && pairConstructor != null)
                    {
                        isValidSidearmMethod = statCalculatorType.GetMethod(
                            "isValidSidearm",
                            BindingFlags.Public | BindingFlags.Static,
                            null,
                            new[] { sidearmPairType, typeof(string).MakeByRefType() },
                            null);
                    }
                }

                Type weaponAssignmentType = FindType(WeaponAssignmentTypeName);
                if (weaponAssignmentType != null)
                {
                    dropSidearmMethod = weaponAssignmentType.GetMethod(
                        "DropSidearm",
                        BindingFlags.Public | BindingFlags.Static,
                        null,
                        new[] { typeof(Pawn), typeof(ThingWithComps), typeof(bool), typeof(bool) },
                        null);
                    equipFromInventoryMethod = weaponAssignmentType.GetMethod(
                        "equipSpecificWeaponFromInventory",
                        BindingFlags.Public | BindingFlags.Static,
                        null,
                        new[] { typeof(Pawn), typeof(ThingWithComps), typeof(bool), typeof(bool) },
                        null);
                }

                extensionsType = FindType(ExtensionsTypeName);
                if (extensionsType != null)
                {
                    skillPreferenceMethod = extensionsType.GetMethod(
                        "getSkillWeaponPreference",
                        BindingFlags.Public | BindingFlags.Static,
                        null,
                        new[] { typeof(Pawn) },
                        null);
                }

                Type modType = FindType(SimpleSidearmsTypeName);
                if (modType != null)
                {
                    settingsProperty = modType.GetProperty("Settings",
                        BindingFlags.Public | BindingFlags.Static);
                    if (settingsProperty != null)
                    {
                        Type settingsType = settingsProperty.PropertyType;
                        separateModesField = settingsType.GetField(
                            "SeparateModes",
                            BindingFlags.Public | BindingFlags.Instance);
                        singleModeField = settingsType.GetField(
                            "LimitModeSingle",
                            BindingFlags.Public | BindingFlags.Instance);
                        singleMeleeModeField = settingsType.GetField(
                            "LimitModeSingleMelee",
                            BindingFlags.Public | BindingFlags.Instance);
                        singleRangedModeField = settingsType.GetField(
                            "LimitModeSingleRanged",
                            BindingFlags.Public | BindingFlags.Instance);
                        singleRelativeField = settingsType.GetField(
                            "LimitModeSingle_RelativeMass",
                            BindingFlags.Public | BindingFlags.Instance);
                        singleMeleeRelativeField = settingsType.GetField(
                            "LimitModeSingleMelee_RelativeMass",
                            BindingFlags.Public | BindingFlags.Instance);
                        singleRangedRelativeField = settingsType.GetField(
                            "LimitModeSingleRanged_RelativeMass",
                            BindingFlags.Public | BindingFlags.Instance);
                    }
                }

                bool usable = getMemoryMethod != null && forcedUnarmedProperty != null &&
                              forcedWeaponProperty != null && forcedUnarmedDraftedProperty != null &&
                              forcedWeaponDraftedProperty != null && pairThingField != null &&
                              pairStuffField != null;
                if (!usable)
                {
                    Log.Warning("[Armory] Simple Sidearms was found, but its memory API does not match " +
                                "this version; coexistence is disabled.");
                    return;
                }

                active = true;
                if (ArmoryMod.Settings != null && ArmoryMod.Settings.debugLogging)
                {
                    Log.Message("[Armory] Simple Sidearms integration active (reflection; " +
                                "forced states, preferences, and primary mode respected).");
                }
            }
            catch (Exception exception)
            {
                Disable("initialization failed", exception);
            }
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
            Type type = Type.GetType(fullName + ", SimpleSidearms", false);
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

        /// <summary>
        /// Clears runtime failure latches when a new game is constructed, so one
        /// transient exception does not disable the integration for every later save.
        /// Initialization reruns lazily on the next use.
        /// </summary>
        public static void ResetRuntimeFailures()
        {
            if (!failed)
            {
                return;
            }
            failed = false;
            active = false;
            initialized = false;
        }

        private static void Disable(string context, Exception exception)
        {
            if (failed)
            {
                return;
            }
            failed = true;
            active = false;
            Log.Warning("[Armory] Simple Sidearms integration disabled: " + context + ": " +
                        exception.GetType().Name + ": " + exception.Message);
        }
    }
}
