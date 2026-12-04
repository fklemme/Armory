using System;
using System.Collections.Generic;
using System.Globalization;
using Armory.Compatibility;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace Armory.Testing
{
    /// <summary>
    /// Runs the scenario suite (<see cref="ArmoryScenario"/>) on the quicktest map, one
    /// scenario after another, driven frame by frame by <see cref="ArmoryTestDriver"/>.
    ///
    /// <para><b>Script steps</b></para>
    /// <list type="bullet">
    /// <item><c>run N</c>: unpause until N more ticks have passed.</item>
    /// <item><c>do VERB PAWN [ARG]</c>: <c>draft</c>, <c>undraft</c>, <c>sleep</c>,
    /// <c>wake</c>, <c>down</c>, <c>heal</c>, <c>equip PAWN WEAPON</c> (a player-ordered
    /// equip), <c>forbid WEAPON</c>, <c>unforbid WEAPON</c>, <c>destroy WEAPON</c>,
    /// <c>set name=value</c>, and the save-test verbs of <see cref="ArmoryTestAction"/>
    /// (<c>draw-sidearm</c>, <c>drop-sidearm</c>, <c>destroy-sidearm</c>).</item>
    /// <item><c>expect ...</c>: a check on a freshly built snapshot (see
    /// <see cref="Check"/>). A failed expectation fails the scenario but the script
    /// continues, so one run reports every mismatch.</item>
    /// </list>
    /// After the script the invariant checks of <see cref="ArmoryInvariants"/> run on
    /// the scenario's colonists; any FAIL finding or Armory error fails the scenario.
    /// WEAPON is a weapon id from the scenario or a ThingDef name (any such weapon).
    /// </summary>
    public sealed class ArmoryScenarioRunner
    {
        private enum Stage
        {
            Init,
            Next,
            Settle,
            Steps,
            Running,
            Done
        }

        private const int SettleFrames = 5;

        private readonly ArmoryTestConfig config;
        private readonly Action<string> write;
        private readonly Func<int> armoryErrorCount;
        private Stage stage = Stage.Init;
        private int stageFrame;
        private ArmoryScenarioWorld world;
        private List<ArmoryScenario> scenarios;
        private int index = -1;
        private ArmoryScenario scenario;
        private int stepIndex;
        private int scenarioStartTick;
        private int runStartTick;
        private int runTargetTick;
        private int lastNeedsTick;
        private int errorsAtStart;
        private bool snapshotFresh;
        private readonly List<string> failures = new List<string>();
        private readonly List<string> warnings = new List<string>();
        private float scenarioStartRealtime;
        private float suiteStartRealtime;

        public int Passed;
        public int Failed;
        public int Skipped;
        public int Warns;
        public readonly List<string> FailedNames = new List<string>();

        public ArmoryScenarioRunner(ArmoryTestConfig config, Action<string> write, Func<int> armoryErrorCount)
        {
            this.config = config;
            this.write = write;
            this.armoryErrorCount = armoryErrorCount;
        }

        private Map Map
        {
            get { return Find.CurrentMap; }
        }

        /// <summary>Advances the suite by one frame. Returns true when every scenario ran.</summary>
        public bool Step()
        {
            switch (stage)
            {
                case Stage.Init:
                    Init();
                    return false;
                case Stage.Next:
                    NextScenario();
                    return stage == Stage.Done;
                case Stage.Settle:
                    if (Time.frameCount - stageFrame >= SettleFrames)
                    {
                        Enter(Stage.Steps);
                    }
                    return false;
                case Stage.Steps:
                    RunSteps();
                    return false;
                case Stage.Running:
                    StepRunning();
                    return false;
            }
            return true;
        }

        private void Enter(Stage next)
        {
            stage = next;
            stageFrame = Time.frameCount;
        }

        private void Init()
        {
            suiteStartRealtime = Time.realtimeSinceStartup;
            List<string> log = new List<string>();
            world = new ArmoryScenarioWorld(Map);
            world.Prepare(log);
            for (int i = 0; i < log.Count; i++)
            {
                write("suite: " + log[i]);
            }
            List<string> problems = new List<string>();
            List<ArmoryScenario> all = ArmoryScenarioParser.ParseDirectory(config.Suite, problems);
            for (int i = 0; i < problems.Count; i++)
            {
                write("FAIL SUITE " + problems[i]);
                Failed++;
            }
            scenarios = new List<ArmoryScenario>();
            for (int i = 0; i < all.Count; i++)
            {
                if (Matches(all[i]))
                {
                    scenarios.Add(all[i]);
                }
            }
            write(string.Format("suite: {0} scenarios ({1} parsed) from {2}, profile {3}, SS {4}, PUAH {5}",
                scenarios.Count, all.Count, config.Suite, config.Profile ?? "-",
                SimpleSidearmsAdapter.Active ? "active" : "inactive",
                PickUpAndHaulAdapter.Active ? "active" : "inactive"));
            Enter(Stage.Next);
        }

        private bool Matches(ArmoryScenario candidate)
        {
            if (config.Filters.Count == 0)
            {
                return true;
            }
            for (int i = 0; i < config.Filters.Count; i++)
            {
                if (candidate.FullName.IndexOf(config.Filters[i], StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        // ---- scenario lifecycle ----------------------------------------------------------

        private void NextScenario()
        {
            index++;
            if (index >= scenarios.Count)
            {
                write("");
                write(string.Format("suite: {0} passed, {1} failed, {2} skipped in {3:0} s",
                    Passed, Failed, Skipped, Time.realtimeSinceStartup - suiteStartRealtime));
                for (int i = 0; i < FailedNames.Count; i++)
                {
                    write("suite: failed " + FailedNames[i]);
                }
                Enter(Stage.Done);
                return;
            }
            scenario = scenarios[index];
            failures.Clear();
            warnings.Clear();
            write("");
            write("=== scenario " + scenario.FullName + " (line " + scenario.Line + ") ===");
            if (!string.IsNullOrEmpty(scenario.About))
            {
                write(scenario.About);
            }

            string missing = MissingRequirement(scenario);
            if (missing != null)
            {
                Skipped++;
                write("SCENARIO SKIP " + scenario.FullName + ": needs " + missing);
                return;
            }

            List<string> problems = new List<string>(scenario.Problems);
            List<string> log = new List<string>();
            ArmoryPlanner.Reset();
            world.Build(scenario, problems, log);
            for (int i = 0; i < log.Count; i++)
            {
                write(log[i]);
            }
            for (int i = 0; i < problems.Count; i++)
            {
                failures.Add("SETUP " + problems[i]);
            }
            if (problems.Count > 0)
            {
                FinishScenario();
                return;
            }
            scenarioStartTick = Find.TickManager.TicksGame;
            scenarioStartRealtime = Time.realtimeSinceStartup;
            lastNeedsTick = scenarioStartTick;
            runStartTick = scenarioStartTick;
            errorsAtStart = armoryErrorCount();
            stepIndex = 0;
            snapshotFresh = false;
            Enter(Stage.Settle);
        }

        private string MissingRequirement(ArmoryScenario candidate)
        {
            for (int i = 0; i < candidate.Requires.Count; i++)
            {
                string requirement = candidate.Requires[i];
                bool met;
                switch (requirement)
                {
                    case "ss":
                        met = SimpleSidearmsAdapter.Active;
                        break;
                    case "no-ss":
                        met = !SimpleSidearmsAdapter.Active;
                        break;
                    case "puah":
                        met = PickUpAndHaulAdapter.Active;
                        break;
                    case "royalty":
                        met = ModsConfig.RoyaltyActive;
                        break;
                    case "ideology":
                        met = ModsConfig.IdeologyActive;
                        break;
                    case "biotech":
                        met = ModsConfig.BiotechActive;
                        break;
                    default:
                        met = false;
                        requirement = "unknown requirement " + requirement;
                        break;
                }
                if (!met)
                {
                    return requirement;
                }
            }
            return null;
        }

        private void RunSteps()
        {
            while (stepIndex < scenario.Steps.Count)
            {
                ScenarioStep step = scenario.Steps[stepIndex++];
                if (step.Kind == ScenarioStepKind.Run)
                {
                    write("run " + step.Ticks);
                    runStartTick = Find.TickManager.TicksGame;
                    runTargetTick = runStartTick + step.Ticks;
                    snapshotFresh = false;
                    Find.TickManager.CurTimeSpeed = config.Speed;
                    Enter(Stage.Running);
                    return;
                }
                string error;
                try
                {
                    error = step.Kind == ScenarioStepKind.Do ? Do(step.Args) : Check(step.Args);
                }
                catch (Exception exception)
                {
                    error = "exception: " + exception;
                }
                if (step.Kind == ScenarioStepKind.Do)
                {
                    snapshotFresh = false;
                }
                string text = string.Join(" ", step.Args);
                if (error == null)
                {
                    write("  ok   " + (step.Kind == ScenarioStepKind.Do ? "do " : "expect ") + text);
                }
                else
                {
                    string line = "line " + step.Line + ": " + (step.Kind == ScenarioStepKind.Do ? "do " : "expect ") +
                                  text + ": " + error;
                    write("  FAIL " + line);
                    failures.Add(line);
                }
            }
            FinishScenario();
        }

        private void StepRunning()
        {
            TickManager ticks = Find.TickManager;
            int now = ticks.TicksGame;
            if (now >= runTargetTick)
            {
                ticks.CurTimeSpeed = TimeSpeed.Paused;
                Enter(Stage.Steps);
                return;
            }
            if (ticks.Paused)
            {
                // Letters or forced pauses; keep going.
                ticks.CurTimeSpeed = config.Speed;
            }
            if (now - lastNeedsTick >= 2500)
            {
                lastNeedsTick = now;
                foreach (Pawn pawn in world.Pawns.Values)
                {
                    if (!pawn.Destroyed)
                    {
                        ArmoryScenarioWorld.FillNeeds(pawn);
                    }
                }
            }
        }

        private void FinishScenario()
        {
            Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
            int now = Find.TickManager.TicksGame;
            int ticks = now - scenarioStartTick;
            Map map = Map;
            ArmoryMapComponent component = map.GetComponent<ArmoryMapComponent>();
            List<ArmoryGameComponent.Decision> decisions = ArmoryGameComponent.Decisions;
            if (failures.Count == 0 || ticks > 0)
            {
                ArmorySnapshot snapshot = component.RebuildSnapshotNow();
                List<ArmoryInvariants.Finding> findings = new List<ArmoryInvariants.Finding>();
                if (ticks > 0)
                {
                    findings.AddRange(ArmoryInvariants.CheckState(map, snapshot));
                    findings.AddRange(ArmoryInvariants.CheckStuck(snapshot, decisions, scenarioStartTick, now));
                }
                findings.AddRange(ArmoryInvariants.CheckDecisions(decisions, scenarioStartTick, ticks));
                bool playerOrders = false;
                for (int i = 0; i < scenario.Steps.Count; i++)
                {
                    ScenarioStep step = scenario.Steps[i];
                    if (step.Kind == ScenarioStepKind.Do &&
                        string.Equals(step.Args[0], "equip", StringComparison.OrdinalIgnoreCase))
                    {
                        playerOrders = true;
                    }
                }
                for (int i = 0; i < findings.Count; i++)
                {
                    // The scenario itself played the player, so a manual pause is expected.
                    if (playerOrders && findings[i].Code == "MANUAL_PAUSE")
                    {
                        continue;
                    }
                    if (findings[i].Fail)
                    {
                        failures.Add("INVARIANT " + findings[i]);
                    }
                    else
                    {
                        warnings.Add("INVARIANT " + findings[i]);
                    }
                }
            }
            int errors = armoryErrorCount() - errorsAtStart;
            if (errors > 0)
            {
                failures.Add(errors + " Armory error(s) in the log during the scenario");
            }

            for (int i = 0; i < warnings.Count; i++)
            {
                write("  WARN " + warnings[i]);
            }
            Warns += warnings.Count;
            bool failed = failures.Count > 0;
            if (failed)
            {
                // Enough context to understand the failure without rerunning it.
                WriteStateAndDecisions();
                Failed++;
                FailedNames.Add(scenario.FullName + " (" + failures.Count + ": " + failures[0] + ")");
            }
            else
            {
                Passed++;
            }
            write(string.Format("SCENARIO {0} {1} ticks={2} time={3:0.0}s fails={4} warns={5}",
                failed ? "FAIL" : "PASS", scenario.FullName, ticks,
                Time.realtimeSinceStartup - scenarioStartRealtime, failures.Count, warnings.Count));
            Enter(Stage.Next);
        }

        private void WriteStateAndDecisions()
        {
            Map map = Map;
            write("  --- state at +" + (Find.TickManager.TicksGame - scenarioStartTick) + " ---");
            List<string> lines = ArmoryStateDump.Build(map, map.GetComponent<ArmoryMapComponent>().RebuildSnapshotNow());
            for (int i = 0; i < lines.Count; i++)
            {
                write("  " + lines[i]);
            }
            write("  --- decisions ---");
            List<ArmoryGameComponent.Decision> decisions = ArmoryGameComponent.Decisions;
            if (decisions != null)
            {
                for (int i = 0; i < decisions.Count; i++)
                {
                    ArmoryGameComponent.Decision d = decisions[i];
                    if (d.Tick >= scenarioStartTick)
                    {
                        write(string.Format("  +{0} {1} | {2} | {3} | {4}", d.Tick - scenarioStartTick,
                            d.Colonist, d.Kind, d.Weapon, d.Reason));
                    }
                }
            }
            snapshotFresh = true;
        }

        // ---- do ------------------------------------------------------------------------

        private string Do(string[] args)
        {
            string verb = args[0].ToLowerInvariant();
            switch (verb)
            {
                case "set":
                    return DoSet(args);
                case "dump":
                    WriteStateAndDecisions();
                    return null;
                case "forbid":
                case "unforbid":
                case "destroy":
                {
                    if (args.Length != 2)
                    {
                        return verb + " expects a weapon id";
                    }
                    ThingWithComps weapon;
                    if (!world.Weapons.TryGetValue(args[1], out weapon) || weapon.Destroyed)
                    {
                        return "no live weapon " + args[1];
                    }
                    if (verb == "destroy")
                    {
                        weapon.Destroy();
                    }
                    else
                    {
                        weapon.SetForbidden(verb == "forbid", false);
                    }
                    return null;
                }
            }

            if (args.Length < 2)
            {
                return verb + " needs a colonist";
            }
            Pawn pawn;
            if (!world.Pawns.TryGetValue(args[1], out pawn) || pawn.Destroyed)
            {
                return "no colonist " + args[1];
            }
            switch (verb)
            {
                case "draft":
                    return ArmoryScenarioWorld.ApplyState(pawn, "drafted");
                case "undraft":
                    return ArmoryScenarioWorld.ApplyState(pawn, "undrafted");
                case "sleep":
                    return ArmoryScenarioWorld.ApplyState(pawn, "asleep");
                case "wake":
                    return ArmoryScenarioWorld.ApplyState(pawn, "awake");
                case "down":
                    return ArmoryScenarioWorld.ApplyState(pawn, "downed");
                case "heal":
                    return ArmoryScenarioWorld.ApplyState(pawn, "healed");
                case "equip":
                {
                    ThingWithComps weapon;
                    if (args.Length != 3 || !world.Weapons.TryGetValue(args[2], out weapon) || !weapon.Spawned)
                    {
                        return "equip expects a colonist and a loose weapon id";
                    }
                    Job job = JobMaker.MakeJob(JobDefOf.Equip, weapon);
                    job.playerForced = true;
                    return pawn.jobs.TryTakeOrderedJob(job, JobTag.Misc) ? null : "the colonist refused the order";
                }
            }
            ArmoryTestAction action = new ArmoryTestAction
            {
                Verb = verb,
                Colonist = pawn.LabelShort,
                Argument = args.Length > 2 ? args[2].ToLowerInvariant() : null
            };
            string result = action.Apply(Map);
            if (result == null && action.Outcome != null)
            {
                write("       " + action.Outcome);
            }
            return result;
        }

        private static string DoSet(string[] args)
        {
            for (int i = 1; i < args.Length; i++)
            {
                int eq = args[i].IndexOf('=');
                if (eq <= 0)
                {
                    return "set expects name=value";
                }
                string name = args[i].Substring(0, eq);
                string text = args[i].Substring(eq + 1);
                System.Reflection.FieldInfo field = typeof(ArmorySettings).GetField(name,
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public |
                    System.Reflection.BindingFlags.IgnoreCase);
                if (field == null)
                {
                    return "unknown setting " + name;
                }
                object value = field.FieldType.IsEnum
                    ? Enum.Parse(field.FieldType, text, true)
                    : Convert.ChangeType(text, field.FieldType, CultureInfo.InvariantCulture);
                field.SetValue(ArmoryMod.Settings, value);
            }
            return null;
        }

        // ---- expect ----------------------------------------------------------------------

        /// <summary>
        /// Evaluates one expectation. Returns null when it holds, otherwise what was found.
        /// <list type="bullet">
        /// <item><c>PAWN hand WEAPON|none</c>, <c>PAWN carries WEAPON</c> (inventory),
        /// <c>PAWN holds WEAPON</c> (hand or inventory), <c>PAWN lacks WEAPON</c>,
        /// <c>PAWN weapons [op]N</c> (held count; op is =, &lt;=, &gt;=, &lt; or &gt;).</item>
        /// <item><c>PAWN hold CODE|none</c>: the plan's hold reason code.</item>
        /// <item><c>PAWN next ACTION|none [WEAPON]</c>: the plan's first step.</item>
        /// <item><c>PAWN step ACTION [WEAPON]</c>: any plan step.</item>
        /// <item><c>PAWN waits</c> / <c>PAWN waits-not</c>: the first step waits for the colonist.</item>
        /// <item><c>PAWN slot SLOT WEAPON|empty</c>: what the plan sees in Hand/Sidearm1/Sidearm2.</item>
        /// <item><c>PAWN blocked SLOT CODE|none</c>: the slot's blocker code.</item>
        /// <item><c>PAWN reason WEAPON CODE|none</c>: the plan's blocker for that weapon.</item>
        /// <item><c>PAWN role ROLE|melee</c>: the resolved combat role.</item>
        /// <item><c>PAWN decisions [op]N [KIND]</c>: decisions since the scenario started.</item>
        /// <item><c>PAWN quiet</c>: no decision during the last run.</item>
        /// <item><c>WEAPON floor</c> / <c>WEAPON gone</c> / <c>WEAPON forbidden</c> /
        /// <c>WEAPON allowed</c>: the state of a scenario weapon.</item>
        /// </list>
        /// </summary>
        private string Check(string[] args)
        {
            if (args.Length < 2)
            {
                return "expect needs a subject and a check";
            }
            string check = args[1].ToLowerInvariant();
            ThingWithComps subjectWeapon;
            if (world.Weapons.TryGetValue(args[0], out subjectWeapon))
            {
                return CheckWeapon(subjectWeapon, check);
            }
            Pawn pawn;
            if (!world.Pawns.TryGetValue(args[0], out pawn))
            {
                return "unknown colonist or weapon " + args[0];
            }
            string arg = args.Length > 2 ? args[2] : null;
            string arg2 = args.Length > 3 ? args[3] : null;
            switch (check)
            {
                case "hand":
                {
                    ThingWithComps primary = pawn.equipment == null ? null : pawn.equipment.Primary;
                    if (IsNone(arg))
                    {
                        return primary == null ? null : "holds " + Label(primary);
                    }
                    return MatchesWeapon(primary, arg) ? null : "hand is " + Label(primary);
                }
                case "carries":
                case "holds":
                case "lacks":
                {
                    List<ThingWithComps> held = ArmoryInvariants.HeldWeapons(pawn);
                    bool found = false;
                    for (int i = 0; i < held.Count; i++)
                    {
                        if ((check != "carries" || held[i] != pawn.equipment.Primary) && MatchesWeapon(held[i], arg))
                        {
                            found = true;
                        }
                    }
                    if (found == (check != "lacks"))
                    {
                        return null;
                    }
                    return "held: " + ArmoryStateDump.DescribeHeld(pawn);
                }
                case "weapons":
                {
                    int count = ArmoryInvariants.HeldWeapons(pawn).Count;
                    return Compare(count, arg) ? null : count + " held: " + ArmoryStateDump.DescribeHeld(pawn);
                }
                case "decisions":
                {
                    int count = CountDecisions(pawn, scenarioStartTick, arg2);
                    return Compare(count, arg) ? null : count + " decisions";
                }
                case "quiet":
                {
                    int count = CountDecisions(pawn, runStartTick, null);
                    return count == 0 ? null : count + " decisions during the last run";
                }
            }

            PawnAnalysis analysis = Analysis(pawn);
            if (analysis == null)
            {
                return "not in the snapshot";
            }
            PawnPlan plan = analysis.Plan;
            if (plan == null)
            {
                return "no plan";
            }
            switch (check)
            {
                case "hold":
                    if (IsNone(arg))
                    {
                        return plan.Hold == null ? null : "hold " + plan.Hold.Code + " (" + plan.Hold.Text + ")";
                    }
                    return plan.Hold != null && CodeIs(plan.Hold.Code, arg) ? null
                        : "hold " + (plan.Hold == null ? "none" : plan.Hold.Code + " (" + plan.Hold.Text + ")");
                case "next":
                {
                    PlanStep next = plan.Next;
                    if (IsNone(arg))
                    {
                        return next == null ? null : "next " + next.Describe();
                    }
                    return next != null && StepMatches(next, arg, arg2) ? null
                        : "next " + (next == null ? "none" : next.Describe()) + DescribeSlots(plan);
                }
                case "step":
                    for (int i = 0; i < plan.Steps.Count; i++)
                    {
                        if (StepMatches(plan.Steps[i], arg, arg2))
                        {
                            return null;
                        }
                    }
                    return "steps: " + DescribeSteps(plan) + DescribeSlots(plan);
                case "waits":
                    return plan.Next != null && plan.Next.Wait != null ? null
                        : "next " + (plan.Next == null ? "none" : plan.Next.Describe());
                case "waits-not":
                    return plan.Next == null || plan.Next.Wait == null ? null : "next " + plan.Next.Describe();
                case "slot":
                {
                    WeaponSlot slot;
                    if (!Enum.TryParse(arg, true, out slot))
                    {
                        return "unknown slot " + arg;
                    }
                    ThingWithComps carried = plan.For(slot).Carried;
                    if (IsNone(arg2) || string.Equals(arg2, "empty", StringComparison.OrdinalIgnoreCase))
                    {
                        return carried == null ? null : slot + " is " + Label(carried);
                    }
                    return MatchesWeapon(carried, arg2) ? null : slot + " is " + Label(carried);
                }
                case "blocked":
                {
                    WeaponSlot slot;
                    if (!Enum.TryParse(arg, true, out slot))
                    {
                        return "unknown slot " + arg;
                    }
                    SlotPlan slotPlan = plan.For(slot);
                    Reason blocked = slotPlan.Blocked;
                    if (IsNone(arg2))
                    {
                        return blocked == null ? null : slot + " blocked " + blocked.Code + " (" + blocked.Text + ")";
                    }
                    return blocked != null && CodeIs(blocked.Code, arg2) ? null
                        : slot + " blocked " + (blocked == null ? "none" : blocked.Code + " (" + blocked.Text + ") on " +
                                                slotPlan.BlockedWeapon) + DescribeSlots(plan);
                }
                case "reason":
                {
                    ThingWithComps weapon;
                    if (arg == null || !world.Weapons.TryGetValue(arg, out weapon))
                    {
                        return "reason expects a weapon id";
                    }
                    Reason reason = plan.ReasonFor(weapon);
                    if (reason == null)
                    {
                        // Candidate tables carry blockers the plan did not need to check.
                        reason = CandidateBlocker(analysis, weapon);
                    }
                    if (IsNone(arg2))
                    {
                        return reason == null ? null : reason.Code + " (" + reason.Text + ")";
                    }
                    return reason != null && CodeIs(reason.Code, arg2) ? null
                        : reason == null ? "no blocker" : reason.Code + " (" + reason.Text + ")";
                }
                case "role":
                {
                    string role = !analysis.RoleIsRanged.HasValue ? "none"
                        : analysis.RoleIsRanged.Value ? analysis.CombatRole.ToString() : "melee";
                    return string.Equals(role, arg, StringComparison.OrdinalIgnoreCase) ? null : "role " + role;
                }
            }
            return "unknown check " + check;
        }

        private string CheckWeapon(ThingWithComps weapon, string check)
        {
            switch (check)
            {
                case "floor":
                    return weapon.Spawned ? null : Where(weapon);
                case "gone":
                    return weapon.Destroyed ? null : Where(weapon);
                case "forbidden":
                    return weapon.IsForbidden(Faction.OfPlayer) ? null : "allowed, " + Where(weapon);
                case "allowed":
                    return !weapon.IsForbidden(Faction.OfPlayer) ? null : "forbidden, " + Where(weapon);
            }
            return "unknown weapon check " + check;
        }

        private static string Where(ThingWithComps weapon)
        {
            if (weapon.Destroyed)
            {
                return "destroyed";
            }
            if (weapon.Spawned)
            {
                return "on the floor at " + weapon.Position;
            }
            IThingHolder holder = weapon.ParentHolder;
            while (holder != null && !(holder is Pawn))
            {
                holder = holder.ParentHolder;
            }
            Pawn pawn = holder as Pawn;
            return pawn != null ? "held by " + pawn.LabelShort : "in " + weapon.ParentHolder;
        }

        private PawnAnalysis Analysis(Pawn pawn)
        {
            ArmoryMapComponent component = Map.GetComponent<ArmoryMapComponent>();
            ArmorySnapshot snapshot = snapshotFresh ? component.PeekSnapshot() : component.RebuildSnapshotNow();
            snapshotFresh = true;
            for (int i = 0; i < snapshot.Pawns.Count; i++)
            {
                if (snapshot.Pawns[i].Pawn == pawn)
                {
                    return snapshot.Pawns[i];
                }
            }
            return null;
        }

        private static Reason CandidateBlocker(PawnAnalysis analysis, ThingWithComps weapon)
        {
            List<Candidate>[] lists = { analysis.Ranked, analysis.Incompatible };
            for (int l = 0; l < lists.Length; l++)
            {
                for (int i = 0; i < lists[l].Count; i++)
                {
                    if (lists[l][i].Weapon != null && lists[l][i].Weapon.Thing == weapon)
                    {
                        return lists[l][i].Blocker;
                    }
                }
            }
            List<SidearmCandidate>[] sidearms = { analysis.SidearmCandidates, analysis.SidearmTwoCandidates };
            for (int l = 0; l < sidearms.Length; l++)
            {
                for (int i = 0; i < sidearms[l].Count; i++)
                {
                    if (sidearms[l][i].Weapon != null && sidearms[l][i].Weapon.Thing == weapon)
                    {
                        return sidearms[l][i].Blocker;
                    }
                }
            }
            return null;
        }

        private bool StepMatches(PlanStep step, string action, string weapon)
        {
            PlanAction wanted;
            if (!Enum.TryParse(action, true, out wanted) || step.Action != wanted)
            {
                return false;
            }
            if (weapon == null)
            {
                return true;
            }
            return MatchesWeapon(step.Target, weapon) || step.Target == null && MatchesWeapon(step.Drop, weapon);
        }

        /// <summary>A scenario weapon id (that exact thing) or a ThingDef name (any such weapon).</summary>
        private bool MatchesWeapon(Thing thing, string token)
        {
            if (thing == null || token == null)
            {
                return false;
            }
            ThingWithComps weapon;
            if (world.Weapons.TryGetValue(token, out weapon))
            {
                return thing == weapon;
            }
            return string.Equals(thing.def.defName, token, StringComparison.OrdinalIgnoreCase);
        }

        private int CountDecisions(Pawn pawn, int sinceTick, string kind)
        {
            int count = 0;
            List<ArmoryGameComponent.Decision> decisions = ArmoryGameComponent.Decisions;
            if (decisions == null)
            {
                return 0;
            }
            for (int i = 0; i < decisions.Count; i++)
            {
                ArmoryGameComponent.Decision d = decisions[i];
                if (d.Tick >= sinceTick && d.Colonist == pawn.LabelShort &&
                    (kind == null || string.Equals(d.Kind.ToString(), kind, StringComparison.OrdinalIgnoreCase)))
                {
                    count++;
                }
            }
            return count;
        }

        private static bool Compare(int value, string spec)
        {
            if (string.IsNullOrEmpty(spec))
            {
                return false;
            }
            string op = "=";
            foreach (string candidate in new[] { "<=", ">=", "<", ">", "=" })
            {
                if (spec.StartsWith(candidate))
                {
                    op = candidate;
                    spec = spec.Substring(candidate.Length);
                    break;
                }
            }
            int expected;
            if (!int.TryParse(spec, NumberStyles.Integer, CultureInfo.InvariantCulture, out expected))
            {
                return false;
            }
            switch (op)
            {
                case "<=":
                    return value <= expected;
                case ">=":
                    return value >= expected;
                case "<":
                    return value < expected;
                case ">":
                    return value > expected;
                default:
                    return value == expected;
            }
        }

        private static bool CodeIs(ReasonCode code, string text)
        {
            return string.Equals(code.ToString(), text, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsNone(string text)
        {
            return text == null || string.Equals(text, "none", StringComparison.OrdinalIgnoreCase);
        }

        private string Label(Thing thing)
        {
            if (thing == null)
            {
                return "none";
            }
            foreach (KeyValuePair<string, ThingWithComps> pair in world.Weapons)
            {
                if (pair.Value == thing)
                {
                    return pair.Key + " (" + ArmoryStateDump.Label(thing) + ")";
                }
            }
            return ArmoryStateDump.Label(thing);
        }

        private static string DescribeSteps(PawnPlan plan)
        {
            if (plan.Steps.Count == 0)
            {
                return "none";
            }
            List<string> parts = new List<string>();
            for (int i = 0; i < plan.Steps.Count; i++)
            {
                parts.Add(plan.Steps[i].Describe());
            }
            return string.Join("; ", parts.ToArray());
        }

        private string DescribeSlots(PawnPlan plan)
        {
            List<string> parts = new List<string>();
            foreach (SlotPlan slot in new[] { plan.Hand, plan.Sidearm1, plan.Sidearm2 })
            {
                string text = slot.Slot + "=" + Label(slot.Carried);
                if (slot.Blocked != null)
                {
                    text += " blocked " + slot.Blocked.Code + " on " + slot.BlockedWeapon;
                }
                else if (!string.IsNullOrEmpty(slot.Note))
                {
                    text += " (" + slot.Note + ")";
                }
                parts.Add(text);
            }
            return " | hold " + (plan.Hold == null ? "none" : plan.Hold.Code.ToString()) + " | " +
                   string.Join(", ", parts.ToArray());
        }
    }
}
