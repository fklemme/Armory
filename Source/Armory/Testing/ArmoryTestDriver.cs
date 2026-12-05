using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using RimWorld;
using UnityEngine;
using Verse;

namespace Armory.Testing
{
    /// <summary>
    /// Scripted save test, shipped in the normal DLL but inert unless the active save-data
    /// folder contains <c>armory-test.txt</c>. tools/Test-Armory.ps1 creates an isolated
    /// folder with that file, so the player's own profile never arms it.
    ///
    /// Sequence: -quicktest map -> load the configured save -> dump state -> apply
    /// setting overrides -> run N ticks (optional periodic dumps) -> dump, decisions,
    /// invariant checks -> optional screenshots of Armory views -> quit.
    /// Everything goes to <c>armory-test-report.txt</c> next to the marker; the last
    /// line is <c>ARMORY TEST DONE result=...</c>.
    /// </summary>
    [StaticConstructorOnStartup]
    public static class ArmoryTestBootstrap
    {
        public const string MarkerFile = "armory-test.txt";
        public const string ReportFile = "armory-test-report.txt";

        static ArmoryTestBootstrap()
        {
            try
            {
                string marker = Path.Combine(GenFilePaths.SaveDataFolderPath, MarkerFile);
                if (!File.Exists(marker))
                {
                    return;
                }
                // A scripted run usually sits behind other windows; without this Unity
                // stops updating (and the game stops ticking) when it loses focus.
                Application.runInBackground = true;
                GameObject go = new GameObject("ArmoryTestDriver");
                UnityEngine.Object.DontDestroyOnLoad(go);
                ArmoryTestDriver driver = go.AddComponent<ArmoryTestDriver>();
                driver.Configure(ArmoryTestConfig.Load(marker));
                Log.Message("[Armory] test driver armed by " + marker);
            }
            catch (Exception exception)
            {
                Log.Error("[Armory] test driver bootstrap failed: " + exception);
            }
        }
    }

    /// <summary>key=value lines from the marker file. Unknown keys are reported, not ignored.</summary>
    public sealed class ArmoryTestConfig
    {
        public string Save;
        /// <summary>Scenario folder: run the regression suite instead of loading a save.</summary>
        public string Suite;
        /// <summary>Mod profile name, only for the report.</summary>
        public string Profile;
        /// <summary>Substrings of "file/scenario" names to run; empty runs all.</summary>
        public readonly List<string> Filters = new List<string>();
        public int Ticks;
        public int DumpEvery;
        public TimeSpeed Speed = TimeSpeed.Ultrafast;
        public bool Quit = true;
        public readonly Dictionary<string, string> SettingOverrides =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Each entry is "View" or "View:Colonist".</summary>
        public readonly List<string> Captures = new List<string>();
        public readonly List<string> Problems = new List<string>();
        /// <summary>Scenario steps, applied when the run reaches their tick offset.</summary>
        public readonly List<ArmoryTestAction> Actions = new List<ArmoryTestAction>();

        public static ArmoryTestConfig Load(string path)
        {
            ArmoryTestConfig config = new ArmoryTestConfig();
            string[] lines = File.ReadAllLines(path);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim().TrimStart('﻿');
                if (line.Length == 0 || line.StartsWith("#"))
                {
                    continue;
                }
                int eq = line.IndexOf('=');
                if (eq <= 0)
                {
                    config.Problems.Add("ignored line without '=': " + line);
                    continue;
                }
                string key = line.Substring(0, eq).Trim();
                string value = line.Substring(eq + 1).Trim();
                config.Apply(key, value);
            }
            if (string.IsNullOrEmpty(config.Save) && string.IsNullOrEmpty(config.Suite))
            {
                config.Problems.Add("missing save=<name> or suite=<folder>");
            }
            return config;
        }

        private void Apply(string key, string value)
        {
            switch (key.ToLowerInvariant())
            {
                case "save":
                    Save = Path.GetFileNameWithoutExtension(value);
                    return;
                case "suite":
                    Suite = value;
                    return;
                case "profile":
                    Profile = value;
                    return;
                case "filter":
                    foreach (string part in value.Split(';'))
                    {
                        if (part.Trim().Length > 0)
                        {
                            Filters.Add(part.Trim());
                        }
                    }
                    return;
                case "ticks":
                    Ticks = ParseInt(key, value);
                    return;
                case "dumpevery":
                    DumpEvery = ParseInt(key, value);
                    return;
                case "speed":
                    TimeSpeed speed;
                    if (Enum.TryParse(value, true, out speed))
                    {
                        Speed = speed;
                    }
                    else
                    {
                        Problems.Add("unknown speed " + value);
                    }
                    return;
                case "quit":
                    Quit = !string.Equals(value, "false", StringComparison.OrdinalIgnoreCase);
                    return;
                case "action":
                    ArmoryTestAction action = ArmoryTestAction.Parse(value);
                    if (action == null)
                    {
                        Problems.Add("bad action (expected tick|verb|colonist[|arg]): " + value);
                    }
                    else
                    {
                        Actions.Add(action);
                    }
                    return;
                case "capture":
                    foreach (string part in value.Split(';'))
                    {
                        if (part.Trim().Length > 0)
                        {
                            Captures.Add(part.Trim());
                        }
                    }
                    return;
            }
            if (key.StartsWith("set.", StringComparison.OrdinalIgnoreCase))
            {
                SettingOverrides[key.Substring(4)] = value;
                return;
            }
            Problems.Add("unknown key " + key);
        }

        private int ParseInt(string key, string value)
        {
            int result;
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out result))
            {
                Problems.Add(key + " is not an integer: " + value);
            }
            return result;
        }
    }

    public class ArmoryTestDriver : MonoBehaviour
    {
        private enum Stage
        {
            WaitQuicktest,
            WaitLoad,
            Suite,
            Settle,
            Run,
            Capture,
            Finish,
            Done
        }

        private const int SettleFrames = 120;
        private const int CaptureFrames = 45;

        private ArmoryTestConfig config;
        private Stage stage = Stage.WaitQuicktest;
        private int stageFrame;
        private int startTick;
        private int nextDump;
        private int captureIndex;
        private bool captureShot;
        private bool captureOpened;
        private int errors;
        private int armoryErrors;
        private int fails;
        private int warns;
        private StreamWriter report;
        private ArmoryScenarioRunner suite;

        public void Configure(ArmoryTestConfig value)
        {
            config = value;
            string path = Path.Combine(GenFilePaths.SaveDataFolderPath, ArmoryTestBootstrap.ReportFile);
            report = new StreamWriter(path, false) { AutoFlush = true };
            Write("Armory test report, " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss",
                CultureInfo.InvariantCulture));
            Write("config: save=" + config.Save + " suite=" + config.Suite + " profile=" + config.Profile + " ticks=" + config.Ticks + " speed=" +
                  config.Speed + " dumpEvery=" + config.DumpEvery + " captures=" +
                  string.Join(";", config.Captures.ToArray()));
            for (int i = 0; i < config.Problems.Count; i++)
            {
                Write("WARN CONFIG " + config.Problems[i]);
                warns++;
            }
            Application.logMessageReceivedThreaded += OnLog;
        }

        private void OnLog(string message, string stackTrace, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception)
            {
                return;
            }
            errors++;
            if ((message != null && message.Contains("Armory")) ||
                (stackTrace != null && stackTrace.Contains("Armory.")))
            {
                armoryErrors++;
                lock (this)
                {
                    if (report != null)
                    {
                        report.WriteLine("FAIL ERROR " + FirstLine(message));
                    }
                }
            }
        }

        private void Update()
        {
            try
            {
                Step();
            }
            catch (Exception exception)
            {
                Write("FAIL DRIVER " + exception);
                fails++;
                Finish();
            }
        }

        private void Step()
        {
            if (stage == Stage.Done || config == null)
            {
                return;
            }
            // RimWorld re-applies its own "run in background" preference on load.
            if (!Application.runInBackground)
            {
                Application.runInBackground = true;
            }
            if (stage == Stage.WaitQuicktest)
            {
                if (string.IsNullOrEmpty(config.Save) && string.IsNullOrEmpty(config.Suite))
                {
                    fails++;
                    Finish();
                    return;
                }
                if (Current.Game == null || Find.CurrentMap == null ||
                    Find.CurrentMap.mapPawns.FreeColonists.Count == 0)
                {
                    return;
                }
                if (!string.IsNullOrEmpty(config.Suite))
                {
                    // The suite builds its colonies on the quicktest map itself.
                    suite = new ArmoryScenarioRunner(config, Write, () => armoryErrors);
                    Enter(Stage.Suite);
                    return;
                }
                // Load from the play scene once the quicktest map exists; loading from the
                // entry scene leaves the world grid half-initialised.
                string save = config.Save;
                LongEventHandler.QueueLongEvent(
                    delegate { SavedGameLoaderNow.LoadGameFromSaveFileNow(save); },
                    "LoadingLongEvent", false, null);
                Enter(Stage.WaitLoad);
                return;
            }
            if (stage == Stage.WaitLoad)
            {
                if (Time.frameCount - stageFrame > 60 * 600)
                {
                    Write("FAIL LOAD timed out loading " + config.Save);
                    fails++;
                    Finish();
                    return;
                }
                // The long event finishing is the reliable "save loaded" signal; the map
                // id can repeat the quicktest map's id.
                if (LongEventHandler.AnyEventNowOrWaiting || Current.Game == null ||
                    Find.CurrentMap == null)
                {
                    return;
                }
                Write("loaded " + config.Save + " at tick " + Find.TickManager.TicksGame);
                Enter(Stage.Settle);
                return;
            }
            if (stage == Stage.Suite)
            {
                if (suite.Step())
                {
                    fails += suite.Failed;
                    warns += suite.Warns;
                    Finish();
                }
                return;
            }
            if (stage == Stage.Settle)
            {
                if (Time.frameCount - stageFrame < SettleFrames)
                {
                    return;
                }
                Dump("start");
                ApplyOverrides();
                startTick = Find.TickManager.TicksGame;
                nextDump = config.DumpEvery > 0 ? startTick + config.DumpEvery : int.MaxValue;
                if (config.Ticks > 0)
                {
                    Find.TickManager.CurTimeSpeed = config.Speed;
                }
                Enter(Stage.Run);
                return;
            }
            if (stage == Stage.Run)
            {
                int now = Find.TickManager.TicksGame;
                if (now - startTick >= config.Ticks)
                {
                    Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
                    Report();
                    Enter(Stage.Capture);
                    return;
                }
                if (Find.TickManager.Paused)
                {
                    // Letters, forced pauses or a raid may pause the game; keep going.
                    Find.TickManager.CurTimeSpeed = config.Speed;
                }
                for (int i = 0; i < config.Actions.Count; i++)
                {
                    ArmoryTestAction action = config.Actions[i];
                    if (!action.Done && now - startTick >= action.Tick)
                    {
                        action.Done = true;
                        string result = action.Apply(Find.CurrentMap);
                        bool ok = result == null;
                        if (!ok)
                        {
                            warns++;
                        }
                        Write(string.Format("{0}action +{1} {2} {3}{4}: {5}",
                            ok ? "" : "WARN ACTION ", now - startTick, action.Verb, action.Colonist,
                            string.IsNullOrEmpty(action.Argument) ? "" : " " + action.Argument,
                            ok ? action.Outcome : result));
                    }
                }
                if (now >= nextDump)
                {
                    nextDump += config.DumpEvery;
                    Dump("tick +" + (now - startTick));
                }
                return;
            }
            if (stage == Stage.Capture)
            {
                StepCapture();
                return;
            }
            if (stage == Stage.Finish && Time.frameCount - stageFrame > 30)
            {
                stage = Stage.Done;
                if (config.Quit)
                {
                    Application.Quit();
                }
            }
        }

        private void StepCapture()
        {
            if (captureIndex >= config.Captures.Count)
            {
                Finish();
                return;
            }
            if (!captureOpened)
            {
                captureOpened = true;
                stageFrame = Time.frameCount;
                string[] parts = config.Captures[captureIndex].Split(':');
                string view = parts[0].Trim();
                string pawn = parts.Length > 1 ? parts[1].Trim() : null;
                if (!OpenView(view, pawn))
                {
                    Write("WARN CAPTURE cannot show " + config.Captures[captureIndex]);
                    warns++;
                    NextCapture();
                }
                return;
            }
            int frames = Time.frameCount - stageFrame;
            if (frames < CaptureFrames)
            {
                // Give lazily built content (demand rows, snapshot jobs) time to appear.
                return;
            }
            if (!captureShot && frames < CaptureFrames * 40 && LazyContentPending())
            {
                return;
            }
            if (!captureShot)
            {
                CloseDebugWindows();
                string name = "armory-" + Sanitize(config.Captures[captureIndex]) + ".png";
                string path = Path.Combine(GenFilePaths.SaveDataFolderPath, name);
                ScreenCapture.CaptureScreenshot(path);
                Write("screenshot " + path);
                captureShot = true;
                return;
            }
            if (frames > CaptureFrames + 10)
            {
                NextCapture();
            }
        }

        /// <summary>True while the open tab is still building its lazy content.</summary>
        private static bool LazyContentPending()
        {
            Map map = Find.CurrentMap;
            ArmoryMapComponent component = map == null ? null : map.GetComponent<ArmoryMapComponent>();
            return component != null &&
                   (component.SnapshotUpdating || component.UpgradesUpdating ||
                    component.ReadinessUpdating);
        }

        private void NextCapture()
        {
            captureIndex++;
            captureShot = false;
            captureOpened = false;
        }

        private bool OpenView(string view, string pawn)
        {
            MainButtonDef def = DefDatabase<MainButtonDef>.GetNamedSilentFail("Armory");
            if (def == null)
            {
                return false;
            }
            if (Find.MainTabsRoot.OpenTab != def)
            {
                Find.MainTabsRoot.SetCurrentTab(def, false);
            }
            MainTabWindow_Armory window = def.TabWindow as MainTabWindow_Armory;
            ArmoryMapComponent component = Find.CurrentMap.GetComponent<ArmoryMapComponent>();
            return window != null && component != null &&
                   window.ShowForCapture(view, pawn, component.PeekSnapshot());
        }

        private void ApplyOverrides()
        {
            ArmorySettings settings = ArmoryMod.Settings;
            foreach (KeyValuePair<string, string> pair in config.SettingOverrides)
            {
                FieldInfo field = typeof(ArmorySettings).GetField(pair.Key,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);
                if (field == null)
                {
                    Write("WARN CONFIG unknown setting " + pair.Key);
                    warns++;
                    continue;
                }
                try
                {
                    object value = field.FieldType.IsEnum
                        ? Enum.Parse(field.FieldType, pair.Value, true)
                        : Convert.ChangeType(pair.Value, field.FieldType, CultureInfo.InvariantCulture);
                    field.SetValue(settings, value);
                    Write("setting " + field.Name + " = " + value);
                }
                catch (Exception exception)
                {
                    Write("WARN CONFIG cannot set " + pair.Key + ": " + exception.Message);
                    warns++;
                }
            }
        }

        private void Dump(string label)
        {
            Map map = Find.CurrentMap;
            ArmoryMapComponent component = map == null ? null : map.GetComponent<ArmoryMapComponent>();
            if (component == null)
            {
                Write("WARN DUMP no Armory map component");
                warns++;
                return;
            }
            Write("");
            Write("=== state " + label + " ===");
            List<string> lines = ArmoryStateDump.Build(map, component.RebuildSnapshotNow());
            for (int i = 0; i < lines.Count; i++)
            {
                Write(lines[i]);
            }
        }

        private void Report()
        {
            Dump("end");
            int ticks = Find.TickManager.TicksGame - startTick;

            Write("");
            Write("=== decisions (" + ticks + " ticks) ===");
            List<ArmoryGameComponent.Decision> decisions = ArmoryGameComponent.Decisions;
            int shown = 0;
            if (decisions != null)
            {
                for (int i = 0; i < decisions.Count; i++)
                {
                    ArmoryGameComponent.Decision d = decisions[i];
                    if (d.Tick < startTick)
                    {
                        continue;
                    }
                    shown++;
                    Write(string.Format("+{0} {1} | {2} | {3} | {4}", d.Tick - startTick,
                        d.Colonist, d.Kind, d.Weapon, d.Reason));
                }
            }
            if (shown == 0)
            {
                Write("none");
            }

            Write("");
            Write("=== checks ===");
            Map map = Find.CurrentMap;
            ArmoryMapComponent component = map.GetComponent<ArmoryMapComponent>();
            List<ArmoryInvariants.Finding> findings = new List<ArmoryInvariants.Finding>();
            if (ticks > 0)
            {
                // A loaded save may hold leftovers that need a run to be repaired; only
                // judge the state after Armory had time to act.
                findings.AddRange(ArmoryInvariants.CheckState(map, component.PeekSnapshot()));
                findings.AddRange(ArmoryInvariants.CheckStuck(component.PeekSnapshot(), decisions,
                    startTick, Find.TickManager.TicksGame));
            }
            findings.AddRange(ArmoryInvariants.CheckDecisions(decisions, startTick, ticks));
            for (int i = 0; i < findings.Count; i++)
            {
                Write(findings[i].ToString());
                if (findings[i].Fail)
                {
                    fails++;
                }
                else
                {
                    warns++;
                }
            }
            if (findings.Count == 0)
            {
                Write("no findings");
            }
        }

        private void Finish()
        {
            if (stage == Stage.Finish || stage == Stage.Done)
            {
                return;
            }
            Application.logMessageReceivedThreaded -= OnLog;
            fails += armoryErrors;
            Write("");
            Write(string.Format("errors in log: {0} total, {1} from Armory", errors, armoryErrors));
            string counts = suite == null ? "" : string.Format(" passed={0} failed={1} skipped={2}",
                suite.Passed, suite.Failed, suite.Skipped);
            Write(string.Format("ARMORY TEST DONE result={0} fails={1} warns={2}{3}",
                fails > 0 ? "FAIL" : "PASS", fails, warns, counts));
            lock (this)
            {
                report.Close();
                report = null;
            }
            Enter(Stage.Finish);
        }

        private void Enter(Stage next)
        {
            stage = next;
            stageFrame = Time.frameCount;
        }

        private void Write(string line)
        {
            lock (this)
            {
                if (report != null)
                {
                    report.WriteLine(line);
                }
            }
            if (line.Length > 0)
            {
                Log.Message("[Armory] test: " + line);
            }
        }

        private static void CloseDebugWindows()
        {
            for (int i = Find.WindowStack.Windows.Count - 1; i >= 0; i--)
            {
                Window window = Find.WindowStack.Windows[i];
                string name = window.GetType().Name;
                if (name.Contains("Debug") || name.Contains("Log") || window is Dialog_MessageBox)
                {
                    Find.WindowStack.TryRemove(window, false);
                }
            }
        }

        private static string FirstLine(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return "";
            }
            int newline = text.IndexOf('\n');
            return newline < 0 ? text : text.Substring(0, newline);
        }

        private static string Sanitize(string text)
        {
            char[] chars = text.ToLowerInvariant().ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (!char.IsLetterOrDigit(chars[i]))
                {
                    chars[i] = '-';
                }
            }
            return new string(chars);
        }
    }
}
