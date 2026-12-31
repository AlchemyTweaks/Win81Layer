@echo off
rem Installs Alchemy Shell for the user who runs it, or updates it.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0setup\setup.ps1" -Do install
