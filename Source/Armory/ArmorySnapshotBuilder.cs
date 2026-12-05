using System;
using System.Collections.Generic;
using Armory.Compatibility;
using RimWorld;
using UnityEngine;
using Verse;

namespace Armory
{
    /// <summary>
    /// Builds one snapshot of a map: colonists with their ranked candidates, loose weapons and
    /// (lazily, for the Upgrades tab) the upgrade list. Parts: .Incremental (the time-sliced
    /// build), .Sidearms (sidearm analysis), .Upgrades (the Upgrades list).
    /// </summary>
    public static partial class ArmorySnapshotBuilder
    {
        public static ArmorySnapshot Build(Map map)
        {
            SnapshotBuildJob job = new SnapshotBuildJob(map);
            while (!job.Step(float.MaxValue))
            {
            }
            return job.Snapshot;
        }

        /// <summary>
        /// Wood and other resources inherit ResourceVerbBase and therefore count as weapons to
        /// the vanilla thing group. Keep only actual weapons, not stuffable resources.
        /// </summary>
        private static bool IsRealWeapon(ThingWithComps weapon)
        {
            return weapon != null && weapon.Spawned && WeaponFilter.IsWeaponDef(weapon.def);
        }

        private static string DescribeUnavailable(Pawn pawn, Map map)
        {
            if (pawn == null || pawn.Spawned)
            {
                return null;
            }

            if (pawn.CarriedBy != null)
            {
                return "Carried by " + pawn.CarriedBy.LabelShort;
            }

            // A pod stores its occupant in a ThingOwner owned by a ThingComp, so walk
            // ThingOwner -> comp -> parent building instead of only checking ParentHolder.
            IThingHolder holder = pawn.ParentHolder;
            for (int depth = 0; depth < 8 && holder != null; depth++)
            {
                Building building = holder as Building;
                if (building != null)
                {
                    return DescribeBuilding(building);
                }

                ThingComp comp = holder as ThingComp;
                if (comp != null)
                {
                    holder = comp.parent as IThingHolder;
                    continue;
                }

                ThingOwner owner = holder as ThingOwner;
                if (owner != null)
                {
                    holder = owner.Owner;
                    continue;
                }

                break;
            }

            // Some despawned pawns have no usable ParentHolder. Search player buildings
            // and their comps for the pawn so pod/casket labels still work.
            if (map != null)
            {
                List<Building> buildings = map.listerBuildings.allBuildingsColonist;
                for (int i = 0; i < buildings.Count; i++)
                {
                    Building building = buildings[i];
                    if (building == null)
                    {
                        continue;
                    }

                    IThingHolder buildingHolder = building as IThingHolder;
                    if (buildingHolder != null && Holds(buildingHolder.GetDirectlyHeldThings(), pawn))
                    {
                        return DescribeBuilding(building);
                    }

                    List<ThingComp> comps = building.AllComps;
                    for (int j = 0; j < comps.Count; j++)
                    {
                        IThingHolder compHolder = comps[j] as IThingHolder;
                        if (compHolder != null && Holds(compHolder.GetDirectlyHeldThings(), pawn))
                        {
                            return DescribeBuilding(building);
                        }
                    }
                }
            }

            return "Not on the map";
        }

        private static bool Holds(ThingOwner owner, Thing thing)
        {
            if (owner == null)
            {
                return false;
            }
            for (int i = 0; i < owner.Count; i++)
            {
                if (owner[i] == thing)
                {
                    return true;
                }
            }
            return false;
        }

        private static string DescribeBuilding(Building building)
        {
            string label = building != null && building.def != null ? building.def.label : null;
            return string.IsNullOrEmpty(label) ? "In a building" : "In a " + label;
        }

        private static PawnAnalysis AnalyzePawn(Map map, Pawn pawn, List<WeaponInfo> weapons, Dictionary<int, float> powerCache)
        {
            PawnAnalysis analysis = new PawnAnalysis
            {
                Pawn = pawn,
                Current = pawn.equipment == null ? null : pawn.equipment.Primary,
                UnavailableReason = DescribeUnavailable(pawn, map)
            };

            PawnFitContext context = PawnFitContext.Create(pawn);
            analysis.CombatRole = context.CombatRole;
            analysis.PreferredRange = context.PreferredRange;
            analysis.RoleOverridden = context.RoleOverridden;
            analysis.CombatRoleSource = context.CombatRoleSource;
            analysis.HandTypeOverride = ArmoryGameComponent.GetHandTypeOverride(pawn);
            CollectSidearms(analysis, context);

            if (CanUseLogicalHand(pawn, analysis.Current))
            {
                analysis.CurrentScore = analysis.CachedScore(context, analysis.Current);
            }

            analysis.SidearmState = SimpleSidearmsAdapter.GetState(pawn);
            if (pawn.equipment != null && pawn.equipment.bondedWeapon != null &&
                pawn.equipment.Primary == pawn.equipment.bondedWeapon)
            {
                analysis.HandLocked = true;
                analysis.HandLockReason = "bonded persona weapon";
            }
            ResolveRole(analysis, context);
            analysis.HandTypeMismatch = !analysis.HandTypeFromSimpleSidearms &&
                analysis.Current != null && analysis.Current.def != null &&
                (analysis.Current.def.IsRangedWeapon || analysis.Current.def.IsMeleeWeapon) &&
                !analysis.IsHandType(analysis.Current.def);
            if (analysis.SidearmState != null)
            {
                ResolveBestCarriedSidearmOne(analysis, context);
            }
            analysis.RangedHand = RangedHandFor(analysis, context);
            analysis.LogicalHand = LogicalHandFor(analysis, context);
            if (analysis.LogicalHand != null)
            {
                analysis.LogicalHandScore = analysis.CachedScore(
                    context, analysis.LogicalHand);
            }
            ThingWithComps plannedHand = analysis.LogicalHand;
            analysis.PlannedHandRemembered = plannedHand == null ||
                !SimpleSidearmsAdapter.Active ||
                SimpleSidearmsAdapter.IsRemembered(analysis.Pawn, plannedHand);
            analysis.CurrentSidearmRemembered = analysis.Current == null ||
                !SimpleSidearmsAdapter.Active ||
                SimpleSidearmsAdapter.IsRemembered(analysis.Pawn, analysis.Current);
            if (analysis.SidearmState != null)
            {
                ResolveBestCarriedSidearmTwo(analysis, context);
                ResolveDrawnSidearm(analysis);
            }

            for (int i = 0; i < weapons.Count; i++)
            {
                WeaponInfo info = weapons[i];
                if (info.Thing == analysis.Current ||
                    Eligibility.IsWorkTool(info.Thing.def))
                {
                    continue;
                }
                if (!analysis.IsHandType(info.Thing.def))
                {
                    // The other type belongs in the Sidearm 1 slot, not the hand ranking.
                    continue;
                }

                Reason reason;
                bool hard;
                bool eligible;
                if (analysis.Available)
                {
                    eligible = Eligibility.Check(pawn, info.Thing, false, out reason, out hard);
                }
                else
                {
                    // Still rank preferences for reference, but nothing can be equipped
                    // while the pawn is in a pod or otherwise off the map.
                    reason = new Reason(ReasonCode.PawnUnavailable, analysis.UnavailableReason);
                    hard = false;
                    eligible = false;
                }

                Candidate candidate = new Candidate
                {
                    Weapon = info,
                    Score = analysis.CachedScore(context, info.Thing),
                    Blocker = reason,
                    Hard = hard,
                    Ledger = null
                };

                if (hard)
                {
                    analysis.Incompatible.Add(candidate);
                }
                else
                {
                    analysis.Ranked.Add(candidate);
                }
            }

            analysis.Ranked.Sort((a, b) => b.Score.CompareTo(a.Score));
            analysis.Incompatible.Sort((a, b) => b.Score.CompareTo(a.Score));
            BuildSidearmCandidates(analysis, context, weapons, powerCache);
            return analysis;
        }

        /// <summary>
        /// Resolves the hand slot type. Simple Sidearms' per-pawn primary mode wins when
        /// it is active and respected; otherwise Armory derives a type from the player's
        /// override, a bonded weapon, a ranged-blocking shield, Brawler, passion, and
        /// finally skill. Ranged is the default when no signal prefers melee.
        /// </summary>
        private static void ResolveRole(PawnAnalysis analysis, PawnFitContext context)
        {
            if (SimpleSidearmsAdapter.Active && SimpleSidearmsAdapter.RespectEnabled)
            {
                analysis.HandTypeFromSimpleSidearms = true;
                if (analysis.SidearmState != null &&
                    analysis.SidearmState.PreferredPrimaryIsRanged.HasValue)
                {
                    SetHandType(analysis, analysis.SidearmState.PreferredPrimaryIsRanged.Value,
                        "Simple Sidearms mode");
                    return;
                }

                if (analysis.Current != null && analysis.Current.def != null)
                {
                    if (analysis.Current.def.IsRangedWeapon)
                    {
                        SetHandType(analysis, true, "from current weapon");
                        return;
                    }
                    if (analysis.Current.def.IsMeleeWeapon)
                    {
                        SetHandType(analysis, false, "from current weapon");
                        return;
                    }
                }

                ResolveAutomaticHandType(analysis, context);
                return;
            }

            analysis.HandTypeFromSimpleSidearms = false;
            ResolveAutomaticHandType(analysis, context);
        }

        private const int MeleeSkillMargin = 3;

        /// <summary>
        /// No-SS hand type. Explicit player choice wins, then hard constraints (bonded
        /// weapon, shield belt), then Brawler, passion, and skill. Passion is deliberately
        /// checked before skill; a clearly better melee skill must beat Shooting by
        /// <see cref="MeleeSkillMargin"/> levels so close skills keep the ranged default.
        /// </summary>
        private static void ResolveAutomaticHandType(PawnAnalysis analysis, PawnFitContext context)
        {
            if (analysis.HandTypeOverride == HandType.Ranged)
            {
                SetHandType(analysis, true, "manual primary type");
                return;
            }
            if (analysis.HandTypeOverride == HandType.Melee)
            {
                SetHandType(analysis, false, "manual primary type");
                return;
            }

            if (analysis.HandLocked && analysis.Current != null && analysis.Current.def != null)
            {
                if (analysis.Current.def.IsRangedWeapon)
                {
                    SetHandType(analysis, true, "bonded weapon");
                    return;
                }
                if (analysis.Current.def.IsMeleeWeapon)
                {
                    SetHandType(analysis, false, "bonded weapon");
                    return;
                }
            }

            if (context.RangedBlockingShield)
            {
                SetHandType(analysis, false, "shield belt");
                return;
            }

            if (context.Brawler)
            {
                SetHandType(analysis, false, "Brawler");
                return;
            }

            if ((int)context.ShootingPassion > (int)context.MeleePassion)
            {
                SetHandType(analysis, true, "shooting passion");
                return;
            }
            if ((int)context.MeleePassion > (int)context.ShootingPassion)
            {
                SetHandType(analysis, false, "melee passion");
                return;
            }

            if (context.Melee >= context.Shooting + MeleeSkillMargin)
            {
                SetHandType(analysis, false, "melee skill");
                return;
            }

            SetHandType(analysis, true, context.Shooting > context.Melee
                ? "shooting skill"
                : "ranged default");
        }

        private static void SetHandType(PawnAnalysis analysis, bool ranged, string source)
        {
            analysis.RoleIsRanged = ranged;
            analysis.RoleSource = source;
        }

        private static int CompareColonistOrder(PawnAnalysis a, PawnAnalysis b)
        {
            // displayOrder is the colonist-bar order. Vanilla assigns it when a
            // pawn first appears there, which defaults to join order, and updates
            // it when the player drags portraits. Pawns that have not been
            // processed by the bar yet fall back to join tick.
            int order = DisplayOrderOf(a.Pawn).CompareTo(DisplayOrderOf(b.Pawn));
            if (order != 0)
            {
                return order;
            }

            int joined = JoinTickOf(a.Pawn).CompareTo(JoinTickOf(b.Pawn));
            if (joined != 0)
            {
                return joined;
            }

            return string.Compare(a.Pawn.LabelShort, b.Pawn.LabelShort, StringComparison.OrdinalIgnoreCase);
        }

        private static int DisplayOrderOf(Pawn pawn)
        {
            if (pawn.playerSettings == null || pawn.playerSettings.displayOrder == -9999999)
            {
                return int.MaxValue;
            }
            return pawn.playerSettings.displayOrder;
        }

        private static int JoinTickOf(Pawn pawn)
        {
            return pawn.playerSettings == null ? 0 : pawn.playerSettings.joinTick;
        }

        private static string LabelOf(ThingWithComps thing)
        {
            return thing == null ? "nothing" : thing.LabelCap;
        }
    }
}
