# Stardew Mod Master - in-game play-tester, start to finish, with one command.
# Builds Mod Master (or uses a zip you give it), puts it in a separate Mods folder (your
# normal Mods folder is not touched), starts Stardew through SMAPI with SMM_SELFTEST=1.
# Mod Master loads your most recent save, runs every play-test scenario, writes the report
# and quits WITHOUT saving. Then this prints the report. See docs/testing.md.
#
#   deploy\selftest.bat                 build this folder and play-test Mod Master on its own
#   deploy\selftest.bat -Pack           also install every other mod of the pack from the
#                                       test-latest release, and check they all load and run together
#   deploy\selftest.bat -Only pack,speed            only these scenarios
#   deploy\selftest.bat -Save "Farm_123456789"      this save instead of the latest
#   deploy\selftest.bat -Slow           slow, with a screenshot at each shown step
#   deploy\selftest.bat -Pack -Only meow:* -TestArgs "cats=3"   another mod's own play-tests (test API), with arguments
#   deploy\selftest.bat -Watcher on     the build watcher play-tests every new build of Mod Master and of
#                                       the pack mods that list play-tests in deploy\mods.json (off: -Watcher off)
#   deploy\selftest.bat -Pack -Only boss-trials              Stardew Baddies' boss trials (every boss)
#   deploy\selftest.bat -Pack -Only boss-trials -Boss Mudmaw,Guest     just these bosses
#   deploy\selftest.bat -Pack -AddMods C:\path\StardewBaddies.zip    use this build of a mod instead of the pack's
#
# With -Publish (the watcher uses it) the result is a pc-selftest tick or cross on the commit, and the report,
# logs, fight log and screenshots go to this repo's "selftest-results" release (see docs/testing.md).
#
# Exit code: 0 all passed (or all skipped), 1 something failed, 2 couldn't run (timeout, build failed), 3 the game is open (try later).
# Windows PowerShell 5.1.
param(
  [string]$Source = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path,
  [string]$ZipDir = "",          # use the mod zip in this folder instead of building
  [string]$GamePath = "",
  [int]$TimeoutMinutes = 6,
  [string]$Save = "",            # save folder name; default: the most recently played save
  [string]$Only = "",            # comma-separated scenario IDs (meow:* = all of one mod's); default: all
  [string]$TestArgs = "",        # run arguments, "name=value;scenario.name=value" (IPlayTest.Arg)
  [switch]$Slow,                 # pause and take a screenshot at each shown step (selftest\shots)
  [switch]$Online,               # check Steam's online services even though Steam doesn't start the game here
  [switch]$Pack,                 # add the rest of the pack (downloaded from the test-latest release)
  [string]$AddMods = "",         # comma-separated mod zips to add (they replace the pack's copy of the same mod)
  [string]$Boss = "",            # boss-trials: comma-separated boss IDs; default: every boss
  [string]$Commit = "",          # with -Publish: the commit to mark
  [string]$StatusRepo = "",      # with -Publish: the repo that commit is in (default: Mod Master's)
  [string]$ResultName = "StardewModMaster",   # with -Publish: name of the results on the selftest-results release
  [switch]$Publish,              # set a pc-selftest tick/cross on the commit and upload the results
  [switch]$NoStatus,             # with -Publish: upload the results but leave the commit's tick alone (play-test requests)
  [ValidateSet("", "on", "off")][string]$Watcher = ""
)
$ErrorActionPreference = "Continue"
. (Join-Path $PSScriptRoot "common.ps1")

$work   = Join-Path $SMMDir "selftest"
$mods   = Join-Path $work "Mods"
$report = Join-Path $work "report.txt"
New-Item -ItemType Directory -Force -Path $work | Out-Null

if ($Watcher) {
  $settings = Get-Settings
  $settings | Add-Member -NotePropertyName SelfTest -NotePropertyValue ($Watcher -eq "on") -Force
  $settings | ConvertTo-Json -Depth 5 | Set-Content -Path $SMMSettingsPath -Encoding UTF8
  Write-Host "Build watcher self-test is now $Watcher. It takes effect with the next new commit." -ForegroundColor Green
  exit 0
}

function Done([int]$code, [string]$text) {
  if ($code -eq 0) { Write-Host $text -ForegroundColor Green } else { Write-Host $text -ForegroundColor Red }
  exit $code
}

# ---- Find the game
if (-not $GamePath) {
  if (Test-Path $SMMSettingsPath) { $GamePath = (Get-Settings).GamePath }
}
if (-not $GamePath) {
  $targets = Join-Path $env:USERPROFILE "stardewvalley.targets"
  if (Test-Path $targets) {
    $m = [regex]::Match((Get-Content $targets -Raw), '<GamePath>([^<]+)</GamePath>')
    if ($m.Success) { $GamePath = $m.Groups[1].Value.Trim() }
  }
}
if (-not $GamePath) { Done 2 "Game path not found. Run deploy\setup-pc.bat or pass -GamePath." }
$smapi = Join-Path $GamePath "StardewModdingAPI.exe"
if (-not (Test-Path $smapi)) { Done 2 "SMAPI not found at $smapi. Pass -GamePath." }

if (Test-GameOpen) {
  Done 3 "Stardew Valley is already running. Close it and run the self-test again."
}

# ---- Build (or take the given zip)
if (-not $ZipDir) {
  $ZipDir = Join-Path $work "zip"
  if (Test-Path $ZipDir) { Remove-Item $ZipDir -Recurse -Force }
  $buildLog = Join-Path $work "build.log"
  Write-Host "Building Mod Master from $Source ..."
  & dotnet build (Join-Path $Source "src\StardewModMaster\StardewModMaster.csproj") -c Release `
      "-p:EnableModDeploy=false" "-p:ModZipPath=$ZipDir" "-p:GamePath=$GamePath" *> $buildLog
  if ($LASTEXITCODE -ne 0) { Get-Content $buildLog -Tail 30; Done 2 "Build failed; log: $buildLog" }
}
$zip = Get-ChildItem $ZipDir -Filter *.zip -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $zip) { Done 2 "No mod zip in $ZipDir." }

# ---- A Mods folder with only Mod Master in it (plus the pack with -Pack)
if (Test-Path $mods) { Remove-Item $mods -Recurse -Force }
New-Item -ItemType Directory -Force -Path $mods | Out-Null
Expand-Archive -Path $zip.FullName -DestinationPath $mods -Force
$expect = @()
if ($Pack) {
  $s = Get-Settings
  Write-Host "Downloading the rest of the pack from $($s.Repo) test-latest ..."
  try {
    $rel = Invoke-GhApi GET "repos/$($s.Repo)/releases/tags/test-latest" $null
    $headers = @{ Authorization = "Bearer $((gh auth token).Trim())"; Accept = "application/octet-stream" }
    foreach ($a in $rel.assets) {
      if ($a.name -notlike "*-test.mod") { continue }   # *-test.zip is Mod Master itself, built above
      $tmp = Join-Path $work "$($a.name).zip"
      Invoke-WebRequest -Uri $a.url -Headers $headers -OutFile $tmp -UseBasicParsing -ErrorAction Stop
      Expand-Archive -Path $tmp -DestinationPath $mods -Force
      Remove-Item $tmp -Force
      Write-Host "  added $($a.name) ($($a.label))"
    }
  } catch { Write-Host "  couldn't download the pack: $($_.Exception.Message)" -ForegroundColor Yellow }
}
foreach ($extra in ($AddMods -split "," | ForEach-Object { $_.Trim() } | Where-Object { $_ })) {
  if (-not (Test-Path $extra)) { Done 2 "No such mod zip: $extra" }
  $tmpDir = Join-Path $work "addmod"
  if (Test-Path $tmpDir) { Remove-Item $tmpDir -Recurse -Force }
  Expand-Archive -Path $extra -DestinationPath $tmpDir -Force
  foreach ($mf in (Get-ChildItem $tmpDir -Recurse -Filter manifest.json)) {
    $id = $null
    try { $id = ((Get-Content $mf.FullName -Raw) | ConvertFrom-Json).UniqueID } catch { }
    if (-not $id) { continue }
    foreach ($old in (Get-ChildItem $mods -Recurse -Filter manifest.json)) {
      $oldId = $null
      try { $oldId = ((Get-Content $old.FullName -Raw) | ConvertFrom-Json).UniqueID } catch { }
      if ($oldId -eq $id -and (Test-Path $old.DirectoryName)) { Remove-Item $old.DirectoryName -Recurse -Force; Write-Host "  replaced the pack's $id" }
    }
  }
  Get-ChildItem $tmpDir | ForEach-Object { Copy-Item $_.FullName $mods -Recurse -Force }
  Remove-Item $tmpDir -Recurse -Force
  Write-Host "  added $extra"
}
# The boss trials walk every boss through every act: give them time.
if ((",$Only," -like "*,boss-trials,*") -and -not $PSBoundParameters.ContainsKey("TimeoutMinutes")) { $TimeoutMinutes = 90 }
# Every mod in the folder must load; Mod Master checks the IDs from their manifests.
foreach ($mf in (Get-ChildItem $mods -Recurse -Filter manifest.json)) {
  try { $expect += ((Get-Content $mf.FullName -Raw) | ConvertFrom-Json).UniqueID } catch { }
}

# ---- Run
Remove-Item $report -ErrorAction SilentlyContinue
$env:SMM_SELFTEST = "1"
$env:SMM_SELFTEST_REPORT = $report
$env:SMM_SELFTEST_EXPECT = ($expect -join ",")
$env:SMM_SELFTEST_SAVE = $Save
$env:SMM_SELFTEST_ONLY = $Only
$env:SMM_SELFTEST_ARGS = $TestArgs
$shots = Join-Path $work "shots"
if (Test-Path $shots) { Remove-Item $shots -Recurse -Force }   # only this run's screenshots get uploaded
$env:SMM_SELFTEST_SHOTS = $shots
$env:SMM_SELFTEST_HOLD = ""
$env:SMM_SELFTEST_SLOW = $(if ($Slow) { "1" } else { "" })
$env:SMM_SELFTEST_ONLINE = $(if ($Online) { "1" } else { "" })
$env:SMM_SELFTEST_BOSS = $Boss
$bossReport = Join-Path $work "boss-trials.txt"
Remove-Item $bossReport -ErrorAction SilentlyContinue
Remove-Item (Join-Path $work "selftest-crash.txt") -ErrorAction SilentlyContinue
Write-Host "Starting Stardew Valley for the play-test. It loads your latest save (never saved), runs, and closes by itself; please don't touch it ..."
$started = Get-Date
$proc = Start-Process -FilePath $smapi -ArgumentList @("--mods-path", "`"$mods`"") -WorkingDirectory $GamePath -PassThru
if (-not $proc.WaitForExit($TimeoutMinutes * 60 * 1000)) {
  Write-Host "Timed out after $TimeoutMinutes minutes; closing the game."
  Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
  Get-Process -Name "Stardew Valley" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
}
Remove-Item Env:SMM_SELFTEST, Env:SMM_SELFTEST_REPORT, Env:SMM_SELFTEST_EXPECT, Env:SMM_SELFTEST_SAVE, Env:SMM_SELFTEST_ONLY, Env:SMM_SELFTEST_ARGS, Env:SMM_SELFTEST_SHOTS, Env:SMM_SELFTEST_HOLD, Env:SMM_SELFTEST_SLOW, Env:SMM_SELFTEST_ONLINE, Env:SMM_SELFTEST_BOSS -ErrorAction SilentlyContinue

$smapiLog = Join-Path $env:APPDATA "StardewValley\ErrorLogs\SMAPI-latest.txt"
if (Test-Path $smapiLog) { Copy-Item $smapiLog (Join-Path $work "SMAPI-latest.txt") -Force }

# ---- Result
$code = 2
$summary = "No report: the game closed or timed out before the self-test finished. See $work\SMAPI-latest.txt"
if ((Test-Path $report) -and ((Get-Item $report).LastWriteTime -ge $started)) {
  $text = Get-Content $report -Raw
  Write-Host ""
  Write-Host $text
  $line = ($text -split "`n" | Where-Object { $_ -like "SMM-SELFTEST RESULT:*" } | Select-Object -First 1)
  if ($line) { $summary = $line.Trim() }
  # SKIP: every scenario was skipped (none failed); not a failure.
  $code = if ($line -like "*RESULT: PASS*" -or $line -like "*RESULT: SKIP*") { 0 } else { 1 }
  $crash = Join-Path $work "selftest-crash.txt"
  if (Test-Path $crash) { Write-Host "Where it stopped (also in $crash):" -ForegroundColor Yellow; Get-Content $crash | Select-Object -First 40 | Write-Host }
  # SMAPI errors from any mod, so a pack problem shows up here too.
  $log = Join-Path $work "SMAPI-latest.txt"
  if (Test-Path $log) {
    $errors = Select-String -Path $log -Pattern '\sERROR\s' | Select-Object -First 15
    if ($errors) {
      Write-Host "SMAPI logged errors (full log: $log):" -ForegroundColor Yellow
      $errors | ForEach-Object { Write-Host "  $($_.Line)" }
    }
  }
} else {
  Set-Content -Path $report -Value "SMM-SELFTEST RESULT: FAIL (did not finish)`n$summary"
}

if (Test-Path $bossReport) {
  Write-Host ""
  Write-Host "Boss trials (also in $bossReport):" -ForegroundColor Cyan
  Get-Content $bossReport | Write-Host
}
if ($Slow) { Write-Host "Screenshots: $shots" }
if ($Publish) {
  $s = Get-Settings
  $sha = $Commit
  if (-not $sha) { $sha = (git -C $Source rev-parse HEAD).Trim() }
  $state = if ($code -eq 0) { "success" } else { "failure" }
  $on = if ($StatusRepo) { $StatusRepo } else { $s.Repo }
  if (-not $NoStatus) { Set-CommitStatus $on $sha $state $(if ($code -eq 0) { "Play-test passed. $summary" } else { "Play-test failed. $summary" }) "pc-selftest" }
  Publish-SelfTestResults $s.Repo $sha $ResultName $work $mods
}

Done $code $summary
