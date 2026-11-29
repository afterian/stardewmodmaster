@echo off
rem Stardew Mod Master - setup for a Windows PC player. Double-click this file.
rem It downloads the newest setup script (deploy/windows/install.ps1) and runs it: installs SMAPI if needed,
rem the mod pack, and an auto-updater that runs each time Stardew starts from Steam.
title Stardew Mod Master setup
powershell -NoProfile -ExecutionPolicy Bypass -Command "$ErrorActionPreference='Stop'; $ProgressPreference='SilentlyContinue'; [Net.ServicePointManager]::SecurityProtocol=[Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12; $f=Join-Path $env:TEMP 'stardew-modmaster-install.ps1'; try { Invoke-WebRequest -UseBasicParsing -Headers @{'User-Agent'='StardewModMaster-player'; Accept='application/vnd.github.raw'} 'https://api.github.com/repos/afterian/stardewmodmaster/contents/deploy/windows/install.ps1?ref=main' -OutFile $f } catch { Write-Host ('  PROBLEM: could not download the setup (' + $_.Exception.Message + '). Check the internet connection and try again.') -ForegroundColor Red; exit 1 }; & $f"
echo.
pause
