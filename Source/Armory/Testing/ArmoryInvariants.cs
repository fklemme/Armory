using System.Collections.Generic;
using Armory.Compatibility;

using RimWorld;
using Verse;

namespace Armory.Testing
{
    /// <summary>
    /// Consistency checks over a settled colony: things that should never be true after
    /// Armory had time to act. Each finding is FAIL (a bug) or WARN (suspicious, needs a
    /// look). Used by the test driver; read-only.
    /// </summary>
    public static class ArmoryInvariants
    {
        public sealed class Finding
        {
            public bool Fail;
            public string Code;
            public string Pawn;
            public string Text;

            public override string ToString()
            {
                return string.Format("{0} {1} {2}: {3}", Fail ? "FAIL" : "WARN", Code,
                    Pawn ?? "-", Text);
            }
        }

        /// <summary>Checks the live state of every pawn Armory may manage.</summary>
        public static List<Finding> CheckState(Map map, ArmorySnapshot snapshot)
        {
            List<Finding> findings = new List<Finding>();
            ArmorySettings settings = ArmoryMod.Settings;
            if (map == null || snapshot == null || settings == null)
            {
                return findings;
            }
            bool sidearms = settings.manageSidearms && SimpleSidearmsAdapter.Active;

            for (int i = 0; i < snapshot.Pawns.Count; i++)
            {
                PawnAnalysis analysis = snapshot.Pawns[i];
                Pawn pawn = analysis.Pawn;
                if (pawn == null || ArmoryPlanner.GetHardBlock(pawn, map, settings) != null ||
                    !analysis.HasRole)
                {
                    continue;
                }
                string name = pawn.LabelShort;

                List<ThingWithComps> held = HeldWeapons(pawn);
                CheckDuplicates(findings, name, held);

                if (!sidearms)
                {
                    continue;
                }
                if (held.Count > 3)
                {
                    findings.Add(Warn("TOO_MANY", name, held.Count +
                        " weapons held; the loadout is hand + 2 sidearms"));
                }

                List<SimpleSidearmsAdapter.MissingMemory> missing =
                    SimpleSidearmsAdapter.GetMissingRememberedWeapons(pawn);
                for (int m = 0; m < missing.Count; m++)
                {
                    findings.Add(Fail("PHANTOM", name, "SS remembers " + missing[m].Label +
                        " but the pawn does not hold it"));
                }

                for (int w = 0; w < held.Count; w++)
                {
                    if (!SimpleSidearmsAdapter.IsRemembered(pawn, held[w]))
                    {
                        findings.Add(Warn("UNREMEMBERED", name, ArmoryStateDump.Label(held[w]) +
                            " is held but not in SS memory"));
                    }
                }

                if (!analysis.DrawnSidearm && analysis.LogicalHand != null &&
                    analysis.Current != analysis.LogicalHand)
                {
                    findings.Add(Warn("HAND", name, "equipped " +
                        ArmoryStateDump.Label(analysis.Current) + " but the logical hand is " +
                        ArmoryStateDump.Label(analysis.LogicalHand)));
                }
            }
            return findings;
        }

        /// <summary>
        /// Looks for automation loops in the decision log: the same weapon both acquired
        /// and dropped/forgotten repeatedly for one pawn, or a pawn with an unusually busy
        /// log. Only decisions at or after <paramref name="sinceTick"/> count.
        /// </summary>
        public static List<Finding> CheckDecisions(List<ArmoryGameComponent.Decision> decisions,
            int sinceTick, int ticks)
        {
            List<Finding> findings = new List<Finding>();
            if (decisions == null)
            {
                return findings;
            }
            Dictionary<string, int[]> perWeapon = new Dictionary<string, int[]>();
            Dictionary<string, int> perPawn = new Dictionary<string, int>();
            for (int i = 0; i < decisions.Count; i++)
            {
                ArmoryGameComponent.Decision decision = decisions[i];
                if (decision.Tick < sinceTick)
                {
                    continue;
                }
                int count;
                perPawn.TryGetValue(decision.Colonist, out count);
                perPawn[decision.Colonist] = count + 1;

                int direction = Direction(decision.Kind);
                if (direction == 0)
                {
                    continue;
                }
                string key = decision.Colonist + " / " + decision.Weapon;
                int[] counts;
                if (!perWeapon.TryGetValue(key, out counts))
                {
                    counts = new int[2];
                    perWeapon[key] = counts;
                }
                counts[direction > 0 ? 0 : 1]++;
            }

            foreach (KeyValuePair<string, int[]> pair in perWeapon)
            {
                if (pair.Value[0] >= 2 && pair.Value[1] >= 2)
                {
                    findings.Add(Fail("LOOP", null, pair.Key + " acquired " + pair.Value[0] +
                        "x and dropped/forgotten " + pair.Value[1] + "x"));
                }
            }

            // More than one action per in-game hour on average is far above a settled colony.
            int busy = System.Math.Max(6, ticks / 2500);
            foreach (KeyValuePair<string, int> pair in perPawn)
            {
                if (pair.Value > busy)
                {
                    findings.Add(Warn("BUSY", pair.Key, pair.Value + " decisions in " + ticks +
                        " ticks"));
                }
            }
            return findings;
        }

        private static int Direction(DecisionKind kind)
        {
            switch (kind)
            {
                case DecisionKind.EquipHand:
                case DecisionKind.EquipBackup:
                case DecisionKind.EquipSidearmTwo:
                case DecisionKind.RestoreBackup:
                case DecisionKind.RememberSidearm:
                    return 1;
                case DecisionKind.DropBackup:
                case DecisionKind.DropExtraSidearm:
                case DecisionKind.ForgetSidearmMemory:
                    return -1;
                default:
                    return 0;
            }
        }

        private static void CheckDuplicates(List<Finding> findings, string name,
            List<ThingWithComps> held)
        {
            for (int a = 0; a < held.Count; a++)
            {
                for (int b = a + 1; b < held.Count; b++)
                {
                    if (held[a].def == held[b].def && held[a].Stuff == held[b].Stuff)
                    {
                        findings.Add(Warn("DUPLICATE", name, "holds two " +
                            held[a].LabelNoCount.StripTags()));
                    }
                }
            }
        }

        /// <summary>Equipped weapon plus inventory weapons that are not hauling cargo or work tools.</summary>
        public static List<ThingWithComps> HeldWeapons(Pawn pawn)
        {
            List<ThingWithComps> result = new List<ThingWithComps>();
            if (pawn.equipment != null && pawn.equipment.Primary != null)
            {
                result.Add(pawn.equipment.Primary);
            }
            if (pawn.inventory == null || pawn.inventory.innerContainer == null)
            {
                return result;
            }
            HashSet<Thing> hauled = PickUpAndHaulAdapter.GetHauledItems(pawn);
            for (int i = 0; i < pawn.inventory.innerContainer.Count; i++)
            {
                ThingWithComps thing = pawn.inventory.innerContainer[i] as ThingWithComps;
                if (thing == null || !WeaponFilter.IsWeaponDef(thing.def) ||
                    Eligibility.IsWorkTool(thing.def) ||
                    (hauled != null && hauled.Contains(thing)))
                {
                    continue;
                }
                result.Add(thing);
            }
            return result;
        }

        private static Finding Fail(string code, string pawn, string text)
        {
            return new Finding { Fail = true, Code = code, Pawn = pawn, Text = text };
        }

        private static Finding Warn(string code, string pawn, string text)
        {
            return new Finding { Fail = false, Code = code, Pawn = pawn, Text = text };
        }
    }
}
