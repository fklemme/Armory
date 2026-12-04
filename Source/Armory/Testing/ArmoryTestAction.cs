using System.Collections.Generic;
using Armory.Compatibility;
using RimWorld;
using Verse;

namespace Armory.Testing
{
    /// <summary>
    /// One scripted scenario step for the test driver, written in the marker file as
    /// <c>action=tick|verb|colonist[|arg]</c>, where tick is the offset from the start of
    /// the run. Steps reproduce situations a loaded save does not show on its own:
    ///
    /// <list type="bullet">
    /// <item><c>draw-sidearm</c> [melee|ranged]: SS swaps a carried sidearm into the hand
    /// (what SS leaves behind after combat, or a player gizmo click).</item>
    /// <item><c>draft</c> / <c>undraft</c>.</item>
    /// <item><c>destroy-sidearm</c> [melee|ranged]: a carried sidearm vanishes without SS
    /// being told (sold, destroyed, lost), leaving a phantom memory entry.</item>
    /// <item><c>drop-sidearm</c> [melee|ranged]: drops a carried sidearm to the floor
    /// without telling SS (an unintentional drop SS would retrieve).</item>
    /// <item><c>down</c> / <c>heal</c>: damage until downed / remove all injuries.</item>
    /// </list>
    /// </summary>
    public sealed class ArmoryTestAction
    {
        public int Tick;
        public string Verb;
        public string Colonist;
        public string Argument;
        public bool Done;
        public string Outcome;

        /// <summary>"#N" tokens resolved once per run, so later steps reach the same colonist.</summary>
        private static readonly Dictionary<string, Pawn> Resolved = new Dictionary<string, Pawn>();

        /// <summary>Forgets resolved "#N" colonists (a new scenario has new colonists).</summary>
        public static void ResetResolved()
        {
            Resolved.Clear();
        }

        public static ArmoryTestAction Parse(string value)
        {
            string[] parts = value.Split('|');
            int tick;
            if (parts.Length < 3 || !int.TryParse(parts[0].Trim(), out tick))
            {
                return null;
            }
            return new ArmoryTestAction
            {
                Tick = tick,
                Verb = parts[1].Trim().ToLowerInvariant(),
                Colonist = parts[2].Trim(),
                Argument = parts.Length > 3 ? parts[3].Trim().ToLowerInvariant() : null
            };
        }

        /// <summary>Applies the step. Returns null on success, otherwise why it failed.</summary>
        public string Apply(Map map)
        {
            Pawn pawn = FindPawn(map, Colonist);
            if (pawn == null)
            {
                return "no colonist named " + Colonist;
            }
            switch (Verb)
            {
                case "draw-sidearm":
                {
                    ThingWithComps weapon = FindCarried(pawn, Argument);
                    if (weapon == null)
                    {
                        return "no carried sidearm";
                    }
                    if (!SimpleSidearmsAdapter.EquipFromInventory(pawn, weapon))
                    {
                        return "SS refused to equip " + weapon.LabelCap;
                    }
                    Outcome = pawn.LabelShort + " now holds " + ArmoryStateDump.Label(pawn.equipment.Primary);
                    return null;
                }
                case "draft":
                case "undraft":
                    if (pawn.drafter == null)
                    {
                        return "cannot be drafted";
                    }
                    pawn.drafter.Drafted = Verb == "draft";
                    Outcome = pawn.LabelShort + " drafted " + pawn.drafter.Drafted;
                    return null;
                case "destroy-sidearm":
                {
                    ThingWithComps weapon = FindCarried(pawn, Argument);
                    if (weapon == null)
                    {
                        return "no carried sidearm";
                    }
                    Outcome = pawn.LabelShort + ": destroyed " + ArmoryStateDump.Label(weapon);
                    weapon.Destroy();
                    return null;
                }
                case "drop-sidearm":
                {
                    ThingWithComps weapon = FindCarried(pawn, Argument);
                    Thing dropped;
                    if (weapon == null)
                    {
                        return "no carried sidearm";
                    }
                    if (!pawn.inventory.innerContainer.TryDrop(weapon, pawn.Position, map,
                            ThingPlaceMode.Near, out dropped))
                    {
                        return "drop failed";
                    }
                    Outcome = pawn.LabelShort + ": dropped " + ArmoryStateDump.Label(weapon) + " at " + dropped.Position;
                    return null;
                }
                case "down":
                    HealthUtility.DamageUntilDowned(pawn, false);
                    Outcome = pawn.LabelShort + " downed " + pawn.Downed;
                    return null;
                case "heal":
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
                    Outcome = pawn.LabelShort + ": removed " + injuries.Count + " injuries, downed " + pawn.Downed;
                    return null;
                }
                default:
                    return "unknown verb";
            }
        }

        /// <summary>
        /// A colonist by short name, or "#N": the Nth (1-based, by name) spawned, undrafted
        /// colonist that holds a hand weapon and at least one sidearm. Lets named scenarios
        /// run on any save.
        /// </summary>
        private static Pawn FindPawn(Map map, string name)
        {
            int index;
            Pawn cached;
            if (Resolved.TryGetValue(name, out cached))
            {
                return cached;
            }
            if (name.StartsWith("#") && int.TryParse(name.Substring(1), out index))
            {
                List<Pawn> eligible = new List<Pawn>();
                foreach (Pawn pawn in map.mapPawns.FreeColonistsSpawned)
                {
                    if (!pawn.Drafted && !pawn.Downed && pawn.equipment != null &&
                        pawn.equipment.Primary != null && ArmoryInvariants.HeldWeapons(pawn).Count >= 2)
                    {
                        eligible.Add(pawn);
                    }
                }
                eligible.Sort((a, b) => string.CompareOrdinal(a.LabelShort, b.LabelShort));
                Pawn chosen = index >= 1 && index <= eligible.Count ? eligible[index - 1] : null;
                if (chosen != null)
                {
                    Resolved[name] = chosen;
                }
                return chosen;
            }
            foreach (Pawn pawn in map.mapPawns.FreeColonists)
            {
                if (string.Equals(pawn.LabelShort, name, System.StringComparison.OrdinalIgnoreCase))
                {
                    return pawn;
                }
            }
            return null;
        }

        /// <summary>First carried (inventory, non-cargo) weapon, optionally of one type.</summary>
        private static ThingWithComps FindCarried(Pawn pawn, string type)
        {
            List<ThingWithComps> held = ArmoryInvariants.HeldWeapons(pawn);
            for (int i = 0; i < held.Count; i++)
            {
                ThingWithComps weapon = held[i];
                if (weapon == pawn.equipment.Primary)
                {
                    continue;
                }
                if ((type == "melee" && !weapon.def.IsMeleeWeapon) ||
                    (type == "ranged" && !weapon.def.IsRangedWeapon))
                {
                    continue;
                }
                return weapon;
            }
            return null;
        }
    }
}
