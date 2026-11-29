# Tests for the Windows player setup (deploy/windows), run by GitHub Actions on Windows with
# Windows PowerShell 5.1, the same PowerShell a player's PC has. Uses the real test-latest release.
# Run by hand: powershell -NoProfile -ExecutionPolicy Bypass -File tests\windows\test-player.ps1
$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"
$Root = Split-Path (Split-Path $PSScriptRoot)
$Src = Join-Path $Root "deploy\windows"
$failed = 0
function Check([bool]$Cond, [string]$What) {
  if ($Cond) { Write-Host "ok   $What" -ForegroundColor Green } else { Write-Host "FAIL $What" -ForegroundColor Red; $script:failed++ }
}
$work = Join-Path ([IO.Path]::GetTempPath()) ("smm-test-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory $work | Out-Null

# ---------------------------------------------------------------- scripts parse, ASCII only
foreach ($f in Get-ChildItem (Join-Path $Root "deploy") -Recurse -Filter *.ps1) {
  $errors = $null
  [System.Management.Automation.Language.Parser]::ParseFile($f.FullName, [ref]$null, [ref]$errors) | Out-Null
  Check (-not $errors) "$($f.Name) parses $(if ($errors) { ': ' + ($errors -join '; ') })"
}
foreach ($f in Get-ChildItem $Src -File) {
  $bytes = [IO.File]::ReadAllBytes($f.FullName)
  Check (-not ($bytes | Where-Object { $_ -gt 127 })) "$($f.Name) is ASCII only"
}
$bat = [IO.File]::ReadAllText((Join-Path $Src "Install-Stardew-ModMaster.bat"))
Check ($bat.Contains("`r`n") -and -not ($bat -replace "`r`n", "").Contains("`n")) "Install-Stardew-ModMaster.bat has Windows line endings"
Check ($bat.Contains("contents/deploy/windows/install.ps1?ref=main")) "Install-Stardew-ModMaster.bat downloads install.ps1"

# ---------------------------------------------------------------- Steam Launch Options (localconfig.vdf)
$vdf = Join-Path $work "localconfig.vdf"
$u = [char]0xEB  # a non-ASCII letter, as in a user name
$original = "`"UserLocalConfigStore`"`n{`n`t`"Software`"`n`t{`n`t`t`"Valve`"`n`t`t{`n`t`t`t`"Steam`"`n`t`t`t{`n`t`t`t`t`"apps`"`n`t`t`t`t{`n" +
  "`t`t`t`t`t`"105600`"`n`t`t`t`t`t{`n`t`t`t`t`t`t`"LaunchOptions`"`t`t`"-windowed \`"x\`" C:\\Games`"`n`t`t`t`t`t}`n" +
  "`t`t`t`t}`n`t`t`t}`n`t`t}`n`t}`n`t`"friends`"`n`t{`n`t`t`"name`"`t`t`"Zo$u`"`n`t}`n}`n"
[IO.File]::WriteAllBytes($vdf, [Text.Encoding]::UTF8.GetBytes($original))
$opts = "`"C:\Users\Zo$u\AppData\Local\StardewModMaster-player\launch.bat`" %command%"
& (Join-Path $Src "set-launch-options.ps1") -Options $opts -File $vdf
Check ($LASTEXITCODE -eq 0) "set-launch-options succeeds"
& (Join-Path $Src "set-launch-options.ps1") -Options $opts -File $vdf
Check ($LASTEXITCODE -eq 0) "set-launch-options succeeds a second time"
$after = [Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($vdf))
$expected = "`"LaunchOptions`"`t`t`"\`"C:\\Users\\Zo$u\\AppData\\Local\\StardewModMaster-player\\launch.bat\`" %command%`""
Check ($after.Contains($expected)) "Stardew's Launch Options are written, escaped like Steam does"
Check (([regex]::Matches($after, "413150")).Count -eq 1) "Stardew's entry is added once"
Check ($after.Contains("`"-windowed \`"x\`" C:\\Games`"")) "another game's Launch Options are kept as they were"
Check ($after.Contains("`"name`"`t`t`"Zo$u`"")) "the rest of the file is kept byte for byte"
Check (Test-Path "$vdf.stardew-modmaster.bak") "a backup is kept"

# ---------------------------------------------------------------- installer + launcher with a stand-in game
$game = Join-Path $work "Stardew Valley"
New-Item -ItemType Directory -Force (Join-Path $game "Mods\StardewModMaster") | Out-Null
Set-Content (Join-Path $game "Stardew Valley.dll") ""
Set-Content (Join-Path $game "Mods\StardewModMaster\config.json") '{ "Mine": 1 }'
$env:LOCALAPPDATA = Join-Path $work "AppData"
$app = Join-Path $env:LOCALAPPDATA "StardewModMaster-player"

& (Join-Path $Src "install.ps1") -GamePath $game -From $Src -NoSmapi -NoSteam
Check ($LASTEXITCODE -eq 0 -or $null -eq $LASTEXITCODE) "installer finishes"
foreach ($f in "launch.ps1", "launch.bat", "set-launch-options.ps1", "config.json") { Check (Test-Path (Join-Path $app $f)) "installer wrote $f" }
$cfg = Get-Content (Join-Path $app "config.json") -Raw | ConvertFrom-Json
Check ($cfg.GamePath -eq $game -and $cfg.Repo -eq "afterian/stardewmodmaster" -and $cfg.AutoUpdate -eq $true) "config.json has the game folder and repo"

$assets = @((Invoke-RestMethod -UseBasicParsing -Headers @{ "User-Agent" = "smm-tests" } "https://api.github.com/repos/afterian/stardewmodmaster/releases/tags/test-latest").assets |
  Where-Object { $_.name -match '-test\.(zip|mod)$' })
Check ($assets.Count -gt 0) "the release has mods ($($assets.Count))"
foreach ($a in $assets) {
  $name = $a.name -replace '-test\.(zip|mod)$', ''
  Check (Test-Path (Join-Path $game "Mods\$name\manifest.json")) "installed $name"
}
Check ((Get-Content (Join-Path $game "Mods\StardewModMaster\config.json") -Raw).Contains('"Mine": 1')) "a mod's config.json is kept"
Check (-not (Get-ChildItem (Join-Path $game "Mods") -Filter "*.new")) "no half-installed folders left"

# Second start: nothing to download. Then a start through Steam's %command%, with a stand-in SMAPI.
Copy-Item "$env:windir\System32\whoami.exe" (Join-Path $game "StardewModdingAPI.exe")
$env:SMM_LAUNCHER_RELAUNCHED = "1"   # test this copy, not the one on main
$launch = Start-Process -FilePath "cmd.exe" -ArgumentList "/c `"`"$(Join-Path $app 'launch.bat')`" `"$(Join-Path $game 'Stardew Valley.exe')`"`"" -Wait -PassThru -NoNewWindow
Check ($launch.ExitCode -eq 0) "launch.bat with Steam's %command% exits cleanly (exit code $($launch.ExitCode))"
$log = Get-Content (Join-Path $app "update.log") -Raw
Check ($log.Contains("StardewModMaster up to date")) "second start: mods already up to date"
Check ($log.Contains("starting the game through SMAPI")) "the game starts through SMAPI"
Write-Host ""
Write-Host "update.log:"; Write-Host $log

# AutoUpdate off: the launcher leaves the mods alone.
$cfg.AutoUpdate = $false
$cfg | ConvertTo-Json | Set-Content (Join-Path $app "config.json")
& (Join-Path $app "launch.ps1") -UpdateOnly
Check ((Get-Content (Join-Path $app "update.log") -Raw).Contains("auto-update is off")) "AutoUpdate false stops updates"

Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
Write-Host ""
if ($failed) { Write-Host "$failed check(s) failed" -ForegroundColor Red; exit 1 }
Write-Host "All Windows player checks passed" -ForegroundColor Green
exit 0
