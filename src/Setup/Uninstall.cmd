@echo off
rem Takes Alchemy Shell away and puts Windows back as it was.
rem Where this file is, before the folder is changed: after that, a quoted relative path ("New folder\Uninstall.cmd") would count from Windows' folder.
setlocal
set "here=%~dp0"
cd /d "%windir%"
rem By its full name: not every PC still has it in its PATH.
"%windir%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "%here%setup\setup.ps1" -Do uninstall
rem setup.ps1 ends with 0 or with 2 to 8, after its own last words. Any other number: it could not even begin, and that stays to be read.
set r=%errorlevel%
if not %r%==0 if %r% lss 2 pause
if %r% gtr 8 pause
exit /b %r%
