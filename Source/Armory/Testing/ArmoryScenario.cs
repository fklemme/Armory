using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Armory.Testing
{
    /// <summary>A colonist a scenario creates.</summary>
    public sealed class ScenarioPawn
    {
        public string Name;
        public int Line;
        public int Age = 30;
        /// <summary>Skill defName (lower case) -> level. Unlisted skills are 4 without passion.</summary>
        public readonly Dictionary<string, int> Skills = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Skill defName -> 1 (minor) or 2 (major).</summary>
        public readonly Dictionary<string, int> Passions = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        /// <summary>"TraitDef" or "TraitDef:degree".</summary>
        public readonly List<string> Traits = new List<string>();
        public readonly List<string> Wear = new List<string>();
        public string Role;
        public string HandType;
        /// <summary>Gets a childhood backstory that disables violence.</summary>
        public bool Nonviolent;
        /// <summary>Initial states applied after everything is spawned: drafted, asleep, downed.</summary>
        public readonly List<string> States = new List<string>();
    }

    /// <summary>A weapon a scenario creates, with an id the script refers to.</summary>
    public sealed class ScenarioWeapon
    {
        public string Id;
        public string Def;
        public string Stuff;
        public string Quality;
        public int HitPointsPct = 100;
        public bool Forbidden;
        public string Biocoded;
        /// <summary>
        /// floor (default), hand, carry (a sidearm), cargo (Pick Up And Haul cargo in the
        /// inventory), walled (enclosed by walls) or far.
        /// </summary>
        public string Place = "floor";
        public string Owner;
        /// <summary>carry only: do not tell Simple Sidearms about the sidearm.</summary>
        public bool Unremembered;
        public int Line;
    }

    public enum ScenarioStepKind
    {
        Run,
        Do,
        Expect
    }

    public sealed class ScenarioStep
    {
        public ScenarioStepKind Kind;
        public int Ticks;
        public string[] Args;
        public string Text;
        public int Line;
    }

    /// <summary>
    /// One regression scenario: a colony built from scratch on the quicktest map, then a
    /// script of runs, actions and expectations. Text format (one statement per line,
    /// <c>#</c> starts a comment, indentation is free):
    ///
    /// <code>
    /// requires ss                     # file level: applies to every scenario below
    /// scenario shooter-takes-rifle
    ///   about A clear shooter swaps a revolver for a rifle.
    ///   requires royalty
    ///   set upgradeThreshold=0.2
    ///   pawn Ann shooting=12++ melee=3 trait=Brawler role=Marksman type=Melee wear=Apparel_ShieldBelt asleep
    ///   weapon rev Gun_Revolver hand=Ann
    ///   weapon rifle Gun_AssaultRifle quality=Good forbidden
    ///   weapon knife MeleeWeapon_Knife stuff=Steel carry=Ann
    ///   expect Ann next EquipHand rifle  # before any run: the plan of a fresh snapshot
    ///   run 3000
    ///   do draft Ann
    ///   expect Ann hand rifle
    /// </code>
    ///
    /// See <see cref="ArmoryScenarioRunner"/> for the verbs and checks.
    /// </summary>
    public sealed class ArmoryScenario
    {
        public string File;
        public string Name;
        public string About;
        public int Line;
        public readonly List<string> Requires = new List<string>();
        public readonly Dictionary<string, string> Settings =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public readonly List<ScenarioPawn> Pawns = new List<ScenarioPawn>();
        public readonly List<ScenarioWeapon> Weapons = new List<ScenarioWeapon>();
        public readonly List<ScenarioStep> Steps = new List<ScenarioStep>();
        public readonly List<string> Problems = new List<string>();

        public string FullName
        {
            get { return Path.GetFileNameWithoutExtension(File) + "/" + Name; }
        }

        public int TotalTicks
        {
            get
            {
                int total = 0;
                for (int i = 0; i < Steps.Count; i++)
                {
                    if (Steps[i].Kind == ScenarioStepKind.Run)
                    {
                        total += Steps[i].Ticks;
                    }
                }
                return total;
            }
        }
    }

    public static class ArmoryScenarioParser
    {
        public static List<ArmoryScenario> ParseDirectory(string directory, List<string> problems)
        {
            List<ArmoryScenario> scenarios = new List<ArmoryScenario>();
            if (!Directory.Exists(directory))
            {
                problems.Add("scenario folder not found: " + directory);
                return scenarios;
            }
            string[] files = Directory.GetFiles(directory, "*.txt");
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < files.Length; i++)
            {
                scenarios.AddRange(ParseFile(files[i]));
            }
            return scenarios;
        }

        public static List<ArmoryScenario> ParseFile(string path)
        {
            List<ArmoryScenario> scenarios = new List<ArmoryScenario>();
            List<string> fileRequires = new List<string>();
            ArmoryScenario current = null;
            string[] lines = System.IO.File.ReadAllLines(path);
            for (int i = 0; i < lines.Length; i++)
            {
                int lineNo = i + 1;
                string line = lines[i];
                int hash = line.IndexOf('#');
                if (hash >= 0)
                {
                    line = line.Substring(0, hash);
                }
                line = line.Trim().TrimStart('﻿');
                if (line.Length == 0)
                {
                    continue;
                }
                string[] tokens = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                string verb = tokens[0].ToLowerInvariant();

                if (verb == "scenario")
                {
                    current = new ArmoryScenario
                    {
                        File = path,
                        Name = tokens.Length > 1 ? tokens[1] : "line" + lineNo,
                        Line = lineNo
                    };
                    current.Requires.AddRange(fileRequires);
                    scenarios.Add(current);
                    continue;
                }
                if (current == null)
                {
                    if (verb == "requires")
                    {
                        for (int t = 1; t < tokens.Length; t++)
                        {
                            fileRequires.Add(tokens[t].ToLowerInvariant());
                        }
                    }
                    else
                    {
                        // Reported on a synthetic scenario so the problem fails the run.
                        ArmoryScenario bad = new ArmoryScenario { File = path, Name = "file", Line = lineNo };
                        bad.Problems.Add("line " + lineNo + ": statement outside a scenario: " + line);
                        scenarios.Add(bad);
                    }
                    continue;
                }
                try
                {
                    ParseStatement(current, verb, tokens, line, lineNo);
                }
                catch (Exception exception)
                {
                    current.Problems.Add("line " + lineNo + ": " + exception.Message);
                }
            }
            return scenarios;
        }

        private static void ParseStatement(ArmoryScenario scenario, string verb, string[] tokens,
            string line, int lineNo)
        {
            switch (verb)
            {
                case "about":
                    scenario.About = line.Substring(tokens[0].Length).Trim();
                    return;
                case "requires":
                    for (int t = 1; t < tokens.Length; t++)
                    {
                        scenario.Requires.Add(tokens[t].ToLowerInvariant());
                    }
                    return;
                case "set":
                    for (int t = 1; t < tokens.Length; t++)
                    {
                        string key, value;
                        if (!SplitPair(tokens[t], out key, out value))
                        {
                            throw new FormatException("set expects name=value, got " + tokens[t]);
                        }
                        scenario.Settings[key] = value;
                    }
                    return;
                case "pawn":
                    scenario.Pawns.Add(ParsePawn(tokens, lineNo));
                    return;
                case "weapon":
                    scenario.Weapons.Add(ParseWeapon(tokens, lineNo));
                    return;
                case "run":
                {
                    int ticks;
                    if (tokens.Length != 2 || !int.TryParse(tokens[1], NumberStyles.Integer,
                            CultureInfo.InvariantCulture, out ticks) || ticks <= 0)
                    {
                        throw new FormatException("run expects a positive tick count");
                    }
                    scenario.Steps.Add(new ScenarioStep
                    {
                        Kind = ScenarioStepKind.Run, Ticks = ticks, Text = line, Line = lineNo
                    });
                    return;
                }
                case "do":
                case "expect":
                    if (tokens.Length < 2)
                    {
                        throw new FormatException(verb + " needs arguments");
                    }
                    string[] args = new string[tokens.Length - 1];
                    Array.Copy(tokens, 1, args, 0, args.Length);
                    scenario.Steps.Add(new ScenarioStep
                    {
                        Kind = verb == "do" ? ScenarioStepKind.Do : ScenarioStepKind.Expect,
                        Args = args, Text = line, Line = lineNo
                    });
                    return;
            }
            throw new FormatException("unknown statement " + tokens[0]);
        }

        private static ScenarioPawn ParsePawn(string[] tokens, int lineNo)
        {
            if (tokens.Length < 2)
            {
                throw new FormatException("pawn needs a name");
            }
            ScenarioPawn pawn = new ScenarioPawn { Name = tokens[1], Line = lineNo };
            for (int t = 2; t < tokens.Length; t++)
            {
                string key, value;
                if (!SplitPair(tokens[t], out key, out value))
                {
                    string flag = tokens[t].ToLowerInvariant();
                    if (flag == "drafted" || flag == "asleep" || flag == "downed")
                    {
                        pawn.States.Add(flag);
                        continue;
                    }
                    if (flag == "nonviolent")
                    {
                        pawn.Nonviolent = true;
                        continue;
                    }
                    throw new FormatException("unknown pawn flag " + tokens[t]);
                }
                switch (key.ToLowerInvariant())
                {
                    case "age":
                        pawn.Age = ParseInt(value, "age");
                        break;
                    case "trait":
                        pawn.Traits.Add(value);
                        break;
                    case "wear":
                        pawn.Wear.Add(value);
                        break;
                    case "role":
                        pawn.Role = value;
                        break;
                    case "type":
                        pawn.HandType = value;
                        break;
                    default:
                        // A skill: "shooting=12", "+" minor passion, "++" major.
                        int passion = 0;
                        while (value.EndsWith("+"))
                        {
                            passion++;
                            value = value.Substring(0, value.Length - 1);
                        }
                        pawn.Skills[key] = ParseInt(value, key);
                        if (passion > 0)
                        {
                            pawn.Passions[key] = Math.Min(passion, 2);
                        }
                        break;
                }
            }
            return pawn;
        }

        private static ScenarioWeapon ParseWeapon(string[] tokens, int lineNo)
        {
            if (tokens.Length < 3)
            {
                throw new FormatException("weapon needs an id and a defName");
            }
            ScenarioWeapon weapon = new ScenarioWeapon { Id = tokens[1], Def = tokens[2], Line = lineNo };
            for (int t = 3; t < tokens.Length; t++)
            {
                string key, value;
                if (!SplitPair(tokens[t], out key, out value))
                {
                    switch (tokens[t].ToLowerInvariant())
                    {
                        case "forbidden":
                            weapon.Forbidden = true;
                            continue;
                        case "unremembered":
                            weapon.Unremembered = true;
                            continue;
                        case "walled":
                        case "far":
                        case "floor":
                            weapon.Place = tokens[t].ToLowerInvariant();
                            continue;
                    }
                    throw new FormatException("unknown weapon flag " + tokens[t]);
                }
                switch (key.ToLowerInvariant())
                {
                    case "stuff":
                        weapon.Stuff = value;
                        break;
                    case "quality":
                        weapon.Quality = value;
                        break;
                    case "hp":
                        weapon.HitPointsPct = ParseInt(value.TrimEnd('%'), "hp");
                        break;
                    case "biocoded":
                        weapon.Biocoded = value;
                        break;
                    case "hand":
                    case "carry":
                    case "cargo":
                        weapon.Place = key.ToLowerInvariant();
                        weapon.Owner = value;
                        break;
                    default:
                        throw new FormatException("unknown weapon key " + key);
                }
            }
            return weapon;
        }

        private static bool SplitPair(string token, out string key, out string value)
        {
            int eq = token.IndexOf('=');
            if (eq <= 0)
            {
                key = null;
                value = null;
                return false;
            }
            key = token.Substring(0, eq);
            value = token.Substring(eq + 1);
            return true;
        }

        private static int ParseInt(string value, string what)
        {
            int result;
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out result))
            {
                throw new FormatException(what + " is not an integer: " + value);
            }
            return result;
        }
    }
}
