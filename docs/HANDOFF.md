# Handoff

The state of the project for whoever picks it up next. Keep this file short. Add
history to [`CHANGELOG.md`](../CHANGELOG.md), code structure and fragile rules to
[`ARCHITECTURE.md`](ARCHITECTURE.md), and sidearm design to [`SIDEARMS.md`](SIDEARMS.md).

## Snapshot

| | |
|---|---|
| Version | **0.17.1** (`About/About.xml`) |
| Game | RimWorld 1.6 and 1.7: one `net472` DLL built against `Krafs.Rimworld.Ref` 1.6.4871 (see `docs/RESEARCH.md`, "RimWorld 1.7") |
| Build | Clean: 0 warnings, 0 errors |
| Tests | Scenario suite `tools/Test-ArmorySuite.ps1` (`tests/scenarios`, three mod profiles); live save `tools/Test-Armory.ps1 -Scenario all` |
| Git | `main` on [github.com/fklemme/Armory](https://github.com/fklemme/Armory); per-version tags up to `v0.9.2` |
| Workshop | [item 3842538224](https://steamcommunity.com/sharedfiles/filedetails/?id=3842538224), created with 0.9.2; 0.16.1 uploaded on 30 Nov 2026 |

## Where we are

The features are considered complete:

- the hand weapon plus two sidearms (one of the opposite type, and an optional ranged
  weapon that closes a range gap) are equipped automatically;
- Simple Sidearms hand alignment;
- Upgrades proposals (craft, research, buy);
- Pick Up And Haul safety;
- a scripted save test driver and a scenario regression suite.

A **quality round** was run in phases. Each phase ended with a minor version:

| Phase | Version | Content |
|---|---|---|
| 0 | 0.13.0 | Permanent test driver (`tools/Test-Armory.ps1`) |
| 1 | 0.14.0 | Correctness, coded reasons, one plan per colonist |
| 2 | 0.15.0 | GUI redesign (palette, cards, scaling window) |
| 3 | 0.16.0 | Docs and code cleanup (this changelog and docs set, renames, file splits) |

## Next

These are open and not scheduled. Ask the user before starting any of them.

- **Upgrades tab legend:** the gold star and the difference between Score and Gain
  are only explained in tooltips.
- **Workshop page:** paste the new description from `docs/WORKSHOP.md` and replace
  the gallery with `docs/screenshots/` (retaken with 0.16.1).
- **Container scanning:** weapons in transport pods and other containers as
  candidates.
- **Dropped weapons:** an optional auto-haul, or a "haul dropped weapons" button.
- **Raid arming:** arm everyone from ready stock when a raid starts. Never unforbid
  for it.
- **Localization:** all strings are English literals.
- **1.7 reference package:** switch `Krafs.Rimworld.Ref` once a 1.7 build exists, and
  decide then whether to keep 1.6 support.

## Build, run, test

```powershell
dotnet build Source/Armory/Armory.csproj -c Release   # output: Assemblies/Armory.dll
.\tools\Test-ArmorySuite.ps1 -Build                    # regression suite, all three mod profiles
.\tools\Test-Armory.ps1 -Scenario all                  # isolated copy of the newest save
.\tools\Test-Armory.ps1 -Capture "Colonists:Triss","Weapons" -Width 1920 -Height 1080 -UiScale 1
.\tools\Quicktest-Armory.ps1 -IncludeSimpleSidearms    # generated colony, no save
dotnet run --project tools/ApiCheck -c Release          # API check against the installed game
```

- Close RimWorld before building, because the loaded DLL is locked. The test scripts
  refuse to start while it runs, so wait for the process to exit between runs.
- The workspace is junctioned into `RimWorld\Mods\Armory`. `tools/Publish-Armory.ps1`
  stages a clean release copy and restores the junction (see `docs/WORKSHOP.md`).
- Logs:
  - `Player.log` in `%USERPROFILE%\AppData\LocalLow\Ludeon Studios\RimWorld by
    Ludeon Studios\Logs\` on 1.7 (directly in that folder on 1.6);
  - Armory's own logs in `ArmoryLogs\` in the save data folder.

Details: [`TESTING.md`](TESTING.md).

## User decisions

- **The goal is a full automatic manager**, and it must stay explainable. The
  user's original pain was not knowing why a weapon was or was not equipped. Every
  "why not" must be visible: the plan banner, the slot cards, coded reasons and the
  decision log.
- **No backward compatibility before 1.0.** Breaking settings or save data is fine;
  prefer a clean code base over compatibility shims. Behaviour changes are welcome
  when they work better.
- **Localization is deferred** until the user raises it.
- **Each phase:** audit, a ranked list of findings, the user picks, implement, then
  a minor version bump. The user asks for commits explicitly.
- **Target screens:**
  - 1920x1080 at UI scale 1.0, typical for Workshop users;
  - 3440x1440 at UI scale 1.25, the user's own screen.
- **Manager-agnostic:** Armory does not use Auto Arm's or Equipment Manager's
  internals. When either is loaded, automation pauses unless overridden.
- **Simple Sidearms:** its forced states are always respected. Its hand preference
  is aligned to Armory's hand through SS's own API, and SS memory is never edited
  directly.
- **Unforbidding:** only weapons a colonist dropped when downed are unforbidden.
- **Test save:** the user's real colony, about 14 colonists and about 50 loose
  weapons. It runs with Simple Sidearms, Pick Up And Haul, Quality Colors and about
  70 other mods.

## Do not regress

- Forbidden weapons are soft-blocked and still ranked, never hidden.
- Colonists in pods and caskets stay listed, greyed out, with the container's name.
- Children can equip weapons in vanilla; the minimum age is a product choice.
- Quality Colors rich text renders when it fits and never leaks as raw markup.
- Beer, meals, medicine and shells are not weapons.
- Table headers use the row width that accounts for the scrollbar.
- The settings page scrolls.
- Automation skips these colonists:
  - pacifists;
  - prisoners and slaves;
  - the under-age;
  - the downed and those in a mental state;
  - drafted colonists.
- A second weapon manager never silently fights Armory.
- Lines are exactly one physical pixel thick, at every UI scale.
