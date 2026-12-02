# Stardew Mod Master - run the play-tests the watcher queued (one per call).
# The watcher queues a play-test for every new build of Mod Master (and of each pack mod that lists
# play-tests in deploy\mods.json, "selftest": "<scenario ids>") when watcher self-tests are on
# (deploy\selftest.bat -Watcher on). This runs the oldest one, but only while the game is closed, so it
# never takes over a game you're playing: a run that finds the game open stays queued for the next minute.
# Play-test requests (issues labelled "play-test", see pick-up-requests.ps1) wait in the same queue; when one has
# run, it gets an answer on its issue with the result and the report links, and is closed.
# Called by the watcher every minute. Windows PowerShell 5.1.
$ErrorActionPreference = "Continue"
. (Join-Path $PSScriptRoot "common.ps1")
$s = Get-Settings
if ($s.SelfTest -ne $true) { exit 0 }
if (Test-GameOpen) { exit 0 }

$run = Get-PendingSelfTests | Select-Object -First 1
if (-not $run) { exit 0 }

$short = $run.Sha.Substring(0, [Math]::Min(7, $run.Sha.Length))
Write-Host "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') play-testing $($run.Name) $short ($($run.Only))"
$params = @{
  Source         = $run.Source
  Commit         = $run.Sha
  StatusRepo     = $run.StatusRepo
  ResultName     = $run.Name
  TimeoutMinutes = [int]$run.Minutes
  Publish        = $true
}
if ($run.ZipDir -and (Test-Path $run.ZipDir)) { $params.ZipDir = $run.ZipDir }
if ($run.Only) { $params.Only = $run.Only }
if ($run.TestArgs) { $params.TestArgs = $run.TestArgs }
if ($run.Request) { $params.NoStatus = $true }   # a request answers on its issue, not with a tick on a commit
if ($run.Pack) { $params.Pack = $true }
& (Join-Path $PSScriptRoot "selftest.ps1") @params
$code = $LASTEXITCODE
if ($code -eq 3) {
  Write-Host "  the game was opened; $($run.Name) stays queued"
} else {
  Remove-Item $run.File -ErrorAction SilentlyContinue
  Write-Host "  $($run.Name) $short play-test exit code $code"
  if ($run.Request) { Complete-PlayTestRequest $run $code }
}
