# Stardew Mod Master - Windows player launcher (the Windows twin of deploy/deck/launch.sh).
# install.ps1 puts it in %LOCALAPPDATA%\StardewModMaster-player and sets Stardew's Steam Launch Options to
#     "<that folder>\launch.bat" %command%
# launch.bat runs this file. Every time the game starts it:
#   1. updates itself from the repo (a new version runs right away);
#   2. checks the GitHub release "test-latest" and installs every mod of the pack (deploy/mods.json)
#      that has a newer build, each into its own Mods folder, keeping each mod's config.json;
#   3. starts the game through SMAPI and waits for it to close.
# If anything fails (no internet, GitHub down) the game still starts with the last installed build.
# Log: update.log next to this file. Settings: config.json next to this file
#   ("AutoUpdate": false stops updating; "Tag" is the release to follow).
# "launch.ps1 -UpdateOnly" only updates the mods (the installer and the tests use it).
# Keep this file ASCII only: Windows PowerShell 5.1 reads scripts without a BOM as ANSI.

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"
try { [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12 } catch { }
Add-Type -AssemblyName System.IO.Compression.FileSystem

$Dir = $PSScriptRoot
$Log = Join-Path $Dir "update.log"
$UpdateOnly = $args -contains "-UpdateOnly"
$GameArgs = @($args | Where-Object { $_ -ne "-UpdateOnly" })
$UA = @{ "User-Agent" = "StardewModMaster-player" }

if ((Test-Path $Log) -and @(Get-Content $Log).Count -gt 500) { Set-Content $Log (Get-Content $Log | Select-Object -Last 200) }
function Log([string]$Text) {
  Write-Host "  $Text"
  try { Add-Content $Log ("{0:yyyy-MM-dd HH:mm:ss} {1}" -f (Get-Date), $Text) } catch { }
}

# ---------------------------------------------------------------- settings
$Config = [pscustomobject]@{ Repo = "afterian/stardewmodmaster"; Branch = "main"; Tag = "test-latest"; GamePath = ""; AutoUpdate = $true }
$ConfigFile = Join-Path $Dir "config.json"
if (Test-Path $ConfigFile) {
  try {
    $c = Get-Content $ConfigFile -Raw | ConvertFrom-Json
    foreach ($p in $c.PSObject.Properties) { $Config | Add-Member -NotePropertyName $p.Name -NotePropertyValue $p.Value -Force }
  } catch { Log "config.json is unreadable; using the defaults" }
}

Write-Host ""
Write-Host "  Stardew Mod Master: checking for mod updates..." -ForegroundColor Cyan

# ---------------------------------------------------------------- 1. update this launcher
function Update-Self {
  if ($UpdateOnly -or $env:SMM_LAUNCHER_RELAUNCHED -or -not $Config.AutoUpdate) { return $false }
  $new = "$PSCommandPath.new"
  try {
    Invoke-WebRequest -UseBasicParsing -TimeoutSec 10 -OutFile $new `
      -Headers @{ "User-Agent" = "StardewModMaster-player"; Accept = "application/vnd.github.raw" } `
      "https://api.github.com/repos/$($Config.Repo)/contents/deploy/windows/launch.ps1?ref=$($Config.Branch)"
    $errors = $null
    [System.Management.Automation.Language.Parser]::ParseFile($new, [ref]$null, [ref]$errors) | Out-Null
    if (-not $errors -and (Get-FileHash $new).Hash -ne (Get-FileHash $PSCommandPath).Hash) {
      Move-Item -Force $new $PSCommandPath
      Log "launcher updated"
      return $true
    }
  } catch { }
  Remove-Item -Force $new -ErrorAction SilentlyContinue
  return $false
}
if (Update-Self) {
  $env:SMM_LAUNCHER_RELAUNCHED = "1"
  & (Get-Process -Id $PID).Path -NoProfile -ExecutionPolicy Bypass -File $PSCommandPath @args
  exit $LASTEXITCODE
}

# ---------------------------------------------------------------- 2. find the game, update the mods
# The game Steam is starting ("...\Stardew Valley.exe" from %command%) counts; else the installer's saved folder.
$Game = $null
$GameExe = $null
foreach ($a in $GameArgs) {
  if ($a -like "*Stardew Valley.exe") {
    $d = Split-Path $a
    if (Test-Path (Join-Path $d "Stardew Valley.dll")) { $Game = $d; $GameExe = $a }
  }
}
if (-not $Game -and $Config.GamePath -and (Test-Path (Join-Path $Config.GamePath "Stardew Valley.dll"))) { $Game = $Config.GamePath }

function Install-One([string]$Mods, [string]$Name, $Asset) {
  $version = if ($Asset.label) { $Asset.label } else { $Asset.name }
  $state = Join-Path $Dir "installed-$Name.txt"
  $folder = $Name
  $lines = @()
  if (Test-Path $state) { $lines = @(Get-Content $state); if ($lines.Count -ge 3 -and $lines[2]) { $folder = $lines[2] } }
  if ($lines.Count -ge 1 -and $lines[0] -eq [string]$Asset.id -and (Test-Path (Join-Path (Join-Path $Mods $folder) "manifest.json"))) {
    Log "$Name up to date ($version)"
    return
  }
  $tmp = Join-Path ([IO.Path]::GetTempPath()) ("smm-" + [guid]::NewGuid().ToString("N"))
  New-Item -ItemType Directory $tmp | Out-Null
  try {
    $zip = Join-Path $tmp "mod.zip"
    Invoke-WebRequest -UseBasicParsing -TimeoutSec 300 -Headers $UA $Asset.browser_download_url -OutFile $zip
    $x = Join-Path $tmp "x"
    [IO.Compression.ZipFile]::ExtractToDirectory($zip, $x)
    $manifest = Get-ChildItem $x -Recurse -Filter "manifest.json" | Sort-Object { $_.FullName.Length } | Select-Object -First 1
    if (-not $manifest) { throw "no manifest.json in the zip" }
    $src = $manifest.DirectoryName
    # The mod's folder name comes from the zip (ModBuildConfig puts the mod in a folder of its name).
    if ($src.TrimEnd('\', '/') -ne $x.TrimEnd('\', '/')) { $folder = Split-Path $src -Leaf }
    $dest = Join-Path $Mods $folder
    # Keep the player's config.json across updates.
    $cfg = Join-Path $dest "config.json"
    $kept = Join-Path $tmp "config.json"
    if (Test-Path $cfg) { Copy-Item $cfg $kept }
    $new = "$dest.new"
    if (Test-Path $new) { Remove-Item -Recurse -Force $new }
    Copy-Item -Recurse $src $new
    if (Test-Path $dest) { Remove-Item -Recurse -Force $dest }
    Move-Item $new $dest
    if (Test-Path $kept) { Copy-Item -Force $kept $cfg }
    Set-Content $state @([string]$Asset.id, $version, $folder)
    Log "installed $Name $version"
  } finally {
    Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue
  }
}

function Update-Mods {
  if (-not $Game) { Log "game folder not found; run the installer again"; return }
  if (-not $Config.AutoUpdate) { Log "auto-update is off (AutoUpdate in config.json)"; return }
  $Mods = Join-Path $Game "Mods"
  New-Item -ItemType Directory -Force $Mods | Out-Null
  try {
    $rel = Invoke-RestMethod -UseBasicParsing -TimeoutSec 15 -Headers $UA "https://api.github.com/repos/$($Config.Repo)/releases/tags/$($Config.Tag)"
  } catch {
    Log "could not reach GitHub ($($_.Exception.Message)); keeping the current mods"
    return
  }
  # Every mod of the pack is its own zip on the release: Mod Master is "StardewModMaster-test.zip",
  # the others "<name>-test.mod" (also a zip). Each one installs on its own, so one bad download never blocks the others.
  $found = 0
  foreach ($a in @($rel.assets | Sort-Object { [long]$_.id })) {
    $name = $null
    foreach ($ext in "-test.zip", "-test.mod") { if ($a.name.EndsWith($ext)) { $name = $a.name.Substring(0, $a.name.Length - $ext.Length) } }
    if (-not $name) { continue }
    $found++
    try { Install-One $Mods $name $a } catch { Log "${name}: $($_.Exception.Message); keeping the current build" }
  }
  if (-not $found) { Log "the release has no mods yet" }
}

Log "game folder: $(if ($Game) { $Game } else { 'not found' })"
try { Update-Mods } catch { Log "update failed ($($_.Exception.Message)); keeping the current mods" }
if ($UpdateOnly) { exit 0 }

# ---------------------------------------------------------------- 3. start the game through SMAPI
# Any extra arguments Steam passes after the game itself go to SMAPI as they are.
$extra = @($GameArgs | Where-Object { $_ -ne $GameExe } | ForEach-Object { '"' + ($_ -replace '"', '\"') + '"' })
$smapi = if ($Game) { Join-Path $Game "StardewModdingAPI.exe" } else { $null }
if ($smapi -and (Test-Path $smapi)) {
  Log "starting the game through SMAPI"
  Write-Host ""
  Write-Host "  Starting Stardew Valley with mods. This window closes by itself when the game does." -ForegroundColor Green
  $start = @{ FilePath = $smapi; WorkingDirectory = $Game; PassThru = $true }
  if ($extra) { $start.ArgumentList = $extra -join " " }
  $p = Start-Process @start
  $p.WaitForExit()
  exit $p.ExitCode
}
$exe = if ($GameExe) { $GameExe } elseif ($Game) { Join-Path $Game "Stardew Valley.exe" } else { $null }
if (-not $exe -or -not (Test-Path $exe)) {
  Log "game not found; in Steam, check that the Launch Options end with %command%"
  Start-Sleep 10
  exit 1
}
Log "SMAPI not found in the game folder; starting the game WITHOUT mods (run the installer again)"
Start-Sleep 5
$start = @{ FilePath = $exe; WorkingDirectory = (Split-Path $exe); PassThru = $true }
if ($extra) { $start.ArgumentList = $extra -join " " }
$p = Start-Process @start
$p.WaitForExit()
exit $p.ExitCode
