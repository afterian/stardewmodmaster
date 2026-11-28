@echo off
rem In-game self-test: builds Mod Master, starts Stardew with it in a separate Mods folder,
rem checks it at the title screen (no save is loaded or saved), closes the game and shows the report.
rem   selftest.bat               Mod Master on its own
rem   selftest.bat -Pack         plus every other mod of the pack, checking they all load together
rem   selftest.bat -Watcher on   also self-test every build the PC watcher makes (off: -Watcher off)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0pc\selftest.ps1" %*
pause
