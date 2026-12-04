using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Armory.Compatibility;
using RimWorld;
using Verse;
using Verse.AI;

namespace Armory.Testing
{
    /// <summary>
    /// Builds a scenario's colony on the quicktest map: removes the previous colonists and
    /// every weapon, generates the scenario's colonists with controlled skills, traits,
    /// health and gear, and places its weapons. Pawn generation is seeded by the scenario
    /// name so a scenario sees the same colonists on every run.
    /// </summary>
    public sealed class ArmoryScenarioWorld
    {
        private readonly Map map;
        private IntVec3 anchor;
        private readonly List<Thing> walls = new List<Thing>();
        private readonly Dictionary<FieldInfo, object> baselineSettings = new Dictionary<FieldInfo, object>();

        public readonly Dictionary<string, Pawn> Pawns =
            new Dictionary<string, Pawn>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, ThingWithComps> Weapons =
            new Dictionary<string, ThingWithComps>(StringComparer.OrdinalIgnoreCase);

        public ArmoryScenarioWorld(Map map)
        {
            this.map = map;
        }

        public IntVec3 Anchor
        {
            get { return anchor; }
        }

        /// <summary>
        /// One-time preparation of the quicktest map: no incidents, no wild or hostile
        /// pawns, a fixed anchor cell next to the starting colonists, and a copy of the
        /// settings every scenario starts from.
        /// </summary>
        public void Prepare(List<string> log)
        {
            List<Pawn> colonists = map.mapPawns.FreeColonistsSpawned;
            IntVec3 sum = IntVec3.Zero;
            for (int i = 0; i < colonists.Count; i++)
            {
                sum += colonists[i].Position;
            }
            IntVec3 center = colonists.Count == 0 ? map.Center
                : new IntVec3(sum.x / colonists.Count, 0, sum.z / colonists.Count);
            anchor = FindCell(center, 0, 0, false);
            log.Add("anchor " + anchor + " on " + map.Biome.defName + ", map " + map.Size);

            Storyteller storyteller = Find.Storyteller;
            if (storyteller != null)
            {
                storyteller.storytellerComps.Clear();
                storyteller.incidentQueue.Clear();
            }

            List<Pawn> others = new List<Pawn>();
            foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
            {
                if (pawn.Faction != Faction.OfPlayer)
                {
                    others.Add(pawn);
                }
            }
            for (int i = 0; i < others.Count; i++)
            {
                others[i].Destroy(DestroyMode.Vanish);
            }
            log.Add("removed " + others.Count + " non-colony pawns; incidents off");

            baselineSettings.Clear();
            foreach (FieldInfo field in typeof(ArmorySettings).GetFields(BindingFlags.Instance | BindingFlags.Public))
            {
                baselineSettings[field] = field.GetValue(ArmoryMod.Settings);
            }
        }

        /// <summary>Builds the scenario. Problems are added to <paramref name="problems"/>.</summary>
        public void Build(ArmoryScenario scenario, List<string> problems, List<string> log)
        {
            Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
            ApplySettings(scenario, problems, log);
            ArmoryGameComponent.ClearDecisions();
            ArmoryTestAction.ResetResolved();

            // Old weapons and walls first, then the new colonists, then the old colonists:
            // the colony is never empty, so the game never starts its game-over countdown.
            ClearWeaponsAndWalls();
            List<Pawn> old = new List<Pawn>(map.mapPawns.FreeColonists);
            Pawns.Clear();
            Weapons.Clear();

            Rand.PushState(StableHash(scenario.FullName));
            try
            {
                for (int i = 0; i < scenario.Pawns.Count; i++)
                {
                    ScenarioPawn spec = scenario.Pawns[i];
                    if (Pawns.ContainsKey(spec.Name))
                    {
                        problems.Add("line " + spec.Line + ": duplicate pawn " + spec.Name);
                        continue;
                    }
                    Pawn pawn = MakePawn(spec, problems);
                    if (pawn == null)
                    {
                        continue;
                    }
                    IntVec3 cell = FindCell(anchor + new IntVec3(i * 2 - scenario.Pawns.Count, 0, 0), 0, 0, false);
                    GenSpawn.Spawn(pawn, cell, map);
                    Pawns[spec.Name] = pawn;
                }
            }
            finally
            {
                Rand.PopState();
            }
            for (int i = 0; i < old.Count; i++)
            {
                RemovePawn(old[i]);
            }

            int floorIndex = 0;
            for (int i = 0; i < scenario.Weapons.Count; i++)
            {
                ScenarioWeapon spec = scenario.Weapons[i];
                if (Weapons.ContainsKey(spec.Id))
                {
                    problems.Add("line " + spec.Line + ": duplicate weapon id " + spec.Id);
                    continue;
                }
                ThingWithComps weapon = MakeWeapon(spec, problems);
                if (weapon == null)
                {
                    continue;
                }
                if (PlaceWeapon(spec, weapon, ref floorIndex, problems))
                {
                    Weapons[spec.Id] = weapon;
                }
            }

            for (int i = 0; i < scenario.Pawns.Count; i++)
            {
                ScenarioPawn spec = scenario.Pawns[i];
                Pawn pawn;
                if (!Pawns.TryGetValue(spec.Name, out pawn))
                {
                    continue;
                }
                ApplyOverrides(spec, pawn, problems);
                for (int s = 0; s < spec.States.Count; s++)
                {
                    string error = ApplyState(pawn, spec.States[s]);
                    if (error != null)
                    {
                        problems.Add("line " + spec.Line + ": " + spec.States[s] + ": " + error);
                    }
                }
            }

            ArmoryMapComponent component = map.GetComponent<ArmoryMapComponent>();
            if (component != null)
            {
                component.Invalidate();
            }
        }

        // ---- settings ------------------------------------------------------------------

        private void ApplySettings(ArmoryScenario scenario, List<string> problems, List<string> log)
        {
            ArmorySettings settings = ArmoryMod.Settings;
            foreach (KeyValuePair<FieldInfo, object> pair in baselineSettings)
            {
                pair.Key.SetValue(settings, pair.Value);
            }
            foreach (KeyValuePair<string, string> pair in scenario.Settings)
            {
                FieldInfo field = typeof(ArmorySettings).GetField(pair.Key,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);
                if (field == null)
                {
                    problems.Add("unknown setting " + pair.Key);
                    continue;
                }
                try
                {
                    object value = field.FieldType.IsEnum
                        ? Enum.Parse(field.FieldType, pair.Value, true)
                        : Convert.ChangeType(pair.Value, field.FieldType, CultureInfo.InvariantCulture);
                    field.SetValue(settings, value);
                    log.Add("setting " + field.Name + " = " + value);
                }
                catch (Exception exception)
                {
                    problems.Add("cannot set " + pair.Key + ": " + exception.Message);
                }
            }
        }

        // ---- pawns ---------------------------------------------------------------------

        private Pawn MakePawn(ScenarioPawn spec, List<string> problems)
        {
            PawnGenerationRequest request = new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer);
            request.ForceGenerateNewPawn = true;
            request.MustBeCapableOfViolence = true;
            request.CanGeneratePawnRelations = false;
            request.AllowAddictions = false;
            request.AllowDowned = false;
            request.FixedBiologicalAge = spec.Age;
            request.FixedChronologicalAge = spec.Age;
            if (spec.Age < 18)
            {
                request.AllowedDevelopmentalStages = DevelopmentalStage.Child | DevelopmentalStage.Adult;
            }
            if (ModsConfig.BiotechActive)
            {
                request.ForcedXenotype = XenotypeDefOf.Baseliner;
            }
            Pawn pawn;
            try
            {
                pawn = PawnGenerator.GeneratePawn(request);
            }
            catch (Exception exception)
            {
                problems.Add("line " + spec.Line + ": pawn generation failed: " + exception.Message);
                return null;
            }

            pawn.Name = new NameTriple(spec.Name, spec.Name, "Test");
            pawn.health.RemoveAllHediffs();
            if (pawn.story != null && pawn.story.traits != null)
            {
                List<Trait> traits = new List<Trait>(pawn.story.traits.allTraits);
                for (int i = 0; i < traits.Count; i++)
                {
                    pawn.story.traits.RemoveTrait(traits[i]);
                }
                for (int i = 0; i < spec.Traits.Count; i++)
                {
                    string[] parts = spec.Traits[i].Split(':');
                    TraitDef def = DefDatabase<TraitDef>.GetNamedSilentFail(parts[0]);
                    int degree = 0;
                    if (def == null || parts.Length > 1 && !int.TryParse(parts[1], out degree))
                    {
                        problems.Add("line " + spec.Line + ": unknown trait " + spec.Traits[i]);
                        continue;
                    }
                    pawn.story.traits.GainTrait(new Trait(def, degree, true));
                }
            }
            if (pawn.skills != null)
            {
                for (int i = 0; i < pawn.skills.skills.Count; i++)
                {
                    SkillRecord record = pawn.skills.skills[i];
                    record.Level = 4;
                    record.passion = Passion.None;
                    record.xpSinceLastLevel = 0f;
                }
                foreach (KeyValuePair<string, int> pair in spec.Skills)
                {
                    SkillRecord record = FindSkill(pawn, pair.Key);
                    if (record == null)
                    {
                        problems.Add("line " + spec.Line + ": unknown skill " + pair.Key);
                        continue;
                    }
                    record.Level = pair.Value;
                }
                foreach (KeyValuePair<string, int> pair in spec.Passions)
                {
                    SkillRecord record = FindSkill(pawn, pair.Key);
                    if (record != null)
                    {
                        record.passion = pair.Value >= 2 ? Passion.Major : Passion.Minor;
                    }
                }
            }
            if (spec.Nonviolent && pawn.story != null)
            {
                BackstoryDef pacifist = null;
                foreach (BackstoryDef backstory in DefDatabase<BackstoryDef>.AllDefsListForReading)
                {
                    if (backstory.slot == BackstorySlot.Childhood &&
                        (backstory.workDisables & WorkTags.Violent) != 0)
                    {
                        pacifist = backstory;
                        break;
                    }
                }
                if (pacifist == null)
                {
                    problems.Add("line " + spec.Line + ": no childhood backstory disables violence");
                }
                else
                {
                    pawn.story.Childhood = pacifist;
                }
            }
            pawn.Notify_DisabledWorkTypesChanged();

            if (pawn.apparel != null)
            {
                pawn.apparel.DestroyAll();
            }
            if (pawn.equipment != null)
            {
                pawn.equipment.DestroyAllEquipment();
            }
            if (pawn.inventory != null)
            {
                pawn.inventory.DestroyAll();
            }
            for (int i = 0; i < spec.Wear.Count; i++)
            {
                ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(spec.Wear[i]);
                if (def == null || !def.IsApparel)
                {
                    problems.Add("line " + spec.Line + ": unknown apparel " + spec.Wear[i]);
                    continue;
                }
                Apparel apparel = (Apparel)ThingMaker.MakeThing(def, def.MadeFromStuff ? GenStuff.DefaultStuffFor(def) : null);
                pawn.apparel.Wear(apparel, false);
            }
            FillNeeds(pawn);
            return pawn;
        }

        private static SkillRecord FindSkill(Pawn pawn, string name)
        {
            for (int i = 0; i < pawn.skills.skills.Count; i++)
            {
                if (string.Equals(pawn.skills.skills[i].def.defName, name, StringComparison.OrdinalIgnoreCase))
                {
                    return pawn.skills.skills[i];
                }
            }
            return null;
        }

        /// <summary>Food, rest and recreation full, so a short run sees no needs-driven breaks.</summary>
        public static void FillNeeds(Pawn pawn)
        {
            if (pawn.needs == null)
            {
                return;
            }
            if (pawn.needs.food != null)
            {
                pawn.needs.food.CurLevelPercentage = 1f;
            }
            if (pawn.needs.joy != null)
            {
                pawn.needs.joy.CurLevelPercentage = 1f;
            }
            if (pawn.needs.mood != null)
            {
                pawn.needs.mood.CurLevelPercentage = 1f;
            }
        }

        private void ApplyOverrides(ScenarioPawn spec, Pawn pawn, List<string> problems)
        {
            if (!string.IsNullOrEmpty(spec.Role))
            {
                CombatRole role;
                if (Enum.TryParse(spec.Role, true, out role))
                {
                    ArmoryGameComponent.SetRoleOverride(pawn, role);
                }
                else
                {
                    problems.Add("line " + spec.Line + ": unknown role " + spec.Role);
                }
            }
            if (!string.IsNullOrEmpty(spec.HandType))
            {
                HandType type;
                if (Enum.TryParse(spec.HandType, true, out type))
                {
                    ArmoryGameComponent.SetHandTypeOverride(pawn, type);
                }
                else
                {
                    problems.Add("line " + spec.Line + ": unknown hand type " + spec.HandType);
                }
            }
        }

        /// <summary>Puts a pawn into a state. Returns null on success, otherwise why not.</summary>
        public static string ApplyState(Pawn pawn, string state)
        {
            switch (state)
            {
                case "drafted":
                    if (pawn.drafter == null)
                    {
                        return "cannot be drafted";
                    }
                    pawn.drafter.Drafted = true;
                    return null;
                case "undrafted":
                    if (pawn.drafter != null)
                    {
                        pawn.drafter.Drafted = false;
                    }
                    return null;
                case "asleep":
                {
                    if (pawn.needs != null && pawn.needs.rest != null)
                    {
                        pawn.needs.rest.CurLevelPercentage = 0.05f;
                    }
                    Job job = JobMaker.MakeJob(JobDefOf.LayDown, pawn.Position);
                    job.forceSleep = true;
                    pawn.jobs.StartJob(job, JobCondition.InterruptForced, null, false, true);
                    return null;
                }
                case "awake":
                    if (pawn.needs != null && pawn.needs.rest != null)
                    {
                        pawn.needs.rest.CurLevelPercentage = 1f;
                    }
                    RestUtility.WakeUp(pawn);
                    pawn.jobs.EndCurrentJob(JobCondition.InterruptForced);
                    return null;
                case "downed":
                    HealthUtility.DamageUntilDowned(pawn, false);
                    return pawn.Downed ? null : "still not downed";
                case "healed":
                {
                    List<Hediff> injuries = new List<Hediff>();
                    foreach (Hediff hediff in pawn.health.hediffSet.hediffs)
                    {
                        if (hediff is Hediff_Injury || hediff is Hediff_MissingPart)
                        {
                            injuries.Add(hediff);
                        }
                    }
                    for (int i = 0; i < injuries.Count; i++)
                    {
                        pawn.health.RemoveHediff(injuries[i]);
                    }
                    return pawn.Downed ? "still downed" : null;
                }
            }
            return "unknown state";
        }

        private static void RemovePawn(Pawn pawn)
        {
            if (pawn.Destroyed)
            {
                return;
            }
            if (pawn.equipment != null)
            {
                pawn.equipment.DestroyAllEquipment();
            }
            if (pawn.inventory != null)
            {
                pawn.inventory.DestroyAll();
            }
            if (pawn.apparel != null)
            {
                pawn.apparel.DestroyAll();
            }
            if (pawn.carryTracker != null && pawn.carryTracker.CarriedThing != null)
            {
                pawn.carryTracker.DestroyCarriedThing();
            }
            pawn.Destroy(DestroyMode.Vanish);
        }

        // ---- weapons -------------------------------------------------------------------

        private ThingWithComps MakeWeapon(ScenarioWeapon spec, List<string> problems)
        {
            ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(spec.Def);
            if (def == null || !def.IsWeapon)
            {
                problems.Add("line " + spec.Line + ": unknown weapon " + spec.Def);
                return null;
            }
            ThingDef stuff = null;
            if (def.MadeFromStuff)
            {
                stuff = string.IsNullOrEmpty(spec.Stuff) ? GenStuff.DefaultStuffFor(def)
                    : DefDatabase<ThingDef>.GetNamedSilentFail(spec.Stuff);
                if (stuff == null)
                {
                    problems.Add("line " + spec.Line + ": unknown stuff " + spec.Stuff);
                    return null;
                }
            }
            ThingWithComps weapon = ThingMaker.MakeThing(def, stuff) as ThingWithComps;
            if (weapon == null)
            {
                problems.Add("line " + spec.Line + ": " + spec.Def + " is not a ThingWithComps");
                return null;
            }
            CompQuality quality = weapon.TryGetComp<CompQuality>();
            if (quality != null)
            {
                QualityCategory category = QualityCategory.Normal;
                if (!string.IsNullOrEmpty(spec.Quality) && !Enum.TryParse(spec.Quality, true, out category))
                {
                    problems.Add("line " + spec.Line + ": unknown quality " + spec.Quality);
                }
                quality.SetQuality(category, ArtGenerationContext.Colony);
            }
            if (spec.HitPointsPct < 100 && def.useHitPoints)
            {
                weapon.HitPoints = Math.Max(1, weapon.MaxHitPoints * spec.HitPointsPct / 100);
            }
            if (!string.IsNullOrEmpty(spec.Biocoded))
            {
                Pawn owner;
                CompBiocodable biocodable = weapon.TryGetComp<CompBiocodable>();
                if (!Pawns.TryGetValue(spec.Biocoded, out owner))
                {
                    problems.Add("line " + spec.Line + ": biocoded for unknown pawn " + spec.Biocoded);
                }
                else if (biocodable == null)
                {
                    problems.Add("line " + spec.Line + ": " + spec.Def + " cannot be biocoded");
                }
                else
                {
                    biocodable.CodeFor(owner);
                }
            }
            return weapon;
        }

        private bool PlaceWeapon(ScenarioWeapon spec, ThingWithComps weapon, ref int floorIndex,
            List<string> problems)
        {
            Pawn owner = null;
            if (spec.Owner != null && !Pawns.TryGetValue(spec.Owner, out owner))
            {
                problems.Add("line " + spec.Line + ": unknown pawn " + spec.Owner);
                weapon.Destroy();
                return false;
            }
            switch (spec.Place)
            {
                case "hand":
                    if (owner.equipment.Primary != null)
                    {
                        problems.Add("line " + spec.Line + ": " + owner.LabelShort + " already holds a hand weapon");
                        weapon.Destroy();
                        return false;
                    }
                    owner.equipment.AddEquipment(weapon);
                    break;
                case "carry":
                    if (!owner.inventory.innerContainer.TryAdd(weapon))
                    {
                        problems.Add("line " + spec.Line + ": cannot add to " + owner.LabelShort + "'s inventory");
                        weapon.Destroy();
                        return false;
                    }
                    if (SimpleSidearmsAdapter.Active && !spec.Unremembered &&
                        !SimpleSidearmsAdapter.RememberSidearm(owner, weapon))
                    {
                        problems.Add("line " + spec.Line + ": Simple Sidearms did not remember " + spec.Id);
                    }
                    break;
                case "cargo":
                {
                    HashSet<Thing> cargo = PickUpAndHaulAdapter.GetHauledItems(owner);
                    if (cargo == null || !owner.inventory.innerContainer.TryAdd(weapon))
                    {
                        problems.Add("line " + spec.Line + ": cannot add Pick Up And Haul cargo to " + owner.LabelShort);
                        weapon.Destroy();
                        return false;
                    }
                    cargo.Add(weapon);
                    break;
                }
                case "walled":
                {
                    IntVec3 cell = FindCell(anchor, 10, 1, false);
                    GenSpawn.Spawn(weapon, cell, map);
                    foreach (IntVec3 next in GenAdj.CellsAdjacent8Way(new TargetInfo(cell, map)))
                    {
                        Thing wall = ThingMaker.MakeThing(ThingDefOf.Wall, ThingDefOf.Steel);
                        wall.SetFaction(Faction.OfPlayer);
                        GenSpawn.Spawn(wall, next, map);
                        walls.Add(wall);
                    }
                    break;
                }
                case "far":
                    GenSpawn.Spawn(weapon, FindCell(anchor, 35, 0, true), map);
                    break;
                default:
                {
                    // A row of loose weapons a few cells from the colonists.
                    IntVec3 target = anchor + new IntVec3(floorIndex * 2 - 6, 0, 5);
                    floorIndex++;
                    GenSpawn.Spawn(weapon, FindCell(target, 0, 0, true), map);
                    break;
                }
            }
            if (spec.Forbidden)
            {
                weapon.SetForbidden(true, false);
            }
            else if (weapon.Spawned)
            {
                weapon.SetForbidden(false, false);
            }
            return true;
        }

        private void ClearWeaponsAndWalls()
        {
            for (int i = 0; i < walls.Count; i++)
            {
                if (!walls[i].Destroyed)
                {
                    walls[i].Destroy(DestroyMode.Vanish);
                }
            }
            walls.Clear();
            List<Thing> loose = new List<Thing>(map.listerThings.ThingsInGroup(ThingRequestGroup.Weapon));
            for (int i = 0; i < loose.Count; i++)
            {
                if (!loose[i].Destroyed)
                {
                    loose[i].Destroy(DestroyMode.Vanish);
                }
            }
        }

        /// <summary>
        /// The first standable, empty cell around <paramref name="center"/> at least
        /// <paramref name="minDistance"/> away whose whole square of radius
        /// <paramref name="margin"/> is standable and empty. With
        /// <paramref name="reachable"/>, it must also be reachable from the anchor.
        /// </summary>
        private IntVec3 FindCell(IntVec3 center, int minDistance, int margin, bool reachable)
        {
            int count = GenRadial.NumCellsInRadius(56f);
            for (int i = 0; i < count; i++)
            {
                IntVec3 cell = center + GenRadial.RadialPattern[i];
                if (!cell.InBounds(map) || cell.DistanceTo(center) < minDistance || cell.DistanceTo(anchor) < minDistance)
                {
                    continue;
                }
                if (!Clear(cell, margin))
                {
                    continue;
                }
                if (reachable && anchor.IsValid && !map.reachability.CanReach(anchor, cell, PathEndMode.OnCell,
                        TraverseParms.For(TraverseMode.PassDoors)))
                {
                    continue;
                }
                return cell;
            }
            return center;
        }

        private bool Clear(IntVec3 cell, int margin)
        {
            for (int x = -margin; x <= margin; x++)
            {
                for (int z = -margin; z <= margin; z++)
                {
                    IntVec3 c = cell + new IntVec3(x, 0, z);
                    if (!c.InBounds(map) || !c.Standable(map) || c.GetFirstItem(map) != null ||
                        c.GetFirstPawn(map) != null || c.GetEdifice(map) != null || c.Fogged(map) ||
                        c.Roofed(map) && map.roofGrid.RoofAt(c).isThickRoof)
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        private static int StableHash(string text)
        {
            unchecked
            {
                int hash = (int)2166136261;
                for (int i = 0; i < text.Length; i++)
                {
                    hash = (hash ^ text[i]) * 16777619;
                }
                return hash;
            }
        }
    }
}
