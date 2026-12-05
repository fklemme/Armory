using System.Collections.Generic;
using Verse;

namespace Armory
{
    /// <summary>
    /// How well one slot is filled, against two references: the best weapon the colony
    /// can craft now (100%) and the best weapon it could craft at all: after research,
    /// or in a material that is not in stock.
    /// </summary>
    public sealed class SlotReadiness
    {
        /// <summary>False when the slot does not apply (no Simple Sidearms, sidearms off).</summary>
        public bool Shown;

        /// <summary>Grey text instead of a bar: "not needed", "waits for the backup".</summary>
        public string Note;

        /// <summary>Amber text under the bar when the slot is empty because of a blocker.</summary>
        public string Blocked;

        public ThingWithComps Weapon;
        public float Current;

        public float Now;
        public string NowLabel;

        public float Ceiling;
        public string CeilingLabel;
        public string CeilingResearch;

        /// <summary>The material the best weapon needs when none is in stock, else null.</summary>
        public string CeilingMissingStuff;

        /// <summary>Current / craftable now, or a negative value when nothing is craftable now.</summary>
        public float Ratio
        {
            get { return Now > 0.01f ? Current / Now : -1f; }
        }
    }

    public sealed class PawnReadiness
    {
        public PawnAnalysis Analysis;
        public string RoleText;

        /// <summary>Why the colonist is not armed at all; no bars are drawn then.</summary>
        public string NotArmed;

        public readonly SlotReadiness Primary = new SlotReadiness();
        public readonly SlotReadiness Backup = new SlotReadiness();
        public readonly SlotReadiness Situational = new SlotReadiness();
    }

    /// <summary>One colonist's hit-chance-weighted ranged DPS at every distance.</summary>
    public sealed class FirepowerProfile
    {
        public string Name;
        public readonly float[] Dps = new float[CombatScoring.MaxDistance + 1];
        public readonly ThingWithComps[] Weapon = new ThingWithComps[CombatScoring.MaxDistance + 1];
    }

    /// <summary>The Readiness tab's data, built lazily for one snapshot.</summary>
    public sealed class ReadinessReport
    {
        public const int RoleMelee = 4;
        public static readonly string[] RoleLabels = { "CQB", "Assault", "Line", "Marksman", "Melee" };

        public readonly List<PawnReadiness> Pawns = new List<PawnReadiness>();
        public readonly List<FirepowerProfile> Firepower = new List<FirepowerProfile>();
        public readonly float[] SquadDps = new float[CombatScoring.MaxDistance + 1];
        public readonly int[] RoleCounts = new int[RoleLabels.Length];
        public readonly List<string>[] RoleNames =
        {
            new List<string>(), new List<string>(), new List<string>(), new List<string>(),
            new List<string>()
        };

        /// <summary>True when any colonist has sidearm slots, so cards reserve their rows.</summary>
        public bool AnySidearms;
    }
}
