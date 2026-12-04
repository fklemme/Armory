<#
.SYNOPSIS
    Runs a scripted Armory test on an isolated copy of a real save.

.DESCRIPTION
    Copies the user's Config folder and one save into a throwaway save-data folder,
    writes the armory-test.txt marker that arms Armory's built-in test driver
    (Source/Armory/Testing), launches RimWorld with -quicktest, waits for the driver
    to finish and prints its report.

    The driver loads the save, dumps every colonist's weapon state, applies setting
    overrides, runs the game for -Ticks ticks, dumps again, lists Armory's decisions,
    runs invariant checks (phantom SS memory, duplicates, loops, Armory errors, ...)
    and optionally captures screenshots of Armory views. The report's last line is
    "ARMORY TEST DONE result=PASS|FAIL fails=N warns=M".

    Armory automation is disabled in the copied settings file so nothing happens
    before the start dump; the driver then restores the user's own automation and
    sidearm settings (or the values given with -Set).

    The user's real Config and saves are never modified. A running RimWorld is never
    closed; the script refuses to start instead.

.EXAMPLE
    .\tools\Test-Armory.ps1 -Ticks 6000
    Newest save, 6000 ticks with the user's own Armory settings, print the report.

.EXAMPLE
    .\tools\Test-Armory.ps1 -Capture "Colonists:Triss","Upgrades" -Width 1920 -Height 1080 -UiScale 1
    No ticks; screenshots of two views at Workshop resolution.

.EXAMPLE
    .\tools\Test-Armory.ps1 -SaveName "Armory Testing" -Ticks 20000 -DumpEvery 5000 -Set "swapCooldownTicks=600"

.EXAMPLE
    .\tools\Test-Armory.ps1 -Scenario all
    Regression scenarios (downed + heal, dropped, destroyed and drawn sidearms, drafted draw)
    on five different colonists for 12000 ticks.
#>

param(
    [string]$SaveName,
    [int]$Ticks = 0,
    [int]$DumpEvery = 0,
    [ValidateSet("Normal", "Fast", "Superfast", "Ultrafast")]
    [string]$Speed = "Ultrafast",
    [string[]]$Capture = @(),
    [string[]]$Set = @(),
    [string[]]$Action = @(),
    [ValidateSet("", "downed", "drop", "destroy", "drawn", "drafted", "all")]
    [string]$Scenario = "",
    [int]$Width = 1600,
    [int]$Height = 900,
    [double]$UiScale = 1.0,
    [int]$TimeoutSeconds = 900,
    [switch]$Build,
    [switch]$NoWait,
    [switch]$KeepOpen,

    [string]$SourceRoot = "$env:USERPROFILE\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios",
    [string]$Root = "$env:TEMP\armory-test",
    [string]$Exe = "C:\Program Files (x86)\Steam\steamapps\common\RimWorld\RimWorld.exe"
)

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot

# Named scenarios. "#N" is the Nth colonist (by name) holding a hand weapon and a
# sidearm, so the presets work on any save; each scenario uses its own colonist.
$scenarios = [ordered]@{
    downed  = @("600|down|#1", "3000|heal|#1")
    drop    = @("600|drop-sidearm|#2")
    destroy = @("600|destroy-sidearm|#3")
    drawn   = @("600|draw-sidearm|#4")
    drafted = @("500|draft|#5", "700|draw-sidearm|#5", "1500|undraft|#5")
}
if ($Scenario)
{
    $names = if ($Scenario -eq "all") { $scenarios.Keys } else { @($Scenario) }
    foreach ($name in $names) { $Action += $scenarios[$name] }
    if ($Ticks -le 0) { $Ticks = 12000 }
}
$savesDir = Join-Path $SourceRoot "Saves"

if (-not $SaveName)
{
    $newest = Get-ChildItem $savesDir -Filter "*.rws" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $newest)
    {
        throw "No saves found in $savesDir"
    }
    $SaveName = $newest.BaseName
}
$SaveName = [System.IO.Path]::GetFileNameWithoutExtension($SaveName)
$sourceSave = Join-Path $savesDir ($SaveName + ".rws")
if (-not (Test-Path $sourceSave))
{
    $available = Get-ChildItem $savesDir -Filter "*.rws" | Sort-Object LastWriteTime -Descending |
        Select-Object -First 10 | ForEach-Object { "  " + $_.BaseName }
    throw "Save not found: $sourceSave`nAvailable saves:`n$($available -join "`n")"
}

if (Get-Process RimWorld, RimWorldWin64 -ErrorAction SilentlyContinue)
{
    throw "RimWorld is already running. Close it first (the DLL is locked and only one instance can run)."
}

if ($Build)
{
    Write-Host "Building Armory..." -ForegroundColor Cyan
    & dotnet build (Join-Path $repo "Source\Armory\Armory.csproj") -c Release -v q -nologo
    if ($LASTEXITCODE -ne 0)
    {
        throw "Armory build failed."
    }
}

# --- isolated save-data folder -------------------------------------------------------
if (Test-Path $Root)
{
    Remove-Item $Root -Recurse -Force
}
New-Item -ItemType Directory -Force -Path (Join-Path $Root "Config"), (Join-Path $Root "Saves") | Out-Null
Copy-Item (Join-Path $SourceRoot "Config\*") (Join-Path $Root "Config") -Recurse -Force
Copy-Item $sourceSave (Join-Path $Root "Saves") -Force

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

$prefsPath = Join-Path $Root "Config\Prefs.xml"
if (Test-Path $prefsPath)
{
    $doc = New-Object System.Xml.XmlDocument
    $doc.PreserveWhitespace = $true
    $doc.Load($prefsPath)
    $prefs = $doc.DocumentElement
    Set-XmlValue $doc $prefs "devMode" "True"
    Set-XmlValue $doc $prefs "runInBackground" "True"
    Set-XmlValue $doc $prefs "fullscreen" "False"
    Set-XmlValue $doc $prefs "screenWidth" "$Width"
    Set-XmlValue $doc $prefs "screenHeight" "$Height"
    Set-XmlValue $doc $prefs "uiScale" ($UiScale.ToString([System.Globalization.CultureInfo]::InvariantCulture))
    $doc.Save($prefsPath)
}

# Armory settings: remember the user's automation values, then switch automation off
# so the start dump shows the save as it was. The driver restores the values.
$armoryPath = Join-Path $Root "Config\Mod_Armory_ArmoryMod.xml"
$overrides = [ordered]@{ autoEquipEnabled = "True"; manageSidearms = "True" }
if (Test-Path $armoryPath)
{
    $armoryDoc = New-Object System.Xml.XmlDocument
    $armoryDoc.PreserveWhitespace = $true
    $armoryDoc.Load($armoryPath)
    $armorySettings = $armoryDoc.SelectSingleNode("SettingsBlock/ModSettings")
    foreach ($name in @("autoEquipEnabled", "manageSidearms"))
    {
        $node = $armorySettings.SelectSingleNode($name)
        if ($node) { $overrides[$name] = $node.InnerText }
    }
}
else
{
    $armoryDoc = New-Object System.Xml.XmlDocument
    $armoryDoc.LoadXml('<?xml version="1.0" encoding="utf-8"?><SettingsBlock><ModSettings Class="Armory.ArmorySettings" /></SettingsBlock>')
    $armorySettings = $armoryDoc.SelectSingleNode("SettingsBlock/ModSettings")
}
Set-XmlValue $armoryDoc $armorySettings "autoEquipEnabled" "False"
Set-XmlValue $armoryDoc $armorySettings "debugLogging" "True"
Set-XmlValue $armoryDoc $armorySettings "diagnosticLogging" "True"
$armoryDoc.Save($armoryPath)

foreach ($entry in $Set)
{
    $parts = $entry -split "=", 2
    if ($parts.Count -ne 2) { throw "-Set expects name=value, got '$entry'" }
    $overrides[$parts[0].Trim()] = $parts[1].Trim()
}

$marker = @(
    "save=$SaveName",
    "ticks=$Ticks",
    "dumpEvery=$DumpEvery",
    "speed=$Speed",
    "quit=$(-not $KeepOpen)"
)
if ($Capture.Count -gt 0) { $marker += "capture=" + ($Capture -join ";") }
foreach ($key in $overrides.Keys) { $marker += "set.$key=$($overrides[$key])" }
foreach ($step in $Action) { $marker += "action=$step" }
$marker | Set-Content (Join-Path $Root "armory-test.txt") -Encoding UTF8

Write-Host "Isolated test folder: $Root" -ForegroundColor Cyan
Write-Host "  save $SaveName | ticks $Ticks | ${Width}x${Height} @ $UiScale | captures: $($Capture -join ', ')"

# --- launch ------------------------------------------------------------------------
$report = Join-Path $Root "armory-test-report.txt"
$proc = Start-Process -FilePath $Exe -ArgumentList @("-quicktest", "-savedatafolder=`"$Root`"") -PassThru
Write-Host "  pid $($proc.Id); report $report"
if ($NoWait)
{
    return
}

$deadline = (Get-Date).AddSeconds($TimeoutSeconds)
$done = $false
while ((Get-Date) -lt $deadline)
{
    Start-Sleep -Seconds 3
    if ((Test-Path $report) -and (Select-String -Path $report -Pattern "^ARMORY TEST DONE" -Quiet))
    {
        $done = $true
        break
    }
    if ($proc.HasExited)
    {
        break
    }
}

if (-not $done)
{
    Write-Warning "No 'ARMORY TEST DONE' line (exited=$($proc.HasExited)). The player log may explain why:"
    Write-Warning "  $env:USERPROFILE\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Logs\Player.log"
}
if (Test-Path $report)
{
    Get-Content $report
}
$shots = Get-ChildItem $Root -Filter "armory-*.png" -ErrorAction SilentlyContinue
foreach ($shot in $shots)
{
    Write-Host "screenshot: $($shot.FullName)"
}
