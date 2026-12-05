# Steam Workshop release copy and checklist

Status: the Workshop item was created with 0.9.2; 0.17.1 (RimWorld 1.6 and 1.7)
was uploaded on 4 December 2026. The page description and gallery on Steam were
last replaced after 0.16.1; the description below and the gallery in
`docs/screenshots/` are updated for 0.18.0 and not yet on Steam. What changed per version is in
[`CHANGELOG.md`](../CHANGELOG.md). Test locally before uploading an update. Do not
bump to 1.0 yet.

- Workshop: https://steamcommunity.com/sharedfiles/filedetails/?id=3842538224
- Source and issues: https://github.com/fklemme/Armory
- Workshop ID: `3842538224` (stored in `docs/workshop-id.txt`)

`tools/Publish-Armory.ps1` builds a clean release copy and swaps it into the
game's `Mods` folder. The development workspace stays untouched.

## What gets uploaded

Only these runtime files belong in the release copy:

```text
Armory/
  About/
    About.xml
    Preview.png
    ModIcon.png
    PublishedFileId.txt      (created by the first upload; keep it)
  Assemblies/
    Armory.dll
  Defs/
    MainButtonDefs.xml
  Textures/
    UI/Buttons/MainButtons/IconArmory.png
    UI/Icons/ArmoryBestStar.png
```

Never upload the development root: it contains `.git`, `Source`, `docs`,
`tools`, `obj`, and test artifacts. The in-game uploader sends the whole mod
root folder to Steam, not just `Assemblies` and `Defs`.

## Preparing the upload copy

Close RimWorld, then run:

```powershell
powershell -ExecutionPolicy Bypass -File .\tools\Publish-Armory.ps1 -Prepare
```

The script:

1. builds `Release`;
2. stages `ArmoryRelease\Armory`;
3. preserves an existing `PublishedFileId.txt` from the release copy, the game
   copy, `docs\workshop-id.txt`, or the workspace `About` folder;
4. removes the development junction at `RimWorld\Mods\Armory`;
5. copies the clean release copy there and writes a restore marker.

Then launch RimWorld **through Steam**, enable **Dev Mode** in Options, open
**Options → Mods**, select **Armory**, and use **More actions → Upload to Steam
Workshop**. Leave **Tag as translation** unchecked and confirm that you are the
content author.

After the upload:

1. the generated ID is preserved with the release copy and in
   `docs\workshop-id.txt` (already done for `3842538224`);
2. set the Workshop item visibility to **Hidden** or **Private** for the first
   private test;
3. run `Publish-Armory.ps1 -Restore` to remove the local release copy and
   recreate the development junction before the subscriber test.

`-Restore` also preserves the generated ID with the release copy, but
`docs\workshop-id.txt` is the durable repo copy.

## Private test

- The page must first clear Steam's automated content check; no action is needed
  while it says the item is awaiting analysis.
- Set the item to Hidden/Private, then subscribe to it.
- For a true subscriber test, temporarily move the local release copy out of
  `RimWorld\Mods` (or use a separate RimWorld install/Steam account), restart,
  and load a colony with only the Workshop copy active.
- Check the mod icon, banner, tabs and version (`About.xml`), default-on
  automation, colonist-bar order, the plan banner and slot cards, the **Type** /
  **Range** menus, the Weapons role filters, the material-specific Upgrades rows
  with icon costs, and that crafted bills are named `Armory: ...`.
- Let a colonist with a pending sidearm pickup rest for several planner cycles
  and verify the queue never holds more than one `EquipSecondary` job. After
  waking, exactly one sidearm should be added.
- Test the automatic primary type with and without Simple Sidearms:
  - without SS, a clear shooter holding a melee weapon should be marked
    as a type switch and the planner should queue a ranged weapon;
  - a pawn with higher melee passion, Brawler, a shield belt or a bonded melee
    weapon should resolve as melee instead;
  - the **Type** menu choice should persist across save/load and immediately rebuild the
    recommendations.
- Test once with Simple Sidearms loaded and once without it: Simple Sidearms is
  optional and must never become a hard dependency.
- Check `Player.log` for Armory errors.

When the private test passes, set the item to **Public**.

## Title, description, preview and tags

- **Title:** from `<name>` in `About.xml` (`Armory`).
- **Preview:** `About/Preview.png` (640x360). It is re-uploaded on every update,
  so change this file rather than the image on the Steam page.
- **Tags:** set automatically to `Mod` and the versions in `supportedVersions` (`1.6`, `1.7`). The in-game uploader has no
  custom tag field.
- **Description:** set from `About.xml` only when the item is created. Later
  updates do **not** overwrite the Workshop page description, so it is safe to
  polish it on Steam after the first upload. The in-game description still comes
  from `About.xml`.
- **Links:** `About.xml` now links to the GitHub source, and the README links to
  both the Workshop item and GitHub. Because the Workshop item already exists,
  add the GitHub link to the Workshop page description manually.

## Workshop screenshots

Gallery source: `docs/screenshots/` (1920x1080, UI scale 1.25), taken with 0.18.0:

```powershell
.\tools\Test-Armory.ps1 -Capture "Colonists:Hashoytt","Colonists:Triss","Weapons","Upgrades","Readiness" -Width 1920 -Height 1080 -UiScale 1.25
```

Upload in this order:

1. [`1_colonists.jpg`](screenshots/1_colonists.jpg) - Colonists tab: a fully equipped
   marksman with a primary weapon, a backup and a range-gap situational sidearm, and the full candidate list.
2. [`2_colonists_melee.jpg`](screenshots/2_colonists_melee.jpg) - a melee colonist
   whose best weapon is blocked, with the reason shown.
3. [`3_weapons.jpg`](screenshots/3_weapons.jpg) - Weapons tab: loose weapons, the best
   colonist per role and why the top weapon is not used.
4. [`4_upgrades.jpg`](screenshots/4_upgrades.jpg) - Upgrades tab: what to craft, per
   material, with costs and gain.
5. [`5_readiness.jpg`](screenshots/5_readiness.jpg) - Readiness tab: every colonist's
   primary, backup and situational weapon against the best craftable, the squad's
   firepower by range and its roles.

Replace these files when the UI changes rather than adding version-numbered folders.

## Suggested Workshop description

Steam keeps the page description on later uploads, so paste this block manually
when the copy changes. The in-game description comes from `About.xml`.

```text
[b]The right weapon, in the right hands, and a clear answer why.[/b]

Armory keeps every colonist armed with the best weapon the colony has, for that colonist. It picks a weapon for each colonist's skills, traits and preferred fighting distance, walks them over to pick it up, and tells you exactly why a weapon was or was not chosen. When nothing on the map is good enough, it tells you what to craft, research or buy.

It works on its own, and gets much better with [url=https://steamcommunity.com/sharedfiles/filedetails/?id=927155256]Simple Sidearms[/url].

[h2]What it does[/h2]
[list]
[*][b]Automatic loadouts.[/b] Each colonist gets a primary weapon and, with Simple Sidearms, two sidearms: a backup of the opposite type (a knife for a shooter, a pistol for a brawler) and an optional situational gun that is only added when it covers a range the others do not. Colonists pick up upgrades between jobs, one at a time, without dropping their work.
[*][b]Fit for the colonist, not just the weapon.[/b] Scores use RimWorld's real accuracy at each distance, the colonist's skills and traits, armour penetration and a ranged role (close quarters, assault, line or marksman) that you can override per colonist. Melee and ranged weapons are never compared against each other.
[*][b]Every decision explained.[/b] The Colonists tab shows each colonist's plan: what happens next, or why nothing happens (drafted, recently changed weapons by hand, a Simple Sidearms forced weapon...). Every candidate is listed with its status: forbidden, unreachable, reserved, biocoded, too heavy, a persona weapon that needs a bond, and so on.
[*][b]Weapon overview.[/b] The Weapons tab lists loose weapons with value, DPS, armour penetration, accuracy per range and the colonist who would use each one best.
[*][b]See how well armed you are.[/b] The Readiness tab shows every colonist's primary weapon and sidearms against the best weapons you can craft now and after research, plus your squad's firepower at every range and its roles.
[*][b]What to make next.[/b] The Upgrades tab lists the weapons that would improve your colonists, split by material, with costs, how many you own and need, and the gain. One click queues the bill on the right bench.
[*][b]Log.[/b] Every equip, drop and sidearm change is logged with its reason.
[/list]

[h2]Stays out of your way[/h2]
[list]
[*]Never touches drafted, downed, pacifist, prisoner, slave or under-age colonists.
[*]If you change a colonist's weapon yourself, Armory pauses for that colonist.
[*]Never unforbids weapons, except ones a colonist dropped when downed.
[*]Respects Simple Sidearms' forced weapons and works through its own API.
[*]Pick Up And Haul cargo is never counted or dropped.
[*]Automatic equipping and sidearm management can each be turned off in the settings; the tabs still work as an inspector.
[/list]

[h2]Compatibility[/h2]
[list]
[*]RimWorld 1.6 and 1.7. No dependencies, no Harmony. Can be added to an existing save.
[*][b]Simple Sidearms[/b] (recommended) and [b]Pick Up And Haul[/b] are supported and optional.
[*][b]Auto Arm[/b] and [b]Equipment Manager[/b] manage weapons too. When either is loaded, Armory's automation pauses (the tabs still work), unless you override it in the settings.
[/list]

[h2]Feedback[/h2]
Bug reports, ideas and contributions are welcome on GitHub: https://github.com/fklemme/Armory
A screenshot of the Colonists tab for the colonist in question helps a lot.

Thanks to the creators of Auto Arm, Equipment Manager and Quartermaster for the inspiration.
```

## Update checklist for future versions

1. Bump `modVersion` in `About.xml`, the README version line, `docs/HANDOFF.md`
   and add a `CHANGELOG.md` entry.
2. Run `Publish-Armory.ps1 -Prepare`.
3. Upload with **Update on Steam Workshop**.
4. Paste the current description from **Suggested Workshop description** on
   Steam; re-uploading does not overwrite the page copy.
5. Replace `docs/screenshots/` and the Workshop gallery when the UI changes (command
   under **Workshop screenshots**).
6. Keep `docs\workshop-id.txt` at `3842538224`; the prepare script seeds it into
   `About\PublishedFileId.txt`.
7. Run `-Restore`.
