# Shared helpers for the PC scripts. Windows PowerShell 5.1 compatible.
$Global:SMMDir = Join-Path $env:LOCALAPPDATA "StardewModMaster"
$Global:SMMSettingsPath = Join-Path $Global:SMMDir "settings.json"

function Get-Settings {
  if (-not (Test-Path $Global:SMMSettingsPath)) { throw "Not set up yet. Double-click deploy\setup-pc.bat first." }
  Get-Content $Global:SMMSettingsPath -Raw | ConvertFrom-Json
}

function Invoke-GhApi([string]$Method, [string]$Path, $Data) {
  # gh is signed in already; its token never leaves this PC except to GitHub.
  $headers = @{
    Authorization          = "Bearer $((gh auth token).Trim())"
    Accept                 = "application/vnd.github+json"
    "X-GitHub-Api-Version" = "2022-11-28"
  }
  [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
  $url = if ($Path -like "https://*") { $Path } else { "https://api.github.com/$Path" }
  $json = if ($null -ne $Data) { $Data | ConvertTo-Json -Depth 5 } else { $null }
  Invoke-RestMethod -Method $Method -Uri $url -Headers $headers -Body $json -ContentType "application/json" -ErrorAction Stop
}

function Upload-Asset([string]$Repo, $ReleaseId, [string]$File, [string]$Name, [string]$ContentType) {
  $headers = @{ Authorization = "Bearer $((gh auth token).Trim())"; Accept = "application/vnd.github+json" }
  $url = "https://uploads.github.com/repos/$Repo/releases/$ReleaseId/assets?name=$([uri]::EscapeDataString($Name))"
  Invoke-RestMethod -Method POST -Uri $url -Headers $headers -InFile $File -ContentType $ContentType -ErrorAction Stop
}

function Get-OrCreate-Release([string]$Repo, [string]$Tag, [string]$Sha, [string]$Name = "Test build (Steam Decks)", [string]$Body = "Rolling test build.") {
  try { return Invoke-GhApi GET "repos/$Repo/releases/tags/$Tag" $null } catch { }
  Invoke-GhApi POST "repos/$Repo/releases" @{
    tag_name = $Tag; target_commitish = $Sha; name = $Name
    body = $Body; prerelease = $true; make_latest = "false"
  }
}

# Uploads a play-test run's results to this repo's "selftest-results" release, so Claude (or you) can read
# them from anywhere: <Name>-<sha7>.txt (the report) and <Name>-<sha7>.zip (report, crash notes, SMAPI log,
# fight log, screenshots), plus <Name>-latest.* copies. Keeps the newest 40 runs. Never throws.
function Publish-SelfTestResults([string]$Repo, [string]$Sha, [string]$Name, [string]$Work, [string]$ModsDir) {
  try {
    $short = if ($Sha.Length -ge 7) { $Sha.Substring(0, 7) } else { $Sha }
    $out = Join-Path $Work "results"
    if (Test-Path $out) { Remove-Item $out -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $out | Out-Null
    foreach ($f in @("report.txt", "report.json", "selftest-crash.txt", "SMAPI-latest.txt")) {
      $p = Join-Path $Work $f
      if (Test-Path $p) { Copy-Item $p $out }
    }
    $fight = Get-ChildItem $ModsDir -Recurse -Filter "fight-log.csv" -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($fight) { Copy-Item $fight.FullName $out }
    $shots = Join-Path $Work "shots"
    if (Test-Path $shots) { Copy-Item $shots (Join-Path $out "shots") -Recurse }
    $files = Join-Path $Work "files"   # what scenarios kept with IPlayTest.Attach
    if (Test-Path $files) { Copy-Item $files (Join-Path $out "files") -Recurse }
    $zip = Join-Path $Work "results.zip"
    if (Test-Path $zip) { Remove-Item $zip -Force }
    Compress-Archive -Path (Join-Path $out "*") -DestinationPath $zip -Force

    $rel = Get-OrCreate-Release $Repo "selftest-results" $Sha "Play-test results" "In-game play-test results from the PC: <mod>-<commit>.txt is the report, the .zip has the logs, fight log and screenshots. Written by deploy/pc/selftest.ps1 -Publish."
    $assets = @(Invoke-GhApi GET "repos/$Repo/releases/$($rel.id)/assets?per_page=100" $null)
    $names = @("$Name-$short.txt", "$Name-$short.zip", "$Name-latest.txt", "$Name-latest.zip")
    foreach ($a in $assets) { if ($names -contains $a.name) { Invoke-GhApi DELETE "repos/$Repo/releases/assets/$($a.id)" $null | Out-Null } }
    $report = Join-Path $Work "report.txt"
    if (Test-Path $report) {
      Upload-Asset $Repo $rel.id $report "$Name-$short.txt" "text/plain" | Out-Null
      Upload-Asset $Repo $rel.id $report "$Name-latest.txt" "text/plain" | Out-Null
    }
    Upload-Asset $Repo $rel.id $zip "$Name-$short.zip" "application/zip" | Out-Null
    Upload-Asset $Repo $rel.id $zip "$Name-latest.zip" "application/zip" | Out-Null

    # Keep the newest 40 runs (each run is a .txt and a .zip).
    $runs = @(Invoke-GhApi GET "repos/$Repo/releases/$($rel.id)/assets?per_page=100" $null) |
      Where-Object { $_.name -notlike "*-latest.*" } | Sort-Object created_at -Descending
    if ($runs.Count -gt 80) { $runs | Select-Object -Skip 80 | ForEach-Object { Invoke-GhApi DELETE "repos/$Repo/releases/assets/$($_.id)" $null | Out-Null } }
    Write-Host "Results uploaded: https://github.com/$Repo/releases/tag/selftest-results ($Name-$short)"
  } catch {
    Write-Host "Couldn't upload the results: $($_.Exception.Message)" -ForegroundColor Yellow
  }
}

# A play-test that couldn't run because the game was open waits here, and runs once the game is closed.
function Get-PendingSelfTests {
  Get-ChildItem $Global:SMMDir -Filter "selftest-pending-*.json" -ErrorAction SilentlyContinue |
    Sort-Object LastWriteTime | ForEach-Object { try { Get-Content $_.FullName -Raw | ConvertFrom-Json | Add-Member -NotePropertyName File -NotePropertyValue $_.FullName -PassThru } catch { } }
}

function Add-PendingSelfTest([string]$Name, [hashtable]$Run) {
  $Run.Name = $Name
  $Run | ConvertTo-Json -Depth 5 | Set-Content -Path (Join-Path $Global:SMMDir "selftest-pending-$Name.json") -Encoding UTF8
}

# ---- Play-test requests (pick-up-requests.ps1): an issue with the "play-test" label holding one JSON object.

# Reads a request's JSON out of an issue's text. Returns Only, Args, Minutes (1-120), Pack, or Error.
function Read-PlayTestRequest([string]$Body) {
  $start = $Body.IndexOf("{"); $end = $Body.LastIndexOf("}")
  if ($start -lt 0 -or $end -le $start) { return @{ Error = "there's no JSON object in it." } }
  try { $j = $Body.Substring($start, $end - $start + 1) | ConvertFrom-Json -ErrorAction Stop } catch { return @{ Error = "its JSON doesn't parse ($($_.Exception.Message))." } }
  $only = if ($j.only) { ([string]$j.only).Trim() } else { "" }
  if (-not $only) { return @{ Error = "it has no ""only"" (which scenarios to run, e.g. ""baddies:*"")." } }
  if ($only.Length -gt 400 -or $only -notmatch '^[A-Za-z0-9:*,._\- ]+$') { return @{ Error = """only"" may hold scenario ids, ':', '*', ',' and '-' only." } }
  $testArgs = if ($j.args) { ([string]$j.args).Trim() } else { "" }
  if ($testArgs.Length -gt 500 -or $testArgs -match '[\r\n"`]') { return @{ Error = """args"" must be one line of name=value pairs, without quotes." } }
  $minutes = 30
  if ($null -ne $j.minutes) {
    $m = 0
    if (-not [int]::TryParse([string]$j.minutes, [ref]$m) -or $m -lt 1 -or $m -gt 120) { return @{ Error = """minutes"" must be a whole number from 1 to 120." } }
    $minutes = $m
  }
  $pack = if ($null -ne $j.pack) { [bool]$j.pack } else { $true }
  return @{ Only = $only; Args = $testArgs; Minutes = $minutes; Pack = $pack }
}

function Add-RequestComment([string]$Repo, [int]$Number, [string]$Text) {
  try { Invoke-GhApi POST "repos/$Repo/issues/$Number/comments" @{ body = "$Text`n`n_Posted by the Mod Master PC watcher._" } | Out-Null } catch { }
}

# After a request's run: the result line and links to its report and files, then close the issue.
function Complete-PlayTestRequest($Run, [int]$Code) {
  $repo = $Run.RequestRepo; $n = [int]$Run.Request
  $report = Join-Path $Global:SMMDir "selftest\report.txt"
  $line = if (Test-Path $report) { (Get-Content $report | Where-Object { $_ -like "SMM-SELFTEST RESULT:*" } | Select-Object -First 1) } else { $null }
  if (-not $line) { $line = "SMM-SELFTEST RESULT: FAIL (no report; exit code $Code)" }
  $failed = if (Test-Path $report) { @(Get-Content $report | Where-Object { $_ -like "[[]FAIL]*" -or $_ -like "[[]CRASH]*" -or $_ -like "    x *" } | Select-Object -First 25) } else { @() }
  $sha = [string]$Run.Sha
  $short = if ($sha.Length -ge 7) { $sha.Substring(0, 7) } else { $sha }
  $base = "https://github.com/$repo/releases/download/selftest-results/$($Run.Name)-$short"
  $text = "**$line**`n`nReport: $base.txt`nFiles (report.json, logs, screenshots): $base.zip"
  if ($failed.Count -gt 0) { $text += "`n`n``````n$($failed -join "`n")`n``````" }
  Add-RequestComment $repo $n $text
  try { Invoke-GhApi PATCH "repos/$repo/issues/$n" @{ state = "closed" } | Out-Null } catch { }
}

function Test-GameOpen { [bool](Get-Process -Name "StardewModdingAPI", "Stardew Valley" -ErrorAction SilentlyContinue) }

# Upload under a temporary name, delete the old zip, then rename, so a Deck never sees a release without a zip.
function Publish-Zip([string]$Repo, [string]$Tag, [string]$Zip, [string]$Version, [string]$Notes, [string]$Sha, [string]$AssetBase = "StardewModMaster", [switch]$KeepNotes, [string]$Ext = ".zip") {
  $rel = Get-OrCreate-Release $Repo $Tag $Sha
  # Other mods in the pack share this release; only this repo's own builds rewrite the notes and move the tag.
  if (-not $KeepNotes) {
    Invoke-GhApi PATCH "repos/$Repo/releases/$($rel.id)" @{ body = $Notes; prerelease = $true } | Out-Null
    try { Invoke-GhApi PATCH "repos/$Repo/git/refs/tags/$Tag" @{ sha = $Sha; force = $true } | Out-Null } catch { }
  }
  $new = Upload-Asset $Repo $rel.id $Zip "$AssetBase-uploading-$([guid]::NewGuid().ToString('N').Substring(0,8))$Ext" "application/zip"
  foreach ($a in (Invoke-GhApi GET "repos/$Repo/releases/$($rel.id)/assets?per_page=100" $null)) {
    if ($a.id -ne $new.id -and ($a.name -eq "$AssetBase-test$Ext" -or $a.name -like "$AssetBase-uploading-*$Ext")) { Invoke-GhApi DELETE "repos/$Repo/releases/assets/$($a.id)" $null | Out-Null }
  }
  Invoke-GhApi PATCH "repos/$Repo/releases/assets/$($new.id)" @{ name = "$AssetBase-test$Ext"; label = $Version } | Out-Null
}

# Shows a green tick or red cross next to the commit on GitHub.
function Set-CommitStatus([string]$Repo, [string]$Sha, [string]$State, [string]$Text, [string]$Context = "pc-build") {
  if ($Text.Length -gt 139) { $Text = $Text.Substring(0, 139) }
  try { Invoke-GhApi POST "repos/$Repo/statuses/$Sha" @{ state = $State; context = $Context; description = $Text } | Out-Null } catch { }
}

# The watcher runs its script from its own build copy. When a new commit changes watch.ps1,
# restart the watcher task so the new version runs, after the old one has finished this build
# (it writes last-built.txt last, after any self-test). Does nothing outside the watcher.
function Update-Watcher([string]$Source, [string]$Sha) {
  try {
    $work = Join-Path $Global:SMMDir "build"
    if ((Resolve-Path $Source).Path.TrimEnd('\') -ne (Resolve-Path $work -ErrorAction Stop).Path.TrimEnd('\')) { return }
    $script = Join-Path $work "deploy\pc\watch.ps1"
    $hashFile = Join-Path $Global:SMMDir "watcher-running.hash"
    $now = (Get-FileHash $script -Algorithm SHA256).Hash
    $running = if (Test-Path $hashFile) { (Get-Content $hashFile -Raw).Trim() } else { "" }
    if ($now -eq $running) { return }
    $state = Join-Path $Global:SMMDir "last-built.txt"
    $cmd = "`$end=(Get-Date).AddMinutes(20); while ((Get-Date) -lt `$end) { if ((Test-Path '$state') -and ((Get-Content '$state' -Raw).Trim() -eq '$Sha')) { break }; Start-Sleep 5 }; " +
           "Stop-ScheduledTask -TaskName 'Stardew Mod Master build watcher'; Start-Sleep 3; Start-ScheduledTask -TaskName 'Stardew Mod Master build watcher'"
    Start-Process powershell.exe -WindowStyle Hidden -ArgumentList "-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", $cmd
    Write-Host "The watcher itself changed; it restarts with the new version after this build."
  } catch { }
}
