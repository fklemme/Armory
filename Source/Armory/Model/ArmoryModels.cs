using System.Collections.Generic;
using Armory.Compatibility;
using RimWorld;
using Verse;

namespace Armory
{
    /// <summary>A weapon instance found on the current map, with its pawn-independent power.</summary>
    public sealed class WeaponInfo
    {
        public ThingWithComps Thing;
        public string Label;
        public bool IsRanged;
        public float Power;
        public float Range;

        /// <summary>Base market value in silver before negotiator and trade multipliers.</summary>
        public float MarketValue;

        /// <summary>Pawn-independent comparison numbers used by the Weapons table.</summary>
        public WeaponPower.ComparisonStats Comparison;
    }

    /// <summary>
    /// Def + material pair. Stuffable weapons are separate upgrade rows for each material,
    /// so owned steel knives do not count against a plasteel knife plan.
    /// </summary>
    public struct WeaponVariantKey : System.IEquatable<WeaponVariantKey>
    {
        public ThingDef Def;
        public ThingDef Stuff;

        public WeaponVariantKey(ThingDef def, ThingDef stuff)
        {
            Def = def;
            Stuff = stuff;
        }

        public bool Equals(WeaponVariantKey other)
        {
            return Def == other.Def && Stuff == other.Stuff;
        }

        public override bool Equals(object obj)
        {
            return obj is WeaponVariantKey && Equals((WeaponVariantKey)obj);
        }

        public override int GetHashCode()
        {
            int hash = Def == null ? 0 : Def.GetHashCode();
            hash = hash * 397 ^ (Stuff == null ? 0 : Stuff.GetHashCode());
            return hash;
        }

        public override string ToString()
        {
            return (Def == null ? "null" : Def.defName) + "/" +
                   (Stuff == null ? "none" : Stuff.defName);
        }
    }

    /// <summary>One craftable material variant of a weapon def.</summary>
    public sealed class WeaponVariant
    {
        public WeaponSource Source;
        public ThingDef Def;
        public ThingDef Stuff;
        public ThingWithComps Probe;
        public float Power;
        public float Range;

        /// <summary>Base market value in silver for one normal-quality copy.</summary>
        public float MarketValue;

        public string Label;

        /// <summary>Per-copy ingredients. Empty when no cost is known (owned-only def).</summary>
        public readonly List<ThingDefCountClass> Costs = new List<ThingDefCountClass>();

        public bool MaterialsAvailable;
        public int CraftableCopies = -1;
        public string CostText;
        public string FullCostText;
        public string CostTooltip;

        public WeaponVariantKey Key
        {
            get { return new WeaponVariantKey(Def, Stuff); }
        }
    }

    /// <summary>One weapon evaluated for one pawn.</summary>
    public sealed class Candidate
    {
        public WeaponInfo Weapon;
        public float Score;

        /// <summary>Null when the pawn could pick this up right now.</summary>
        public string Blocker;

        /// <summary>True when no player action can fix it (biocoded, role, bonded).</summary>
        public bool Hard;

        public string Ledger;

        public bool Ready
        {
            get { return string.IsNullOrEmpty(Blocker); }
        }
    }

    /// <summary>A sidearm slot in the plan.</summary>
    public enum WeaponSlot
    {
        Hand = 0,
        Sidearm1 = 1,
        Sidearm2 = 2
    }

    /// <summary>A weapon already carried by the pawn, with its slot-appropriate score.</summary>
    public sealed class CarriedSidearm
    {
        public ThingWithComps Thing;
        public float Score;

        /// <summary>False when Armory could not legally or safely use this carried weapon.</summary>
        public bool Usable = true;

        /// <summary>Why the carried weapon is not usable, or null.</summary>
        public string UnusableReason;
    }

    /// <summary>
    /// One weapon evaluated for a sidearm slot. Sidearm 1 is the opposite hand type;
    /// Sidearm 2 is the optional ranged complement. Kept separate from hand candidates
    /// so ranged and melee are never ranked against each other.
    /// </summary>
    public sealed class SidearmCandidate
    {
        public WeaponInfo Weapon;
        public WeaponSlot Slot = WeaponSlot.Sidearm1;

        /// <summary>Generic combat score at the pawn's preferred range.</summary>
        public float Score;

        /// <summary>
        /// Slot-specific ordering score. Equal to <see cref="Score"/> for Sidearm 1;
        /// the gap-coverage score for Sidearm 2.
        /// </summary>
        public float SlotScore;

        /// <summary>Null when the pawn could pick this up as a sidearm right now.</summary>
        public string Blocker;

        /// <summary>
        /// True when the only reason this is not ready is Simple Sidearms' slot or
        /// free-space cap, so dropping the worst carried sidearm could make room.
        /// </summary>
        public bool UpgradeAfterDrop;

        /// <summary>
        /// True when the pawn already has this weapon. Ordinary weapons are compared by
        /// def so Armory never adds a second gladius/axe; persona and unique weapons are
        /// compared by instance because different named weapons can share a def.
        /// </summary>
        public bool AlreadyCarried;

        /// <summary>Strongest covered band for Sidearm 2, or null.</summary>
        public RangeBand? ComplementBand;

        /// <summary>Relative improvement in <see cref="ComplementBand"/>, 0..N.</summary>
        public float ComplementGain;

        /// <summary>Short UI phrase such as "covers close range".</summary>
        public string ComplementText;

        /// <summary>Per-distance profile used while building Sidearm 2 candidates.</summary>
        public float[] CoverageProfile;

        public bool Ready
        {
            get { return string.IsNullOrEmpty(Blocker); }
        }
    }

    /// <summary>Hand weapon type, or Auto when Armory should derive it.</summary>
    public enum HandType
    {
        Auto = 0,
        Ranged = 1,
        Melee = 2
    }

    /// <summary>All weapon evaluations for one pawn.</summary>
    public sealed class PawnAnalysis
    {
        public Pawn Pawn;
        public ThingWithComps Current;
        public float CurrentScore;

        private readonly Dictionary<int, float> scoreCache = new Dictionary<int, float>();
        private PawnFitContext scoreCacheContext;

        /// <summary>
        /// Scores a weapon for this pawn once per analysis context. Hand, sidearm and
        /// carried-weapon checks ask for the same weapons repeatedly; reuse the result
        /// instead of rebuilding the 43-distance profile each time.
        /// </summary>
        public float CachedScore(PawnFitContext context, ThingWithComps weapon)
        {
            if (context == null || weapon == null)
            {
                return 0f;
            }
            if (!ReferenceEquals(scoreCacheContext, context))
            {
                scoreCache.Clear();
                scoreCacheContext = context;
            }

            int id = weapon.thingIDNumber;
            float score;
            if (scoreCache.TryGetValue(id, out score))
            {
                return score;
            }
            score = CombatScoring.Compute(context, weapon);
            scoreCache[id] = score;
            return score;
        }

        /// <summary>
        /// The carried weapon that logically fills the hand slot. This remains the hand
        /// while Simple Sidearms temporarily draws a sidearm.
        /// </summary>
        public ThingWithComps LogicalHand;

        public float LogicalHandScore;

        /// <summary>
        /// Resolved hand type: true for ranged, false for melee. Armory always resolves a
        /// type now; Simple Sidearms owns it when active and respected, otherwise passion,
        /// traits, skills and the player's per-pawn override do.
        /// </summary>
        public bool? RoleIsRanged;

        /// <summary>Human-readable source of <see cref="RoleIsRanged"/>.</summary>
        public string RoleSource;

        /// <summary>The player's per-pawn hand-type choice, or Auto.</summary>
        public HandType HandTypeOverride;

        /// <summary>True when Simple Sidearms is active and respected, so it owns the hand type.</summary>
        public bool HandTypeFromSimpleSidearms;

        /// <summary>True when the equipped weapon is the other type and should be swapped.</summary>
        public bool HandTypeMismatch;

        /// <summary>Resolved ranged combat role for this pawn.</summary>
        public CombatRole CombatRole;

        /// <summary>Preferred engagement distance in tiles.</summary>
        public int PreferredRange;

        /// <summary>True when the player fixed the role instead of deriving it.</summary>
        public bool RoleOverridden;

        /// <summary>Human-readable origin of <see cref="CombatRole"/>.</summary>
        public string CombatRoleSource;

        /// <summary>Null when the pawn is on the map; otherwise why they are unavailable.</summary>
        public string UnavailableReason;

        /// <summary>
        /// Why automation is not acting on this pawn, or null when it may act. Shown in
        /// the colonist list/detail so the status is never unexplained.
        /// </summary>
        public string AutomationNote;

        /// <summary>True when the note is a permanent/hard gate (pacifist, age, downed...).</summary>
        public bool AutomationBlocked;

        /// <summary>
        /// True when the pawn's bonded persona weapon is currently equipped, so Armory
        /// must not replace the hand weapon. Backups can still be managed.
        /// </summary>
        public bool HandLocked;

        public string HandLockReason;

        /// <summary>Weapons carried in the pawn's inventory (Simple Sidearms sidearms and other carried weapons).</summary>
        public readonly List<ThingWithComps> Sidearms = new List<ThingWithComps>();

        /// <summary>
        /// All combat weapons the pawn carries, including the equipped weapon. Used for
        /// set-based sidearm reconciliation so a temporarily drawn sidearm is not mistaken
        /// for a missing slot.
        /// </summary>
        public readonly List<ThingWithComps> CarriedWeapons = new List<ThingWithComps>();

        public readonly List<CarriedSidearm> CarriedSidearms = new List<CarriedSidearm>();

        public string SidearmText;

        /// <summary>
        /// True when the equipped weapon is a sidearm rather than the logical hand weapon.
        /// While the pawn is drafted Armory waits for Simple Sidearms to stow it; outside
        /// combat Armory restores the planned hand.
        /// </summary>
        public bool DrawnSidearm;

        /// <summary>
        /// True when <see cref="DrawnSidearm"/> is a combat draw. Only this state makes the
        /// planner wait; a sidearm left in hand after combat is corrected.
        /// </summary>
        public bool CombatSidearmDraw;

        public string DrawnSidearmName;

        /// <summary>
        /// True when Simple Sidearms remembers the planned hand weapon. A sidearm left
        /// in hand cannot be replaced by an unremembered hand weapon: SS would switch
        /// straight back to its remembered weapon.
        /// </summary>
        public bool PlannedHandRemembered = true;

        /// <summary>
        /// True when Simple Sidearms remembers the sidearm currently in hand. A remembered
        /// sidearm is normally SS-managed; a remembered Sidearm 2 that no longer fills a gap
        /// is still removed by restoring the hand first. An unremembered sidearm is a
        /// temporary/external weapon and is replaced by the planned hand.
        /// </summary>
        public bool CurrentSidearmRemembered = true;

        /// <summary>Simple Sidearms primary/forced state. Null when SS is absent or has no memory comp.</summary>
        public SimpleSidearmsAdapter.PawnState SidearmState;

        /// <summary>
        /// Best weapon the pawn already carries for Simple Sidearms' hand role.
        /// Used as the hand upgrade baseline so Armory does not queue a downgrade SS would undo.
        /// </summary>
        public ThingWithComps BestCarriedPrimary;

        public float BestCarriedPrimaryScore;

        /// <summary>The carried ranged weapon that logically fills the hand slot.</summary>
        public ThingWithComps RangedHand;

        /// <summary>Best opposite-type weapon already carried (Sidearm 1 baseline).</summary>
        public ThingWithComps BestCarriedBackup;

        public float BestCarriedBackupScore;

        /// <summary>Best ranged complement already carried (Sidearm 2 baseline).</summary>
        public ThingWithComps BestCarriedSidearmTwo;

        public float BestCarriedSidearmTwoScore;

        /// <summary>Gap-coverage score of the carried Sidearm 2, comparable to candidates.</summary>
        public float CarriedSidearmTwoCoverage;

        public float CarriedSidearmTwoGain;

        public RangeBand? CarriedSidearmTwoBand;

        public string CarriedSidearmTwoText;

        /// <summary>Loose weapons evaluated for Sidearm 1, best first.</summary>
        public readonly List<SidearmCandidate> SidearmCandidates = new List<SidearmCandidate>();

        /// <summary>Loose weapons evaluated for Sidearm 2, best complement first.</summary>
        public readonly List<SidearmCandidate> SidearmTwoCandidates = new List<SidearmCandidate>();

        public bool Available
        {
            get { return string.IsNullOrEmpty(UnavailableReason); }
        }

        /// <summary>
        /// True when a hand type was resolved. Armory always resolves one for analyzed
        /// pawns; the property remains for callers that still treat a missing type as
        /// "not managed".
        /// </summary>
        public bool HasRole
        {
            get { return RoleIsRanged.HasValue; }
        }

        /// <summary>True when the weapon belongs in this pawn's hand slot.</summary>
        public bool IsHandType(ThingDef def)
        {
            if (def == null)
            {
                return false;
            }
            if (!RoleIsRanged.HasValue)
            {
                return true;
            }
            return RoleIsRanged.Value ? def.IsRangedWeapon : def.IsMeleeWeapon;
        }

        /// <summary>True when the weapon belongs in this pawn's opposite-type Sidearm 1 slot.</summary>
        public bool IsBackupType(ThingDef def)
        {
            if (def == null || !RoleIsRanged.HasValue || !SimpleSidearmsAdapter.Active)
            {
                return false;
            }
            return RoleIsRanged.Value ? def.IsMeleeWeapon : def.IsRangedWeapon;
        }

        /// <summary>True when the weapon belongs in this pawn's ranged Sidearm 2 slot.</summary>
        public bool IsSidearmTwoType(ThingDef def)
        {
            return def != null && RoleIsRanged.HasValue && SimpleSidearmsAdapter.Active &&
                   def.IsRangedWeapon;
        }

        /// <summary>
        /// True when the carried Sidearm 2 closes a strong enough range gap to stay in the
        /// plan. A stale sidearm from an earlier hand or loadout is dropped.
        /// </summary>
        public bool IsCarriedSidearmTwoUseful(float threshold)
        {
            return BestCarriedSidearmTwo != null && CarriedSidearmTwoBand.HasValue &&
                   CarriedSidearmTwoGain >= threshold && CarriedSidearmTwoCoverage > 0.001f;
        }

        /// <summary>
        /// True when the equipped hand or any carried weapon already uses this def.
        /// Used to stop the planner and Demand from adding a second gladius/axe/etc.
        /// </summary>
        public bool AlreadyCarries(ThingDef def)
        {
            if (def == null)
            {
                return false;
            }
            if (Current != null && Current.def == def)
            {
                return true;
            }
            for (int i = 0; i < CarriedWeapons.Count; i++)
            {
                ThingWithComps thing = CarriedWeapons[i];
                if (thing != null && thing.def == def)
                {
                    return true;
                }
            }
            for (int i = 0; i < CarriedSidearms.Count; i++)
            {
                ThingWithComps thing = CarriedSidearms[i].Thing;
                if (thing != null && thing.def == def)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Duplicate check for a concrete candidate. Ordinary weapons are compared by def
        /// as before; persona and unique weapons are compared by instance because two
        /// different named weapons can share the same def.
        /// </summary>
        public bool AlreadyCarries(ThingWithComps weapon)
        {
            if (weapon == null || weapon.def == null)
            {
                return false;
            }

            bool unique = weapon.GetComp<CompUniqueWeapon>() != null ||
                          weapon.GetComp<CompBladelinkWeapon>() != null;
            if (!unique)
            {
                return AlreadyCarries(weapon.def);
            }

            if (Current == weapon)
            {
                return true;
            }
            for (int i = 0; i < CarriedWeapons.Count; i++)
            {
                if (CarriedWeapons[i] == weapon)
                {
                    return true;
                }
            }
            for (int i = 0; i < CarriedSidearms.Count; i++)
            {
                if (CarriedSidearms[i].Thing == weapon)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// The exact Sidearm 1 replacement target used by planner, demand and UI.
        /// A non-droppable keeper suppresses automatic replacement demand.
        /// </summary>
        public bool TryGetSidearmOneReplacement(out float score, out ThingWithComps thing)
        {
            score = BestCarriedBackupScore;
            thing = BestCarriedBackup;
            return thing != null && Eligibility.IsDroppableSidearm(thing);
        }

        /// <summary>Number of carried combat weapons of the given type, including the drawn weapon.</summary>
        public int CountCarried(bool ranged)
        {
            int count = 0;
            for (int i = 0; i < CarriedWeapons.Count; i++)
            {
                ThingWithComps thing = CarriedWeapons[i];
                if (thing == null || thing.def == null)
                {
                    continue;
                }
                if (ranged ? thing.def.IsRangedWeapon : thing.def.IsMeleeWeapon)
                {
                    count++;
                }
            }
            return count;
        }

        /// <summary>Weapons this pawn could use in the hand slot, best first. May still be blocked.</summary>
        public readonly List<Candidate> Ranked = new List<Candidate>();

        /// <summary>Hand-slot weapons this pawn can never use (biocoded elsewhere, role, bonded).</summary>
        public readonly List<Candidate> Incompatible = new List<Candidate>();

        public Candidate TopOverall
        {
            get { return Ranked.Count > 0 ? Ranked[0] : null; }
        }

        public Candidate TopReady
        {
            get
            {
                for (int i = 0; i < Ranked.Count; i++)
                {
                    if (Ranked[i].Ready)
                    {
                        return Ranked[i];
                    }
                }
                return null;
            }
        }

        public float TopDeltaPct
        {
            get { return DeltaPct(TopOverall); }
        }

        public float TopReadyDeltaPct
        {
            get { return DeltaPct(TopReady); }
        }

        public float DeltaPct(Candidate candidate)
        {
            if (candidate == null)
            {
                return 0f;
            }
            float baseline = HandBaselineScore;
            if (baseline <= 0.01f)
            {
                return 1f;
            }
            return candidate.Score / baseline - 1f;
        }

        private ThingWithComps ResolveHandBaseline(out float score)
        {
            score = 0f;
            ThingWithComps weapon = null;
            if (!RoleIsRanged.HasValue)
            {
                score = CurrentScore;
                return Current;
            }

            weapon = BestCarriedPrimary;
            score = BestCarriedPrimaryScore;
            if (LogicalHand != null && LogicalHandScore > score)
            {
                weapon = LogicalHand;
                score = LogicalHandScore;
            }
            bool currentIsHand = Current != null && !DrawnSidearm && IsHandType(Current.def);
            if (currentIsHand && CurrentScore > score)
            {
                weapon = Current;
                score = CurrentScore;
            }
            return weapon;
        }

        public ThingWithComps HandBaselineWeapon
        {
            get
            {
                float score;
                return ResolveHandBaseline(out score);
            }
        }

        /// <summary>
        /// Score the hand slot must beat. If the equipped weapon is the other type (the hand
        /// type changed, or SS has not switched yet), its score is not comparable to hand
        /// candidates and is excluded; the best carried hand weapon is the baseline instead.
        /// </summary>
        public float HandBaselineScore
        {
            get
            {
                float score;
                ResolveHandBaseline(out score);
                return score;
            }
        }
    }

    /// <summary>A weapon on the map, plus the pawns that would use it in each slot.</summary>
    public sealed class WeaponAnalysis
    {
        public WeaponInfo Weapon;

        /// <summary>Best pawn that can use it in the hand slot right now.</summary>
        public PawnAnalysis BestHandPawn;
        public float BestHandScore;

        /// <summary>Best pawn that could use it in the hand slot but is blocked.</summary>
        public PawnAnalysis BestAnyHandPawn;
        public float BestAnyHandScore;

        /// <summary>Best pawn that can carry it in the Sidearm 1 slot right now.</summary>
        public PawnAnalysis BestBackupPawn;
        public float BestBackupScore;

        /// <summary>Best pawn that could carry it in the Sidearm 1 slot but is blocked.</summary>
        public PawnAnalysis BestAnyBackupPawn;
        public float BestAnyBackupScore;

        /// <summary>Best pawn that can carry it in the Sidearm 2 slot right now.</summary>
        public PawnAnalysis BestSidearmTwoPawn;
        public float BestSidearmTwoScore;

        /// <summary>Best pawn that could carry it in the Sidearm 2 slot but is blocked.</summary>
        public PawnAnalysis BestAnySidearmTwoPawn;
        public float BestAnySidearmTwoScore;

        public string Status;
        public readonly List<Candidate> PawnCandidates = new List<Candidate>();
    }

    /// <summary>Where a demand row belongs in the tab, in action-priority order.</summary>
    public enum DemandSection
    {
        /// <summary>Recipe available now; the colony can craft it immediately.</summary>
        Craft = 0,

        /// <summary>An unfinished research project unlocks crafting.</summary>
        Research = 1,

        /// <summary>No crafting route yet; a trader is the only source.</summary>
        Buy = 2,

        /// <summary>Already owned; shown only when the player enables owned rows.</summary>
        Owned = 3
    }

    /// <summary>One colonist contributing to a demand row.</summary>
    public sealed class DemandWant
    {
        public string Colonist;
        public WeaponSlot Slot;
        public bool Hand;
        public float Gain;

        /// <summary>This colonist's contribution to the row's total score.</summary>
        public float Score;

        /// <summary>True when the pawn has no weapon for that slot, so there is no baseline.</summary>
        public bool IsNew;

        /// <summary>True when the pawn holds the other hand type, so this would switch type.</summary>
        public bool TypeSwitch;

        /// <summary>True when this def is the pawn's best option within its section.</summary>
        public bool IsTop;

        /// <summary>Weapon the pawn currently uses for that slot, or "nothing".</summary>
        public string CurrentLabel;

        /// <summary>Combat role label at planning time.</summary>
        public string Role;

        /// <summary>Preferred engagement distance at planning time.</summary>
        public int PreferredRange;
    }

    /// <summary>
    /// Ideal loadout minus owned copies for one weapon def. Rows are independent options:
    /// a colonist appears in every row that would improve their slot, so the wants of
    /// different rows overlap. Owned copies include equipped, carried and loose weapons.
    /// </summary>
    public sealed class DemandRow
    {
        public ThingDef Def;
        public ThingDef Stuff;
        public string Label;
        public int WantedHand;
        public int WantedBackup;
        public int WantedSidearmTwo;
        public int Owned;
        public int Forbidden;
        public DemandSection Section;

        /// <summary>Per-copy material cost for this variant.</summary>
        public string CostText;
        public string CostTooltip;
        public bool MaterialsAvailable = true;
        public int CraftableCopies = -1;
        public readonly List<ThingDefCountClass> Costs = new List<ThingDefCountClass>();

        /// <summary>Colonists for whom this is the best option within its section.</summary>
        public int BestCount;

        public bool CraftableNow;
        public bool Buyable;

        /// <summary>
        /// True when the recipe is unlocked, at least one copy is missing, and a valid
        /// player-owned bench is built on the current map.
        /// </summary>
        public bool CanCraft;
        public string BenchLabel;
        public string MissingResearch;

        /// <summary>Normal-quality, pawn-independent weapon strength for display.</summary>
        public float Power;

        /// <summary>Maximum firing range in tiles; zero for melee weapons.</summary>
        public float Range;

        /// <summary>
        /// Base market value in silver per copy. Normal quality for obtainable rows;
        /// the actual best copy for Owned rows.
        /// </summary>
        public float MarketValue;

        /// <summary>Sum of relative gains; used as a secondary ordering key.</summary>
        public float TotalGain;

        /// <summary>
        /// Sum of range-aware candidate scores across the contributing colonists.
        /// Primary ordering key inside a section: role fit, effective DPS and breadth
        /// all matter.
        /// </summary>
        public float TotalScore;

        /// <summary>Sum of gains that have a baseline (weapons, not empty slots).</summary>
        public float KnownGain;

        public int KnownCount;
        public int NewCount;
        public int TypeSwitchCount;

        public readonly List<DemandWant> Wants = new List<DemandWant>();

        public int Wanted
        {
            get { return WantedHand + WantedBackup + WantedSidearmTwo; }
        }

        /// <summary>Copies that can be used without player action; forbidden stock excluded.</summary>
        public int Available
        {
            get { return System.Math.Max(0, Owned - Forbidden); }
        }

        public int Need
        {
            get { return System.Math.Max(0, Wanted - Available); }
        }

        public float AverageGain
        {
            get { return KnownCount > 0 ? KnownGain / KnownCount : 0f; }
        }

        /// <summary>"Hand", "Sidearm 1", "Sidearm 2", or a combined count for display.</summary>
        public string Uses
        {
            get
            {
                if (Wanted <= 0)
                {
                    return "-";
                }
                if (WantedSidearmTwo > 0 && WantedHand == 0 && WantedBackup == 0)
                {
                    return "Sidearm 2";
                }
                if (WantedHand > 0 && WantedBackup == 0 && WantedSidearmTwo == 0)
                {
                    return "Hand";
                }
                if (WantedHand == 0 && WantedBackup > 0 && WantedSidearmTwo == 0)
                {
                    return "Sidearm 1";
                }

                string text = string.Empty;
                if (WantedHand > 0)
                {
                    text = WantedHand + " Hand";
                }
                if (WantedBackup > 0)
                {
                    text += (text.Length > 0 ? " + " : string.Empty) + WantedBackup +
                            " Sidearm 1";
                }
                if (WantedSidearmTwo > 0)
                {
                    text += (text.Length > 0 ? " + " : string.Empty) + WantedSidearmTwo +
                            " Sidearm 2";
                }
                return text;
            }
        }
    }

    /// <summary>Everything the tab draws, rebuilt on a timer.</summary>
    public sealed class ArmorySnapshot
    {
        public Map Map;
        public int BuiltTick;

        /// <summary>
        /// Tick when the build started. Pawn state is captured after this point, so an
        /// Armory action at or after this tick may not be reflected in the snapshot.
        /// </summary>
        public int StartedTick;
        public float BuiltRealtime;
        public readonly List<WeaponInfo> Weapons = new List<WeaponInfo>();
        public readonly List<PawnAnalysis> Pawns = new List<PawnAnalysis>();
        public readonly List<WeaponAnalysis> WeaponRows = new List<WeaponAnalysis>();
        public readonly List<DemandRow> Demand = new List<DemandRow>();

        /// <summary>
        /// True once the Upgrades demand was built for this snapshot. Demand is expensive
        /// and the planner never reads it, so it is built lazily by the Upgrades tab.
        /// </summary>
        public bool DemandBuilt;
    }
}
