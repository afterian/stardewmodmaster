# Stardew Mod Master - pick up play-test requests (so Claude, or you, can start a run from anywhere).
# A request is an open issue in this repo with the label "play-test", opened by the repo's owner, whose text
# holds one JSON object, e.g.:
#   { "only": "baddies:mine-*", "args": "bosses=Mudmaw", "minutes": 45, "pack": true }
# only = scenario ids or globs (as -Only), args = run arguments (as -TestArgs), minutes = time limit (1-120,
# default 30), pack = add the rest of the pack (default true).
# This queues it behind the other waiting play-tests (they run one at a time, only while the game is closed),
# labels the issue "play-test-queued" and says so on it. run-pending-selftests.ps1 runs it and answers on the
# issue with the result and the links to the report, then closes it.
# Only the repo owner's issues count, and a request can only pick scenarios and arguments of mods already in the
# pack: it never brings code to this PC. Called by the watcher every minute. Windows PowerShell 5.1.
$ErrorActionPreference = "Continue"
. (Join-Path $PSScriptRoot "common.ps1")
$s = Get-Settings
$repo = $s.Repo
$owner = $repo.Split('/')[0]

try {
  $issues = @(Invoke-GhApi GET "repos/$repo/issues?labels=play-test&state=open&creator=$owner&per_page=20&sort=created&direction=asc" $null)
} catch {
  exit 0   # offline or GitHub is down: try again next minute
}

foreach ($i in $issues) {
  if ($i.pull_request) { continue }
  if (@($i.labels | ForEach-Object { $_.name }) -contains "play-test-queued") { continue }
  if ($i.user.login -ne $owner) { continue }
  $n = $i.number
  $req = Read-PlayTestRequest ([string]$i.body)
  if ($req.Error) {
    Add-RequestComment $repo $n "Couldn't take this play-test request: $($req.Error)`n`nWrite one JSON object, for example:`n``````json`n{ `"only`": `"baddies:mine-*`", `"args`": `"`", `"minutes`": 45, `"pack`": true }`n``````"
    try { Invoke-GhApi PATCH "repos/$repo/issues/$n" @{ state = "closed" } | Out-Null } catch { }
    Write-Host "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') play-test request #${n} refused: $($req.Error)"
    continue
  }
  $statePath = Join-Path $SMMDir "last-built.txt"
  $sha = if (Test-Path $statePath) { (Get-Content $statePath -Raw).Trim() } else { "" }
  Add-PendingSelfTest "request-$n" @{
    Sha = $sha; Source = (Join-Path $SMMDir "build"); ZipDir = (Join-Path $env:TEMP "StardewModMaster-zip")
    StatusRepo = ""; Only = $req.Only; TestArgs = $req.Args; Pack = $req.Pack; Minutes = $req.Minutes
    Request = $n; RequestRepo = $repo
  }
  try { Invoke-GhApi POST "repos/$repo/issues/$n/labels" @{ labels = @("play-test-queued") } | Out-Null } catch { }
  $when = if ($s.SelfTest -eq $true) { "It runs as soon as the game is closed (one run at a time)." } else { "Play-tests are switched off on the PC, so it waits until they're on again (deploy\selftest.bat -Watcher on) and the game is closed." }
  $what = '`-Only ' + $req.Only + '`'
  if ($req.Args) { $what += ' `-TestArgs ' + $req.Args + '`' }
  $what += ", up to $($req.Minutes) minutes"
  if ($req.Pack) { $what += ", with the whole pack" }
  Add-RequestComment $repo $n "Queued: $what. $when"
  Write-Host "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') play-test request #${n} queued ($($req.Only))"
}
