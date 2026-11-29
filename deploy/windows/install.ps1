# Stardew Mod Master - one-time setup for a Windows PC player (someone who just plays; no building).
# The Windows twin of deploy/deck/install.sh. Normally started by double-clicking
# Install-Stardew-ModMaster.bat, which downloads this file from the repo. It:
#   1. finds Stardew Valley
#   2. installs SMAPI if it's missing
#   3. installs the auto-update launcher in %LOCALAPPDATA%\StardewModMaster-player
#   4. installs the mod pack now
#   5. sets Stardew's Steam Launch Options (closes and reopens Steam)
# Running it again is safe (refreshes everything, keeps SMAPI and each mod's settings).
# Test switches: -GamePath <folder> (skip the search), -From <folder> (take the launcher files from
# there instead of GitHub), -NoSmapi, -NoSteam (skip those steps).
# Keep this file ASCII only: Windows PowerShell 5.1 reads scripts without a BOM as ANSI.
param(
  [string]$GamePath,
  [string]$From,
  [switch]$NoSmapi,
  [switch]$NoSteam,
  [string]$Repo = "afterian/stardewmodmaster",
  [string]$Branch = "main"
)
$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"
try { [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12 } catch { }
Add-Type -AssemblyName System.IO.Compression.FileSystem

$Dir = Join-Path $env:LOCALAPPDATA "StardewModMaster-player"
New-Item -ItemType Directory -Force $Dir | Out-Null
try { Start-Transcript -Path (Join-Path $Dir "install.log") -Force | Out-Null } catch { }

function Step($n, $text) { Write-Host ""; Write-Host "[$n/5] $text" -ForegroundColor Cyan }
function Ok($text)       { Write-Host "  $text" -ForegroundColor Green }
function Fail($text) {
  Write-Host ""
  Write-Host "  PROBLEM: $text" -ForegroundColor Red
  Write-Host "  Send afterian a screenshot of this window."
  try { Stop-Transcript | Out-Null } catch { }
  exit 1
}
function Fetch([string]$Path, [string]$Out) {
  if ($From) { Copy-Item -Force (Join-Path $From (Split-Path $Path -Leaf)) $Out; return }
  Invoke-WebRequest -UseBasicParsing -TimeoutSec 60 -OutFile $Out `
    -Headers @{ "User-Agent" = "StardewModMaster-player"; Accept = "application/vnd.github.raw" } `
    "https://api.github.com/repos/$Repo/contents/$($Path)?ref=$Branch"
}

Write-Host ""
Write-Host "  Stardew Mod Master: setting up this PC to play afterian's modded Stardew." -ForegroundColor Cyan
Write-Host "  This takes a minute or two. Leave this window open until it says it's done."

while (Get-Process -Name "StardewModdingAPI", "Stardew Valley" -ErrorAction SilentlyContinue) {
  Write-Host ""
  Write-Host "  Stardew Valley is running. Close the game, then press Enter here." -ForegroundColor Yellow
  Read-Host | Out-Null
}

# ---------------------------------------------------------------- 1. game folder
Step 1 "Finding Stardew Valley"
function Get-SteamRoot {
  foreach ($k in "HKCU:\Software\Valve\Steam", "HKLM:\SOFTWARE\WOW6432Node\Valve\Steam", "HKLM:\SOFTWARE\Valve\Steam") {
    $p = Get-ItemProperty $k -ErrorAction SilentlyContinue
    if ($p -and $p.SteamPath -and (Test-Path $p.SteamPath))     { return ($p.SteamPath -replace '/', '\') }
    if ($p -and $p.InstallPath -and (Test-Path $p.InstallPath)) { return ($p.InstallPath -replace '/', '\') }
  }
  if (Test-Path "C:\Program Files (x86)\Steam\steam.exe") { return "C:\Program Files (x86)\Steam" }
  return $null
}
function Find-Game {
  $roots = @()
  foreach ($k in "HKCU:\Software\Valve\Steam", "HKLM:\SOFTWARE\WOW6432Node\Valve\Steam", "HKLM:\SOFTWARE\Valve\Steam") {
    $p = Get-ItemProperty $k -ErrorAction SilentlyContinue
    if ($p -and $p.SteamPath)   { $roots += $p.SteamPath }
    if ($p -and $p.InstallPath) { $roots += $p.InstallPath }
  }
  $roots += "C:\Program Files (x86)\Steam"
  $libs = @()
  foreach ($root in ($roots | Select-Object -Unique)) {
    $root = $root -replace '/', '\'
    $libs += $root
    $vdf = Join-Path $root "steamapps\libraryfolders.vdf"
    if (Test-Path $vdf) {
      foreach ($m in [regex]::Matches((Get-Content $vdf -Raw), '"path"\s+"([^"]+)"')) { $libs += ($m.Groups[1].Value -replace '\\\\', '\') }
    }
  }
  # Prefer a copy that already has SMAPI (an empty leftover folder can exist in another library).
  $first = $null
  foreach ($lib in ($libs | Select-Object -Unique)) {
    $g = Join-Path $lib "steamapps\common\Stardew Valley"
    if (-not (Test-Path (Join-Path $g "Stardew Valley.dll"))) { continue }
    if (Test-Path (Join-Path $g "StardewModdingAPI.exe")) { return $g }
    if (-not $first) { $first = $g }
  }
  return $first
}
$game = if ($GamePath) { $GamePath } else { Find-Game }
if (-not $game) {
  Write-Host "  Couldn't find it by itself. In Steam: right-click Stardew Valley > Manage > Browse local files,"
  Write-Host "  click the address bar at the top of that window, copy the path and paste it here (right-click pastes)."
  $game = (Read-Host "  Game folder").Trim('"', ' ')
}
if (-not (Test-Path (Join-Path $game "Stardew Valley.dll"))) {
  Fail "No Stardew Valley in '$game'. Install Stardew Valley in Steam, start it once, quit, then run this again."
}
Ok "Found: $game"

# ---------------------------------------------------------------- 2. SMAPI
Step 2 "Checking SMAPI (the mod loader)"
$smapiExe = Join-Path $game "StardewModdingAPI.exe"
if (Test-Path $smapiExe) {
  Ok "SMAPI is already installed; keeping it."
} elseif ($NoSmapi) {
  Ok "Skipped (-NoSmapi)."
} else {
  Write-Host "  Installing SMAPI from https://smapi.io (its official GitHub download)..."
  $tmp = Join-Path ([IO.Path]::GetTempPath()) ("smm-smapi-" + [guid]::NewGuid().ToString("N"))
  New-Item -ItemType Directory $tmp | Out-Null
  try {
    $rel = Invoke-RestMethod -UseBasicParsing -TimeoutSec 30 -Headers @{ "User-Agent" = "StardewModMaster-player" } "https://api.github.com/repos/Pathoschild/SMAPI/releases/latest"
    # Since SMAPI 4.5 the release has "SMAPI-<v>-installer.zip" and "...-installer-double-zipped.zip". Prefer the plain one.
    $asset = @($rel.assets | Where-Object { $_.name -match '(?i)installer.*\.zip$' -and $_.name -notmatch '(?i)developer' } |
      Sort-Object @{ Expression = { $_.name -match '(?i)double' } }, @{ Expression = { $_.name.Length } }) | Select-Object -First 1
    if (-not $asset) { throw "couldn't find the SMAPI download" }
    Write-Host "  Downloading $($asset.name)"
    $zip = Join-Path $tmp "smapi.zip"
    Invoke-WebRequest -UseBasicParsing -TimeoutSec 300 -Headers @{ "User-Agent" = "StardewModMaster-player" } $asset.browser_download_url -OutFile $zip
    $x = Join-Path $tmp "x"
    [IO.Compression.ZipFile]::ExtractToDirectory($zip, $x)
    # Unzip any zip inside too (the double-zipped download, or a future layout change).
    for ($depth = 0; $depth -lt 2; $depth++) {
      foreach ($inner in @(Get-ChildItem $x -Recurse -Filter *.zip)) {
        $to = $inner.FullName.Substring(0, $inner.FullName.Length - 4)
        if (-not (Test-Path $to)) { [IO.Compression.ZipFile]::ExtractToDirectory($inner.FullName, $to) }
      }
    }
    $installer = Get-ChildItem $x -Recurse -Filter "SMAPI.Installer.exe" | Where-Object { $_.FullName -match '\\windows\\' } | Select-Object -First 1
    if (-not $installer) { throw "the SMAPI download didn't contain the Windows installer" }
    Write-Host "  Installing SMAPI into: $game"
    # --install/--game-path/--no-prompt skip SMAPI's questions; an empty input answers anything left.
    $empty = Join-Path $tmp "empty.txt"
    Set-Content $empty ""
    $p = Start-Process -FilePath $installer.FullName -WorkingDirectory $installer.DirectoryName -NoNewWindow -PassThru `
      -ArgumentList "--install --game-path `"$game`" --no-prompt" -RedirectStandardInput $empty
    if (-not $p.WaitForExit(300000)) { try { $p.Kill() } catch { } }
  } catch {
    Write-Host "  $($_.Exception.Message)" -ForegroundColor Yellow
  } finally {
    Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue
  }
  if (-not (Test-Path $smapiExe)) {
    Fail "SMAPI didn't install. Install it by hand: download it from https://smapi.io, unzip it, double-click 'install on Windows.bat' and choose install. Then run this setup again; it will skip SMAPI."
  }
  Ok "SMAPI is ready."
}

# ---------------------------------------------------------------- 3. launcher
Step 3 "Installing the auto-updater"
try {
  Fetch "deploy/windows/launch.ps1" (Join-Path $Dir "launch.ps1")
  Fetch "deploy/windows/set-launch-options.ps1" (Join-Path $Dir "set-launch-options.ps1")
} catch {
  Fail "Couldn't download the auto-updater ($($_.Exception.Message)). Check the internet connection and run this again."
}
# Steam's Launch Options run launch.bat, which runs launch.ps1.
Set-Content -Encoding ASCII (Join-Path $Dir "launch.bat") @(
  "@echo off",
  "rem Stardew Mod Master: Steam's Launch Options for Stardew Valley start this file.",
  "rem It updates the mod pack, then starts the game through SMAPI.",
  "title Stardew Mod Master",
  "powershell -NoProfile -ExecutionPolicy Bypass -File `"%~dp0launch.ps1`" %*"
)
$config = [ordered]@{ Repo = $Repo; Branch = $Branch; Tag = "test-latest"; GamePath = $game; AutoUpdate = $true }
$configFile = Join-Path $Dir "config.json"
if (Test-Path $configFile) {
  # Keep a player's own choices (AutoUpdate, Tag) when running this again.
  try {
    $old = Get-Content $configFile -Raw | ConvertFrom-Json
    if ($null -ne $old.AutoUpdate) { $config.AutoUpdate = [bool]$old.AutoUpdate }
    if ($old.Tag) { $config.Tag = $old.Tag }
  } catch { }
}
$config | ConvertTo-Json | Set-Content (Join-Path $Dir "config.json")
Ok "Installed in $Dir"

# ---------------------------------------------------------------- 4. mods
Step 4 "Installing the mod pack"
$env:SMM_LAUNCHER_RELAUNCHED = "1"   # the launcher was just downloaded; no need to update it again
& (Join-Path $Dir "launch.ps1") -UpdateOnly
Remove-Item Env:\SMM_LAUNCHER_RELAUNCHED -ErrorAction SilentlyContinue
$mods = @(Get-ChildItem (Join-Path $Dir "installed-*.txt") -ErrorAction SilentlyContinue)
if (-not $mods) { Fail "No mods were installed. Check the internet connection and run this again." }
Ok "$($mods.Count) mods installed."

# ---------------------------------------------------------------- 5. Steam Launch Options
Step 5 "Setting Stardew's Launch Options in Steam"
$launchOptions = "`"$(Join-Path $Dir 'launch.bat')`" %command%"
$setOk = $false
if ($NoSteam) {
  Ok "Skipped (-NoSteam)."
  $setOk = $true
} else {
  $steamRoot = Get-SteamRoot
  $steamExe = if ($steamRoot) { Join-Path $steamRoot "steam.exe" } else { $null }
  $wasRunning = [bool](Get-Process -Name "steam" -ErrorAction SilentlyContinue)
  if ($wasRunning -and $steamExe -and (Test-Path $steamExe)) {
    Write-Host "  Closing Steam for a moment (it saves its settings when it closes)..."
    Start-Process -FilePath $steamExe -ArgumentList "-shutdown"
    for ($i = 0; $i -lt 60 -and (Get-Process -Name "steam" -ErrorAction SilentlyContinue); $i++) { Start-Sleep 1 }
  }
  if (Get-Process -Name "steam" -ErrorAction SilentlyContinue) {
    Write-Host "  Steam didn't close."
  } elseif ($steamRoot) {
    & (Join-Path $Dir "set-launch-options.ps1") -Options $launchOptions -SteamPath $steamRoot
    $setOk = ($LASTEXITCODE -eq 0)
  } else {
    Write-Host "  Couldn't find Steam."
  }
  if ($wasRunning -and $steamExe -and (Test-Path $steamExe) -and -not (Get-Process -Name "steam" -ErrorAction SilentlyContinue)) {
    Write-Host "  Starting Steam again..."
    Start-Process -FilePath $steamExe
  }
}

Write-Host ""
if ($setOk) {
  Write-Host "  All set!" -ForegroundColor Green
  Write-Host "  Start Stardew Valley from Steam as usual. Each time, a small window checks for mod updates"
  Write-Host "  first, then the game starts with SMAPI (a black console window opens next to the game; leave it open)."
} else {
  try { Set-Clipboard -Value $launchOptions } catch { }
  Write-Host "  Almost done. One step left:" -ForegroundColor Yellow
  Write-Host "  In Steam, right-click Stardew Valley > Properties > General > Launch Options, and paste"
  Write-Host "  (Ctrl+V; it's already copied) this line:"
  Write-Host ""
  Write-Host "  $launchOptions"
  Write-Host ""
  Write-Host "  Then start Stardew Valley from Steam."
}
try { Stop-Transcript | Out-Null } catch { }
