namespace Armory
{
    /// <summary>
    /// What kind of obstacle a <see cref="Reason"/> describes. Code decides on the code;
    /// only the UI and logs read the text.
    /// </summary>
    public enum ReasonCode
    {
        None,

        // World state the player can usually fix.
        Forbidden,
        OutsideArea,
        Unreachable,
        Reserved,
        ClaimedByOther,
        NotOnMap,
        Destroyed,
        AlreadyCarried,

        // The pawn cannot use this weapon.
        Biocoded,
        PersonaBondManually,
        Bonded,
        CannotEquip,
        WrongHandType,

        // Simple Sidearms limits and player states.
        AllSlotsFull,
        MeleeSlotsFull,
        RangedSlotsFull,
        NoCarryCapacity,
        TooHeavy,
        PacifistToolsOnly,
        SimpleSidearmsForced,
        SimpleSidearmsRule,
        SimpleSidearmsUnavailable,

        // The pawn itself (plan holds).
        PawnUnavailable,
        AutomationOff,
        Drafted,
        ManualPause,
        PawnBusy
    }

    /// <summary>
    /// Why a weapon or action is blocked: a stable code for decisions plus one
    /// player-facing sentence fragment (sentence case, no trailing period).
    /// </summary>
    public sealed class Reason
    {
        public readonly ReasonCode Code;
        public readonly string Text;

        public Reason(ReasonCode code, string text)
        {
            Code = code;
            Text = string.IsNullOrEmpty(text) ? code.ToString() : CapitalizeFirst(text);
        }

        public static readonly Reason Forbidden = new Reason(ReasonCode.Forbidden, "Forbidden");
        public static readonly Reason OutsideArea =
            new Reason(ReasonCode.OutsideArea, "Outside allowed area");
        public static readonly Reason Unreachable =
            new Reason(ReasonCode.Unreachable, "No path to weapon");
        public static readonly Reason Reserved =
            new Reason(ReasonCode.Reserved, "Reserved by another job");
        public static readonly Reason NotOnMap = new Reason(ReasonCode.NotOnMap, "Not on the map");
        public static readonly Reason Destroyed = new Reason(ReasonCode.Destroyed, "Destroyed");
        public static readonly Reason AlreadyCarried =
            new Reason(ReasonCode.AlreadyCarried, "Already carried");
        public static readonly Reason PersonaBondManually =
            new Reason(ReasonCode.PersonaBondManually, "Persona weapon: bond manually");
        public static readonly Reason AllSlotsFull =
            new Reason(ReasonCode.AllSlotsFull, "All sidearm slots are full");
        public static readonly Reason MeleeSlotsFull =
            new Reason(ReasonCode.MeleeSlotsFull, "All melee sidearm slots are full");
        public static readonly Reason RangedSlotsFull =
            new Reason(ReasonCode.RangedSlotsFull, "All ranged sidearm slots are full");

        public static Reason ClaimedBy(string colonist)
        {
            return new Reason(ReasonCode.ClaimedByOther, string.IsNullOrEmpty(colonist)
                ? "Claimed by another colonist"
                : "Claimed by " + colonist);
        }

        /// <summary>True for an SS slot-count limit (not mass, not a weapon rule).</summary>
        public bool IsSlotLimit
        {
            get
            {
                return Code == ReasonCode.AllSlotsFull || Code == ReasonCode.MeleeSlotsFull ||
                       Code == ReasonCode.RangedSlotsFull;
            }
        }

        /// <summary>True when the player can fix it on the map (unforbid, area, path, job).</summary>
        public bool IsWorldState
        {
            get
            {
                return Code == ReasonCode.Forbidden || Code == ReasonCode.OutsideArea ||
                       Code == ReasonCode.Unreachable || Code == ReasonCode.Reserved ||
                       Code == ReasonCode.ClaimedByOther;
            }
        }

        public override string ToString()
        {
            return Text;
        }

        /// <summary>Display text; null stays null so "no reason" reads naturally.</summary>
        public static implicit operator string(Reason reason)
        {
            return reason == null ? null : reason.Text;
        }

        private static string CapitalizeFirst(string text)
        {
            return char.IsLower(text[0]) ? char.ToUpperInvariant(text[0]) + text.Substring(1) : text;
        }
    }
}
