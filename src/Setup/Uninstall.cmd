@echo off
rem Takes Alchemy Shell away and puts Windows back as it was.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0setup\setup.ps1" -Do uninstall
