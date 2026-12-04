<#
.SYNOPSIS
    Runs Armory's scenario regression suite (tests/scenarios) in one or more mod profiles.

.DESCRIPTION
    For each profile the script creates an isolated save-data folder under
    %TEMP%\armory-suite-<profile> with a copy of the user's Config, a ModsConfig.xml
    holding only that profile's mods (plus every Ludeon DLC the user has active),
    default Armory settings and the armory-test.txt marker with suite=<folder>.
    RimWorld starts with -quicktest; Armory's test driver builds every scenario on the
    quicktest map, runs its script and writes armory-test-report.txt. The script then
    prints one line per scenario and the failures, and moves on to the next profile.

    Profiles:
      vanilla   Core + DLCs + Armory (no Simple Sidearms)
      ss        + Harmony + Simple Sidearms
      ss-puah   + Harmony + Simple Sidearms + Pick Up And Haul

    Scenarios declare what they need ("requires ss"); the others are skipped in a
    profile. The user's real Config, saves and mod list are never modified. A running
    RimWorld is never closed; the script refuses to start instead.

    Exit code 0 when every profile passed.

.EXAMPLE
    .\tools\Test-ArmorySuite.ps1 -Build
    Build, then run every scenario in all three profiles.

.EXAMPLE
    .\tools\Test-ArmorySuite.ps1 -Profile ss -Filter sidearms/,hold
    Only scenarios whose "file/name" contains "sidearms/" or "hold", with Simple Sidearms.
#>

param(
    [ValidateSet("vanilla", "ss", "ss-puah")]
    [string[]]$Profile = @("vanilla", "ss", "ss-puah"),
    [string[]]$Filter = @(),
    [switch]$Build,
    [ValidateSet("Normal", "Fast", "Superfast", "Ultrafast")]
    [string]$Speed = "Ultrafast",
    [int]$TimeoutMinutes = 120,
    [switch]$KeepOpen,
    [string]$Scenarios = "",
    [string]$SourceRoot = "$env:USERPROFILE\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios",
    [string]$Exe = "C:\Program Files (x86)\Steam\steamapps\common\RimWorld\RimWorld.exe"
)

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
if (-not $Scenarios) { $Scenarios = Join-Path $repo "tests\scenarios" }
$Scenarios = (Resolve-Path $Scenarios).Path

if (Get-Process RimWorld, RimWorldWin64 -ErrorAction SilentlyContinue)
{
    throw "RimWorld is already running. Close it first (the DLL is locked and only one instance can run)."
}

if ($Build)
{
    Write-Host "Building Armory..." -ForegroundColor Cyan
    & dotnet build (Join-Path $repo "Source\Armory\Armory.csproj") -c Release -v q -nologo
    if ($LASTEXITCODE -ne 0) { throw "Armory build failed." }
}

$profileMods = @{
    "vanilla" = @{ Before = @(); After = @() }
    "ss"      = @{ Before = @("brrainz.harmony"); After = @("petetimessix.simplesidearms") }
    "ss-puah" = @{ Before = @("brrainz.harmony"); After = @("petetimessix.simplesidearms", "mehni.pickupandhaul") }
}

function Set-XmlValue
{
    param($Document, $Parent, [string]$Name, [string]$Value)
    $node = $Parent.SelectSingleNode($Name)
    if ($null -eq $node)
    {
        $node = $Document.CreateElement($Name)
        [void]$Parent.AppendChild($node)
    }
    $node.InnerText = $Value
}

$userModsConfig = [xml](Get-Content (Join-Path $SourceRoot "Config\ModsConfig.xml") -Raw)
$dlcs = @($userModsConfig.ModsConfigData.activeMods.li | Where-Object { $_ -like "ludeon.rimworld.*" })
$playerLog = Join-Path $SourceRoot "Logs\Player.log"
$results = [ordered]@{}

foreach ($name in $Profile)
{
    $root = Join-Path $env:TEMP "armory-suite-$name"
    Write-Host ""
    Write-Host "=== profile $name ===" -ForegroundColor Cyan
    if (Test-Path $root) { Remove-Item $root -Recurse -Force }
    New-Item -ItemType Directory -Force -Path (Join-Path $root "Config"), (Join-Path $root "Saves") | Out-Null
    Copy-Item (Join-Path $SourceRoot "Config\*") (Join-Path $root "Config") -Recurse -Force
    # Default Armory settings for every profile.
    Remove-Item (Join-Path $root "Config\Mod_Armory_ArmoryMod.xml") -ErrorAction SilentlyContinue

    $active = @($profileMods[$name].Before) + @("ludeon.rimworld") + $dlcs + @($profileMods[$name].After) + @("kruecke.armory")
    $modsPath = Join-Path $root "Config\ModsConfig.xml"
    $mods = New-Object System.Xml.XmlDocument
    $mods.Load($modsPath)
    $list = $mods.DocumentElement.SelectSingleNode("activeMods")
    $list.RemoveAll()
    foreach ($id in $active)
    {
        $li = $mods.CreateElement("li")
        $li.InnerText = $id
        [void]$list.AppendChild($li)
    }
    $mods.Save($modsPath)

    $prefsPath = Join-Path $root "Config\Prefs.xml"
    if (Test-Path $prefsPath)
    {
        $doc = New-Object System.Xml.XmlDocument
        $doc.PreserveWhitespace = $true
        $doc.Load($prefsPath)
        $prefs = $doc.DocumentElement
        Set-XmlValue $doc $prefs "devMode" "True"
        Set-XmlValue $doc $prefs "runInBackground" "True"
        Set-XmlValue $doc $prefs "fullscreen" "False"
        Set-XmlValue $doc $prefs "screenWidth" "1280"
        Set-XmlValue $doc $prefs "screenHeight" "720"
        Set-XmlValue $doc $prefs "pauseOnLoad" "False"
        $doc.Save($prefsPath)
    }

    $marker = @(
        "suite=$Scenarios",
        "profile=$name",
        "speed=$Speed",
        "quit=$(-not $KeepOpen)"
    )
    if ($Filter.Count -gt 0) { $marker += "filter=" + ($Filter -join ";") }
    $marker | Set-Content (Join-Path $root "armory-test.txt") -Encoding UTF8

    Write-Host "  mods: $($active -join ', ')"
    $report = Join-Path $root "armory-test-report.txt"
    $started = Get-Date
    $proc = Start-Process -FilePath $Exe -ArgumentList @("-quicktest", "-savedatafolder=`"$root`"") -PassThru
    $deadline = $started.AddMinutes($TimeoutMinutes)
    $done = $false
    $shown = 0
    while ((Get-Date) -lt $deadline)
    {
        Start-Sleep -Seconds 5
        if (Test-Path $report)
        {
            # Live progress: one line per finished scenario.
            $lines = @(Select-String -Path $report -Pattern "^SCENARIO " | ForEach-Object { $_.Line })
            for ($i = $shown; $i -lt $lines.Count; $i++)
            {
                $color = if ($lines[$i] -like "SCENARIO FAIL*") { "Red" } elseif ($lines[$i] -like "SCENARIO SKIP*") { "DarkGray" } else { "Green" }
                Write-Host "  $($lines[$i])" -ForegroundColor $color
            }
            $shown = $lines.Count
            if (Select-String -Path $report -Pattern "^ARMORY TEST DONE" -Quiet)
            {
                $done = $true
                break
            }
        }
        if ($proc.HasExited) { break }
    }
    if (-not $KeepOpen)
    {
        # Give the game a moment to quit on its own, then make sure it is gone.
        for ($i = 0; $i -lt 20 -and -not $proc.HasExited; $i++) { Start-Sleep -Seconds 1 }
        if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue }
        Start-Sleep -Seconds 2
    }
    if (Test-Path $playerLog) { Copy-Item $playerLog (Join-Path $root "Player.log") -Force }

    $minutes = ((Get-Date) - $started).TotalMinutes
    if (-not $done)
    {
        Write-Warning "profile ${name}: no 'ARMORY TEST DONE' line (exited=$($proc.HasExited)); see $root\Player.log"
        $results[$name] = "INCOMPLETE"
        continue
    }
    $summary = (Select-String -Path $report -Pattern "^ARMORY TEST DONE").Line
    Select-String -Path $report -Pattern "^  FAIL |^suite: failed |^FAIL " | ForEach-Object { Write-Host "  $($_.Line.Trim())" -ForegroundColor Red }
    Write-Host ("  {0} ({1:0.0} min)" -f $summary, $minutes)
    Write-Host "  report: $report"
    $results[$name] = $summary
}

Write-Host ""
Write-Host "=== suite summary ===" -ForegroundColor Cyan
$failed = $false
foreach ($key in $results.Keys)
{
    $ok = $results[$key] -like "*result=PASS*"
    if (-not $ok) { $failed = $true }
    Write-Host ("  {0,-8} {1}" -f $key, $results[$key]) -ForegroundColor $(if ($ok) { "Green" } else { "Red" })
}
if ($failed) { exit 1 }
exit 0
