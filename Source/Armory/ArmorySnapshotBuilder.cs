using System;
using System.Collections.Generic;
using Armory.Compatibility;
using RimWorld;
using UnityEngine;
using Verse;

namespace Armory
{
    /// <summary>Builds one immutable snapshot of pawns, weapons, and demand for a map.</summary>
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
                ResolveBestCarriedBackup(analysis, context);
            }

            // Simple Sidearms has an explicit hand role. Use SS's own QuickSwitch choice
            // among carried weapons as the hand baseline; do not assume the best carried
            // weapon by Armory's score, because SS may skip it (manual use, dangerous,
            // EMP, role) and Armory would then block a valid upgrade.
            if (analysis.HandTypeFromSimpleSidearms && analysis.SidearmState != null)
            {
                ResolveBestCarriedHand(analysis, context, powerCache);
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

                string reason;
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
                    reason = analysis.UnavailableReason;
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

            if (analysis.Available)
            {
                bool hard;
                analysis.AutomationNote = ArmoryPlanner.GetAutomationNote(
                    pawn, map, ArmoryMod.Settings, Find.TickManager.TicksGame, out hard);
                if (analysis.CombatSidearmDraw && !string.IsNullOrEmpty(analysis.AutomationNote) &&
                    analysis.AutomationNote.StartsWith("manual"))
                {
                    analysis.AutomationNote = null;
                    hard = false;
                }
                analysis.AutomationBlocked = hard;
            }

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
                SetHandType(analysis, true, "manual hand type");
                return;
            }
            if (analysis.HandTypeOverride == HandType.Melee)
            {
                SetHandType(analysis, false, "manual hand type");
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

        private static void ResolveBestCarriedHand(PawnAnalysis analysis, PawnFitContext context,
            Dictionary<int, float> powerCache)
        {
            bool ranged = analysis.RoleIsRanged.Value;
            ThingWithComps ssChoice = SimpleSidearmsAdapter.GetPreferredCarriedPrimary(analysis.Pawn, ranged);
            if (ssChoice != null && analysis.CarriedWeapons.Contains(ssChoice))
            {
                // SS searches raw inventory, including PUAH cargo and items Armory
                // excludes. Only a member of the filtered carried set is a baseline.
                if (ssChoice != analysis.Current)
                {
                    ConsiderCarried(analysis, context, ssChoice);
                }
                return;
            }

            if (SimpleSidearmsAdapter.PreferredPrimaryCheckFailed)
            {
                // Reflection failed; fall back to the best weapon already in the pawn's
                // possession so the plan does not stall, but keep the once-only warning.
                ConsiderCarried(analysis, context, analysis.Current);
                for (int i = 0; i < analysis.Sidearms.Count; i++)
                {
                    ConsiderCarried(analysis, context, analysis.Sidearms[i]);
                }
                return;
            }

            // SS would not switch to any carried weapon. The equipped role-type weapon is
            // still the baseline; a carried weapon SS skips (manual use, dangerous, EMP)
            // must not block an upgrade.
            if (analysis.Current != null && analysis.IsHandType(analysis.Current.def))
            {
                ConsiderCarried(analysis, context, analysis.Current);
            }
        }

        private static void ResolveBestCarriedBackup(PawnAnalysis analysis,
            PawnFitContext context)
        {
            for (int i = 0; i < analysis.CarriedWeapons.Count; i++)
            {
                ThingWithComps weapon = analysis.CarriedWeapons[i];
                if (weapon == null || !analysis.IsBackupType(weapon.def) ||
                    !IsUsableAsBackup(weapon))
                {
                    continue;
                }
                string reason;
                bool hard;
                if (!Eligibility.CanUseCarriedWeapon(analysis.Pawn, weapon, out reason, out hard))
                {
                    continue;
                }
                float score = analysis.CachedScore(context, weapon);
                if (score > analysis.BestCarriedBackupScore)
                {
                    analysis.BestCarriedBackupScore = score;
                    analysis.BestCarriedBackup = weapon;
                }
            }
        }

        private static void ResolveBestCarriedSidearmTwo(PawnAnalysis analysis,
            PawnFitContext context)
        {
            ThingWithComps excluded = analysis.RoleIsRanged == true
                ? analysis.RangedHand
                : analysis.BestCarriedBackup;
            SidearmCoverageModel coverage = new SidearmCoverageModel();
            coverage.AddBaseline(context, analysis.RangedHand);
            coverage.AddBaseline(context, analysis.BestCarriedBackup);
            List<SidearmCandidate> evaluated = new List<SidearmCandidate>();

            for (int i = 0; i < analysis.CarriedWeapons.Count; i++)
            {
                ThingWithComps weapon = analysis.CarriedWeapons[i];
                if (weapon == null || weapon == excluded ||
                    !analysis.IsSidearmTwoType(weapon.def) || !IsUsableAsBackup(weapon))
                {
                    continue;
                }
                string reason;
                bool hard;
                if (!Eligibility.CanUseCarriedWeapon(analysis.Pawn, weapon, out reason, out hard))
                {
                    continue;
                }

                SidearmCandidate candidate = new SidearmCandidate
                {
                    Weapon = new WeaponInfo { Thing = weapon, Label = weapon.LabelCap },
                    Slot = WeaponSlot.Sidearm2,
                    Score = analysis.CachedScore(context, weapon),
                    AlreadyCarried = true
                };
                coverage.AddCandidate(context, candidate, weapon);
                evaluated.Add(candidate);
            }
            coverage.Finish();

            float bestCoverage = -1f;
            float bestGeneric = -1f;
            for (int i = 0; i < evaluated.Count; i++)
            {
                SidearmCandidate candidate = evaluated[i];
                if (candidate.SlotScore > bestCoverage + 0.001f ||
                    Mathf.Abs(candidate.SlotScore - bestCoverage) <= 0.001f &&
                    candidate.Score > bestGeneric)
                {
                    bestCoverage = candidate.SlotScore;
                    bestGeneric = candidate.Score;
                    analysis.BestCarriedSidearmTwo = candidate.Weapon.Thing;
                    analysis.BestCarriedSidearmTwoScore = candidate.Score;
                }
            }
        }

        /// <summary>
        /// The ranged weapon that logically fills the hand slot: the best carried ranged
        /// weapon at the pawn's preferred range. This is deliberately not Simple Sidearms'
        /// current draw, because SS may temporarily draw Sidearm 2 for a close target.
        /// </summary>
        private static ThingWithComps RangedHandFor(PawnAnalysis analysis,
            PawnFitContext context)
        {
            if (analysis.RoleIsRanged != true)
            {
                return null;
            }
            ThingWithComps best = null;
            float bestScore = -1f;
            for (int i = 0; i < analysis.CarriedWeapons.Count; i++)
            {
                ThingWithComps weapon = analysis.CarriedWeapons[i];
                if (weapon == null || weapon.def == null || !weapon.def.IsRangedWeapon ||
                    !CanUseLogicalHand(analysis.Pawn, weapon))
                {
                    continue;
                }
                float score = analysis.CachedScore(context, weapon);
                if (best == null || score > bestScore)
                {
                    best = weapon;
                    bestScore = score;
                }
            }
            return best;
        }

        private static ThingWithComps LogicalHandFor(PawnAnalysis analysis,
            PawnFitContext context)
        {
            if (analysis.RoleIsRanged == true)
            {
                return analysis.RangedHand;
            }
            if (analysis.RoleIsRanged == false)
            {
                ThingWithComps best = null;
                float bestScore = -1f;
                for (int i = 0; i < analysis.CarriedWeapons.Count; i++)
                {
                    ThingWithComps weapon = analysis.CarriedWeapons[i];
                    if (weapon == null || weapon.def == null || !weapon.def.IsMeleeWeapon ||
                        !CanUseLogicalHand(analysis.Pawn, weapon))
                    {
                        continue;
                    }
                    float score = analysis.CachedScore(context, weapon);
                    if (best == null || score > bestScore)
                    {
                        best = weapon;
                        bestScore = score;
                    }
                }
                return best;
            }
            return null;
        }

        private static void ResolveDrawnSidearm(PawnAnalysis analysis)
        {
            analysis.DrawnSidearm = false;
            analysis.CombatSidearmDraw = false;
            analysis.DrawnSidearmName = null;
            if (analysis.Current == null || analysis.Current.def == null ||
                analysis.LogicalHand == null || analysis.LogicalHand == analysis.Current ||
                !analysis.RoleIsRanged.HasValue ||
                Eligibility.IsWorkTool(analysis.Current.def))
            {
                return;
            }

            // The equipped weapon is not the hand weapon. For a ranged pawn that means a
            // melee Sidearm 1 or another ranged Sidearm 2; for a melee pawn it means a
            // ranged sidearm. A different weapon of the hand type is handled by the normal
            // hand ranking instead.
            bool isSidearm = analysis.IsBackupType(analysis.Current.def) ||
                             analysis.IsSidearmTwoType(analysis.Current.def);
            if (!isSidearm)
            {
                return;
            }

            analysis.DrawnSidearm = true;
            // Drafting alone does not prove SS caused the weapon change. Keep manual
            // protection unless a future adapter can positively identify an SS draw.
            analysis.CombatSidearmDraw = false;
            analysis.DrawnSidearmName = analysis.Current.LabelCap;
        }

        private static void BuildSidearmCandidates(PawnAnalysis analysis, PawnFitContext context,
            List<WeaponInfo> weapons, Dictionary<int, float> powerCache)
        {
            if (!analysis.HasRole || analysis.SidearmState == null ||
                !SimpleSidearmsAdapter.CanCheckSidearms || analysis.Pawn == null)
            {
                return;
            }

            for (int i = 0; i < weapons.Count; i++)
            {
                WeaponInfo info = weapons[i];
                if (info.Thing == analysis.Current || !analysis.IsBackupType(info.Thing.def) ||
                    !IsUsableAsBackup(info.Thing))
                {
                    continue;
                }

                string reason;
                bool hard;
                if (analysis.Available)
                {
                    Eligibility.CheckSidearm(analysis.Pawn, info.Thing, false, out reason, out hard);
                }
                else
                {
                    reason = analysis.UnavailableReason;
                    hard = false;
                }
                if (hard)
                {
                    continue;
                }

                bool alreadyCarried = analysis.AlreadyCarries(info.Thing);
                float score = analysis.CachedScore(context, info.Thing);
                SidearmCandidate candidate = new SidearmCandidate
                {
                    Weapon = info,
                    Slot = WeaponSlot.Sidearm1,
                    Score = score,
                    SlotScore = score,
                    Blocker = alreadyCarried ? Eligibility.AlreadyCarried : reason,
                    AlreadyCarried = alreadyCarried
                };
                if (!alreadyCarried && !candidate.Ready)
                {
                    ResolveUpgradeAfterDrop(analysis, info.Thing, candidate);
                }
                analysis.SidearmCandidates.Add(candidate);
            }

            analysis.SidearmCandidates.Sort(CompareSidearmCandidates);
            BuildSidearmTwoCandidates(analysis, context, weapons);
        }

        /// <summary>
        /// A capacity blocker alone is not enough to promise a drop-first upgrade:
        /// SS checks total slots before some per-type limits, so the next check after
        /// a drop can still reject the weapon. Expose that deeper blocker in the UI.
        /// </summary>
        private static void ResolveUpgradeAfterDrop(PawnAnalysis analysis,
            ThingWithComps weapon, SidearmCandidate candidate)
        {
            if (!analysis.Available ||
                !SimpleSidearmsAdapter.CanCheckSidearmType ||
                !SimpleSidearmsAdapter.CanCheckSidearmUse ||
                !SimpleSidearmsAdapter.CanCheckRelativeLimits)
            {
                return;
            }

            string worldReason;
            string ruleReason;
            bool ruleHard;
            string useReason;
            string typeReason;
            bool world = Eligibility.CheckSidearmWorld(
                analysis.Pawn, weapon, false, out worldReason);
            bool rules = Eligibility.CheckSidearmRules(
                analysis.Pawn, weapon, out ruleReason, out ruleHard);
            bool use = SimpleSidearmsAdapter.CanUseSidearm(
                analysis.Pawn, weapon, out useReason);
            bool validType = SimpleSidearmsAdapter.IsValidSidearmForPawn(
                analysis.Pawn, weapon, out typeReason);
            ThingWithComps replaced = candidate.Slot == WeaponSlot.Sidearm2
                ? analysis.BestCarriedSidearmTwo
                : analysis.BestCarriedBackup;
            candidate.UpgradeAfterDrop = world && !rules && use && validType &&
                SimpleSidearmsAdapter.SlotBlockerResolvedByDrop(ruleReason, replaced);
            if (candidate.UpgradeAfterDrop)
            {
                return;
            }

            string blocker = !world
                ? worldReason
                : !use
                    ? SimpleSidearmsAdapter.ExplainPickupFailure(
                        analysis.Pawn, weapon, useReason)
                    : !validType ? typeReason : ruleReason;
            if (!string.IsNullOrEmpty(blocker))
            {
                candidate.Blocker = blocker;
            }
        }

        private static int CompareSidearmCandidates(SidearmCandidate a, SidearmCandidate b)
        {
            if (a.Ready != b.Ready)
            {
                return a.Ready ? -1 : 1;
            }
            return b.SlotScore.CompareTo(a.SlotScore);
        }

        /// <summary>
        /// Sidearm 2 exists to close a range gap. Keep gap-closing candidates above
        /// ready weapons that add no coverage, otherwise the detail list starts with
        /// "Can equip" rows that Armory would never choose and hides the real blocker.
        /// </summary>
        private static int CompareSidearmTwoCandidates(SidearmCandidate a, SidearmCandidate b)
        {
            bool aGap = a.ComplementBand.HasValue;
            bool bGap = b.ComplementBand.HasValue;
            if (aGap != bGap)
            {
                return aGap ? -1 : 1;
            }
            if (a.Ready != b.Ready)
            {
                return a.Ready ? -1 : 1;
            }
            return b.SlotScore.CompareTo(a.SlotScore);
        }

        private static void BuildSidearmTwoCandidates(PawnAnalysis analysis,
            PawnFitContext context, List<WeaponInfo> weapons)
        {
            SidearmCoverageModel coverage = new SidearmCoverageModel();
            coverage.AddBaseline(context, analysis.RangedHand);
            coverage.AddBaseline(context, analysis.BestCarriedBackup);

            SidearmCandidate carriedCandidate = null;
            if (analysis.BestCarriedSidearmTwo != null)
            {
                carriedCandidate = new SidearmCandidate { Slot = WeaponSlot.Sidearm2 };
                coverage.AddCandidate(context, carriedCandidate, analysis.BestCarriedSidearmTwo);
            }

            for (int i = 0; i < weapons.Count; i++)
            {
                WeaponInfo info = weapons[i];
                if (info.Thing == analysis.Current || !analysis.IsSidearmTwoType(info.Thing.def) ||
                    !IsUsableAsBackup(info.Thing) || info.Thing.def.destroyOnDrop ||
                    info.Thing.GetComp<CompBladelinkWeapon>() != null ||
                    analysis.AlreadyCarries(info.Thing) ||
                    Eligibility.IsUnbondedPersona(info.Thing))
                {
                    continue;
                }

                string reason;
                bool hard;
                if (analysis.Available)
                {
                    Eligibility.CheckSidearm(analysis.Pawn, info.Thing, false, out reason, out hard);
                }
                else
                {
                    reason = analysis.UnavailableReason;
                    hard = false;
                }
                if (hard)
                {
                    continue;
                }

                // Sidearm 2 sorts by coverage (SlotScore), not by the generic combat score.
                SidearmCandidate candidate = new SidearmCandidate
                {
                    Weapon = info,
                    Slot = WeaponSlot.Sidearm2,
                    Blocker = reason
                };
                if (!candidate.Ready)
                {
                    ResolveUpgradeAfterDrop(analysis, info.Thing, candidate);
                }
                coverage.AddCandidate(context, candidate, info.Thing);
                analysis.SidearmTwoCandidates.Add(candidate);
            }

            coverage.Finish();
            if (carriedCandidate != null)
            {
                analysis.CarriedSidearmTwoCoverage = carriedCandidate.SlotScore;
                analysis.CarriedSidearmTwoGain = carriedCandidate.ComplementGain;
                analysis.CarriedSidearmTwoBand = carriedCandidate.ComplementBand;
                analysis.CarriedSidearmTwoText = carriedCandidate.ComplementText;
            }
            analysis.SidearmTwoCandidates.Sort(CompareSidearmTwoCandidates);
        }

        /// <summary>
        /// SS's QuickSwitch always skips manual-use ranged weapons, so a Molotov or
        /// similar item would sit in the bag unused. Do not offer it as a backup.
        /// </summary>
        private static bool IsUsableAsBackup(ThingWithComps weapon)
        {
            if (weapon == null || weapon.def == null || Eligibility.IsWorkTool(weapon.def))
            {
                return false;
            }
            CompEquippable equippable = weapon.GetComp<CompEquippable>();
            if (equippable == null || equippable.PrimaryVerb == null)
            {
                return false;
            }
            return !weapon.def.IsRangedWeapon ||
                   !equippable.PrimaryVerb.verbProps.onlyManualCast;
        }

        private static void CollectSidearms(PawnAnalysis analysis, PawnFitContext context)
        {
            Pawn pawn = analysis.Pawn;
            if (pawn == null)
            {
                analysis.SidearmText = "none";
                return;
            }

            analysis.CarriedWeapons.Clear();
            if (IsCombatWeapon(analysis.Current))
            {
                analysis.CarriedWeapons.Add(analysis.Current);
            }

            if (pawn.inventory == null || pawn.inventory.innerContainer == null)
            {
                analysis.SidearmText = "none";
                return;
            }

            HashSet<Thing> hauled = PickUpAndHaulAdapter.GetHauledItems(pawn);
            List<string> labels = new List<string>();
            for (int i = 0; i < pawn.inventory.innerContainer.Count; i++)
            {
                ThingWithComps weapon = pawn.inventory.innerContainer[i] as ThingWithComps;
                if (hauled != null && hauled.Contains(weapon))
                {
                    // Pick Up And Haul cargo is not part of the pawn's loadout.
                    continue;
                }
                if (!IsCombatWeapon(weapon))
                {
                    // Keep the count to combat weapons; tools should not satisfy the
                    // sidearm target or appear as replacement targets.
                    continue;
                }
                if (!analysis.CarriedWeapons.Contains(weapon))
                {
                    analysis.CarriedWeapons.Add(weapon);
                }
                float score = analysis.CachedScore(context, weapon);
                string unusableReason;
                bool unusableHard;
                bool usable = Eligibility.CanUseCarriedWeapon(pawn, weapon,
                    out unusableReason, out unusableHard);
                analysis.Sidearms.Add(weapon);
                analysis.CarriedSidearms.Add(new CarriedSidearm
                {
                    Thing = weapon,
                    Score = score,
                    Usable = usable,
                    UnusableReason = usable ? null : unusableReason
                });
                labels.Add(string.Format("{0} · score {1:0}", weapon.LabelCap, score));
            }
            analysis.SidearmText = labels.Count == 0 ? "none" : string.Join(", ", labels);
        }

        private static bool IsCombatWeapon(ThingWithComps weapon)
        {
            return weapon != null && weapon.def != null &&
                   WeaponFilter.IsWeaponDef(weapon.def) &&
                   !Eligibility.IsWorkTool(weapon.def) &&
                   (weapon.def.IsRangedWeapon || weapon.def.IsMeleeWeapon);
        }

        private static bool CanUseLogicalHand(Pawn pawn, ThingWithComps weapon)
        {
            if (weapon == null || weapon.def == null || Eligibility.IsWorkTool(weapon.def))
            {
                return false;
            }
            string reason;
            bool hard;
            return Eligibility.CanUseCarriedWeapon(pawn, weapon, out reason, out hard);
        }

        private static void ConsiderCarried(PawnAnalysis analysis, PawnFitContext context,
            ThingWithComps weapon)
        {
            if (!CanUseLogicalHand(analysis.Pawn, weapon) ||
                !analysis.IsHandType(weapon.def))
            {
                return;
            }
            float score = analysis.CachedScore(context, weapon);
            if (score > analysis.BestCarriedPrimaryScore)
            {
                analysis.BestCarriedPrimaryScore = score;
                analysis.BestCarriedPrimary = weapon;
            }
        }

        /// <summary>
        /// Demand is an ideal loadout, not a snapshot of the floor: every colonist picks
        /// their best hand and backup weapon from all obtainable defs (craftable, buyable,
        /// or already owned), then the owned copies of that def are subtracted. That turns
        /// the tab into a build/buy/research plan instead of a leftover-stock report.
        /// </summary>
        public static void BuildDemand(ArmorySnapshot snapshot)
        {
            if (snapshot == null)
            {
                return;
            }
            DemandBuildJob job = new DemandBuildJob(snapshot);
            while (!job.Step(float.MaxValue))
            {
            }
        }

        /// <summary>
        /// Who counts toward the colony's ideal loadout. Transient states (drafted, downed,
        /// asleep, mid-job) do not remove a colonist; permanent inability does.
        /// </summary>
        private static bool IsDemandEligible(PawnAnalysis analysis, int minimumAge)
        {
            if (analysis == null || !analysis.Available || analysis.Pawn == null ||
                analysis.Pawn.Dead)
            {
                return false;
            }

            Pawn pawn = analysis.Pawn;
            if (minimumAge > 0 &&
                (pawn.ageTracker == null || pawn.ageTracker.AgeBiologicalYears < minimumAge))
            {
                return false;
            }
            if (pawn.WorkTagIsDisabled(WorkTags.Violent))
            {
                return false;
            }
            if (pawn.health == null ||
                !pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation))
            {
                return false;
            }
            return pawn.jobs != null;
        }

        /// <summary>
        /// Adds every obtainable weapon that is an upgrade for this pawn and slot. The
        /// rows are independent options, so one colonist can appear in several of them.
        /// Research options must also beat the best craft-now option by the threshold;
        /// otherwise they would only advertise something worse than what is buildable.
        /// </summary>
        private static void AddSlotWants(Dictionary<WeaponVariantKey, DemandRow> rows,
            PawnAnalysis pawn, PawnFitContext context, List<WeaponVariant> craftSources,
            List<WeaponVariant> researchSources, bool hand, float baseline, float threshold,
            string currentLabel, Dictionary<WeaponVariantKey, int> plannedCounts, float variety,
            HashSet<WeaponVariantKey> assignedVariants)
        {
            float required = baseline * (1f + threshold);
            float bestCraft = 0f;
            float bestResearch = 0f;
            float[] craftScores = new float[craftSources.Count];
            float[] researchScores = new float[researchSources.Count];

            // Score each variant once. The old flow scored the whole craft and research
            // lists twice to find the maximum and then emit the rows; the candidates are
            // distinct variants and the planned-count soft cap is per variant, so the
            // first-pass scores are safe to reuse.
            for (int i = 0; i < craftSources.Count; i++)
            {
                float score;
                if (TryScoreCandidate(pawn, context, craftSources[i], hand, required,
                        plannedCounts, variety, assignedVariants, out score))
                {
                    craftScores[i] = score;
                    if (score > bestCraft)
                    {
                        bestCraft = score;
                    }
                }
            }

            float researchRequired = bestCraft > 0f ? bestCraft * (1f + threshold) : required;
            for (int i = 0; i < researchSources.Count; i++)
            {
                float score;
                if (TryScoreCandidate(pawn, context, researchSources[i], hand, researchRequired,
                        plannedCounts, variety, assignedVariants, out score))
                {
                    researchScores[i] = score;
                    if (score > bestResearch)
                    {
                        bestResearch = score;
                    }
                }
            }

            for (int i = 0; i < craftSources.Count; i++)
            {
                float score = craftScores[i];
                if (score <= 0f)
                {
                    continue;
                }
                bool isTop = bestCraft > 0f && score >= bestCraft - 0.001f;
                AddWant(rows, pawn, craftSources[i], score,
                    hand ? WeaponSlot.Hand : WeaponSlot.Sidearm1, baseline, currentLabel, isTop,
                    plannedCounts, assignedVariants);
            }

            for (int i = 0; i < researchSources.Count; i++)
            {
                float score = researchScores[i];
                if (score <= 0f)
                {
                    continue;
                }
                bool isTop = bestResearch > 0f && score >= bestResearch - 0.001f;
                AddWant(rows, pawn, researchSources[i], score,
                    hand ? WeaponSlot.Hand : WeaponSlot.Sidearm1, baseline, currentLabel,
                    isTop, plannedCounts, assignedVariants);
            }
        }

        /// <summary>
        /// Adds demand for the optional ranged complement. Uses the same coverage model
        /// as the planner: only improvements in weak Hand + Sidearm 1 bands count.
        /// </summary>
        private static void AddSidearmTwoWants(Dictionary<WeaponVariantKey, DemandRow> rows,
            PawnAnalysis pawn, PawnFitContext context, List<WeaponVariant> craftSources,
            List<WeaponVariant> researchSources, float threshold, string currentLabel,
            Dictionary<WeaponVariantKey, int> plannedCounts,
            HashSet<WeaponVariantKey> assignedVariants)
        {
            SidearmCoverageModel coverage = new SidearmCoverageModel();
            coverage.AddBaseline(context, pawn.RangedHand);
            coverage.AddBaseline(context, pawn.BestCarriedBackup);
            SidearmCandidate carried = null;
            if (pawn.BestCarriedSidearmTwo != null)
            {
                carried = new SidearmCandidate { Slot = WeaponSlot.Sidearm2 };
                coverage.AddCandidate(context, carried, pawn.BestCarriedSidearmTwo);
            }

            Dictionary<WeaponVariantKey, SidearmCandidate> candidates =
                new Dictionary<WeaponVariantKey, SidearmCandidate>();
            Dictionary<WeaponVariantKey, bool> craftKeys =
                new Dictionary<WeaponVariantKey, bool>();

            for (int pass = 0; pass < 2; pass++)
            {
                List<WeaponVariant> source = pass == 0 ? craftSources : researchSources;
                for (int i = 0; i < source.Count; i++)
                {
                    WeaponVariant variant = source[i];
                    if (assignedVariants != null && assignedVariants.Contains(variant.Key))
                    {
                        continue;
                    }
                    if (!IsSidearmTwoVariant(pawn, variant))
                    {
                        continue;
                    }

                    SidearmCandidate candidate = new SidearmCandidate
                    {
                        Slot = WeaponSlot.Sidearm2
                    };
                    coverage.AddCandidate(context, candidate, variant.Probe);
                    candidates[variant.Key] = candidate;
                    craftKeys[variant.Key] = pass == 0;
                }
            }

            if (candidates.Count == 0)
            {
                return;
            }
            coverage.Finish();

            float bestCraft = 0f;
            float bestResearch = 0f;
            foreach (KeyValuePair<WeaponVariantKey, SidearmCandidate> pair in candidates)
            {
                SidearmCandidate candidate = pair.Value;
                if (!IsSidearmTwoDemandCandidate(candidate, carried, threshold))
                {
                    continue;
                }
                bool craft;
                craftKeys.TryGetValue(pair.Key, out craft);
                if (craft)
                {
                    if (candidate.SlotScore > bestCraft)
                    {
                        bestCraft = candidate.SlotScore;
                    }
                }
                else if (candidate.SlotScore > bestResearch)
                {
                    bestResearch = candidate.SlotScore;
                }
            }

            float researchRequired = bestCraft > 0f
                ? bestCraft * (1f + threshold)
                : 0f;
            for (int pass = 0; pass < 2; pass++)
            {
                List<WeaponVariant> source = pass == 0 ? craftSources : researchSources;
                float best = pass == 0 ? bestCraft : bestResearch;
                for (int i = 0; i < source.Count; i++)
                {
                    WeaponVariant variant = source[i];
                    SidearmCandidate candidate;
                    if (!candidates.TryGetValue(variant.Key, out candidate) ||
                        !IsSidearmTwoDemandCandidate(candidate, carried, threshold))
                    {
                        continue;
                    }
                    if (pass == 1 && researchRequired > 0f &&
                        candidate.SlotScore <= researchRequired)
                    {
                        continue;
                    }

                    RangeBand band = candidate.ComplementBand ?? RangeBand.Close;
                    float score = SidearmCoverageModel.BandAverage(
                        candidate.CoverageProfile, band);
                    float baseline = carried == null
                        ? coverage.BaselineBandAverage(band)
                        : SidearmCoverageModel.BandAverage(carried.CoverageProfile, band);
                    if (carried == null && baseline > 0.01f &&
                        score <= baseline * (1f + threshold))
                    {
                        continue;
                    }

                    float gain = carried == null
                        ? 0f
                        : candidate.SlotScore / Mathf.Max(carried.SlotScore, 0.01f) - 1f;
                    bool isTop = best > 0f && candidate.SlotScore >= best - 0.001f;
                    AddWant(rows, pawn, variant, score, WeaponSlot.Sidearm2, baseline,
                        currentLabel, isTop, plannedCounts, assignedVariants, gain,
                        carried == null);
                }
            }
        }

        private static bool IsSidearmTwoVariant(PawnAnalysis pawn, WeaponVariant variant)
        {
            if (variant == null || variant.Def == null || variant.Probe == null ||
                !variant.Def.IsRangedWeapon || variant.Def.destroyOnDrop ||
                variant.Probe.GetComp<CompBladelinkWeapon>() != null ||
                pawn == null || pawn.Pawn == null ||
                pawn.AlreadyCarries(variant.Def) ||
                Eligibility.IsUnbondedPersona(variant.Probe) ||
                !IsUsableAsBackup(variant.Probe))
            {
                return false;
            }

            string reason;
            return SimpleSidearmsAdapter.CanUseSidearm(pawn.Pawn, variant.Probe, out reason) &&
                   SimpleSidearmsAdapter.IsValidSidearmForPawn(pawn.Pawn, variant.Probe,
                       out reason);
        }

        private static bool IsUsefulSidearmTwo(SidearmCandidate candidate, float threshold)
        {
            return candidate != null && candidate.ComplementBand.HasValue &&
                   candidate.SlotScore > 0.001f &&
                   candidate.ComplementGain >= threshold;
        }

        private static bool IsSidearmTwoDemandCandidate(SidearmCandidate candidate,
            SidearmCandidate carried, float threshold)
        {
            return IsUsefulSidearmTwo(candidate, threshold) &&
                   (carried == null || candidate.SlotScore >
                    carried.SlotScore * (1f + threshold));
        }

        /// <summary>
        /// Scores one candidate for a slot, applying def-level rules and the minimum
        /// improvement. Returns false when the weapon does not belong in that slot or
        /// would not be an upgrade.
        /// </summary>
        private static bool TryScoreCandidate(PawnAnalysis pawn, PawnFitContext context,
            WeaponVariant variant, bool hand, float requiredScore,
            Dictionary<WeaponVariantKey, int> plannedCounts, float variety,
            HashSet<WeaponVariantKey> assignedVariants, out float score)
        {
            score = 0f;
            if (variant == null || variant.Source == null || variant.Probe == null ||
                variant.Power <= 0f || !variant.Source.Obtainable)
            {
                return false;
            }

            ThingDef def = variant.Def;
            if (assignedVariants != null && assignedVariants.Contains(variant.Key))
            {
                return false;
            }
            if (Eligibility.IsWorkTool(def) ||
                (hand ? !pawn.IsHandType(def) : !pawn.IsBackupType(def)))
            {
                return false;
            }

            string equipReason;
            if (!EquipmentUtility.CanEquip(variant.Probe, pawn.Pawn, out equipReason, true))
            {
                return false;
            }

            if (!hand && pawn.AlreadyCarries(def))
            {
                // Do not propose a second copy of a weapon the pawn already carries.
                return false;
            }

            if (Eligibility.IsUnbondedPersona(variant.Probe))
            {
                // A new persona weapon would bond on equip; never put that into an
                // automatic craft/buy plan, for either slot.
                return false;
            }

            if (!hand)
            {
                // Def-level rules only: a hypothetical new weapon has no biocoding,
                // bond or inventory state, and transient slot/capacity rules must not
                // suppress demand.
                string reason;
                if (!IsUsableAsBackup(variant.Probe) ||
                    !SimpleSidearmsAdapter.CanUseSidearm(pawn.Pawn, variant.Probe, out reason) ||
                    !SimpleSidearmsAdapter.IsValidSidearmForPawn(pawn.Pawn, variant.Probe,
                        out reason))
                {
                    return false;
                }
            }

            score = CombatScoring.Compute(context, variant.Probe);
            if (variety > 0.001f && plannedCounts != null)
            {
                int count;
                if (plannedCounts.TryGetValue(variant.Key, out count) && count > 0)
                {
                    // Sequential soft cap: after one pawn is planned for a variant, the
                    // next copy is slightly less attractive, and so on. The first
                    // copy is untouched.
                    score /= 1f + variety * 0.15f * count;
                }
            }
            return score > requiredScore;
        }

        private static void AddWant(Dictionary<WeaponVariantKey, DemandRow> rows,
            PawnAnalysis pawn, WeaponVariant variant, float score, WeaponSlot slot,
            float baseline, string currentLabel, bool isTop,
            Dictionary<WeaponVariantKey, int> plannedCounts,
            HashSet<WeaponVariantKey> assignedVariants,
            float? gainOverride = null, bool? newSlotOverride = null)
        {
            WeaponVariantKey key = variant.Key;
            if (assignedVariants != null && !assignedVariants.Add(key))
            {
                return;
            }
            DemandRow row;
            if (!rows.TryGetValue(key, out row))
            {
                row = CreateDemandRow(variant);
                rows[key] = row;
            }

            row.TotalScore += score;

            bool hand = slot == WeaponSlot.Hand;
            bool typeSwitch = hand && pawn.HandTypeMismatch;
            bool isNew = newSlotOverride ?? (baseline <= 0.01f && !typeSwitch);
            float gain = gainOverride ?? (isNew || typeSwitch ? 0f : score / baseline - 1f);

            if (slot == WeaponSlot.Hand)
            {
                row.WantedHand++;
            }
            else if (slot == WeaponSlot.Sidearm1)
            {
                row.WantedBackup++;
            }
            else
            {
                row.WantedSidearmTwo++;
            }

            row.Wants.Add(new DemandWant
            {
                Colonist = pawn.Pawn.LabelShort,
                Slot = slot,
                Hand = hand,
                Gain = gain,
                Score = score,
                IsNew = isNew,
                TypeSwitch = typeSwitch,
                IsTop = isTop,
                CurrentLabel = currentLabel,
                Role = pawn.RoleIsRanged == true
                    ? CombatScoring.Label(pawn.CombatRole)
                    : "Melee",
                PreferredRange = pawn.RoleIsRanged == true ? pawn.PreferredRange : 0
            });

            if (isTop)
            {
                row.BestCount++;
                if (plannedCounts != null)
                {
                    int count;
                    plannedCounts.TryGetValue(key, out count);
                    plannedCounts[key] = count + 1;
                }
            }
            row.KnownCount += isNew || typeSwitch ? 0 : 1;
            row.NewCount += isNew ? 1 : 0;
            row.TypeSwitchCount += typeSwitch ? 1 : 0;
            row.KnownGain += isNew ? 0f : gain;
            row.TotalGain += isNew ? 1f : gain;
        }

        private static DemandRow CreateDemandRow(WeaponVariant variant)
        {
            DemandRow row = new DemandRow
            {
                Def = variant.Def,
                Stuff = variant.Stuff,
                Label = variant.Label,
                Power = variant.Power,
                Range = variant.Range,
                MarketValue = variant.MarketValue,
                CostText = variant.CostText,
                CostTooltip = variant.CostTooltip,
                MaterialsAvailable = variant.MaterialsAvailable,
                CraftableCopies = variant.CraftableCopies
            };
            row.Costs.AddRange(variant.Costs);
            return row;
        }

        private static WeaponVariant FindVariant(List<WeaponVariant> variants, ThingDef stuff)
        {
            if (variants == null)
            {
                return null;
            }
            for (int i = 0; i < variants.Count; i++)
            {
                WeaponVariant variant = variants[i];
                if (variant != null && variant.Stuff == stuff)
                {
                    return variant;
                }
            }
            return null;
        }

        private static bool TryGetReplacementBackup(PawnAnalysis pawn, out float score,
            out ThingWithComps thing)
        {
            return pawn.TryGetSidearmOneReplacement(out score, out thing);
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

        private static int CountOf(Dictionary<WeaponVariantKey, int> counts,
            WeaponVariantKey key)
        {
            int count;
            return counts.TryGetValue(key, out count) ? count : 0;
        }

        private static void AddCount(Dictionary<WeaponVariantKey, int> counts,
            ThingWithComps thing)
        {
            AddCount(counts, null, thing);
        }

        private static void AddCount(Dictionary<WeaponVariantKey, int> counts,
            Dictionary<WeaponVariantKey, ThingWithComps> bestOwned, ThingWithComps thing)
        {
            if (thing == null || thing.def == null)
            {
                return;
            }
            WeaponVariantKey key = new WeaponVariantKey(thing.def, thing.Stuff);
            int count;
            counts.TryGetValue(key, out count);
            counts[key] = count + 1;

            if (bestOwned != null)
            {
                ThingWithComps current;
                if (!bestOwned.TryGetValue(key, out current) || current == null ||
                    WeaponPower.Get(thing, null) > WeaponPower.Get(current, null))
                {
                    bestOwned[key] = thing;
                }
            }
        }
    }
}
