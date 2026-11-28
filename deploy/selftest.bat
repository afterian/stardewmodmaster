@echo off
rem In-game play-tester: builds Mod Master, starts Stardew with it in a separate Mods folder,
rem loads your latest save WITHOUT saving, runs every scenario, closes the game and shows the report.
rem   selftest.bat                    Mod Master on its own
rem   selftest.bat -Pack              plus every other mod of the pack, checking they all load and run together
rem   selftest.bat -Only pack,online  only some scenarios
rem   selftest.bat -Slow              slowly, with screenshots (opens the folder at the end)
rem   selftest.bat -Watcher on        also play-test every build the PC watcher makes (off: -Watcher off)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0pc\selftest.ps1" %*
pause
