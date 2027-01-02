# Alchemy Launcher: install, update, uninstall. Windows PowerShell 5.1, pure ASCII.
#
#   setup.ps1 -Do install     puts the right build for this PC in its place, notes what Windows had before, starts the shell,
#                             and goes back by itself when the shell does not come up well, or when a step before that fails
#   setup.ps1 -Do uninstall   everything the shell changed goes back, then its files go
#   setup.ps1 -Do check       changes nothing: what this PC is, what is installed, what differs from before
#
# -Quiet asks nothing. -RemoveSettings also deletes the user's settings of the shell (uninstall only).
# -DefenderExclusion is the yes to the question about Microsoft Defender (install only): without it and with -Quiet, Defender is left alone.
# It ends with 0: done. 2: nothing was changed. 3: a program of the shell could not be stopped or moved, the version before runs on.
# 4: the new one did not come up, and what was there before is back. 5: no administrator rights. 6: not everything could be put back.
# 7: no version runs, Windows' own bar is back. 8: something nobody thought of. Never with 1, which is PowerShell's own (Install.cmd waits then).
# -For and -Sign are between its two windows: for which user the work is done, and the file that takes the number it ends with.
param([ValidateSet('install','uninstall','check')][string]$Do='check',[switch]$Quiet,[switch]$RemoveSettings,[switch]$DefenderExclusion,[string]$For='',[string]$Log='',[string]$Sign='')

$ErrorActionPreference='Stop'
# (not in the folder it was started from: that may be the launcher's own, and a folder somebody stands in cannot be renamed)
if($Log){ $Log=[IO.Path]::GetFullPath($Log) }
Set-Location -LiteralPath ([Environment]::SystemDirectory); [Environment]::CurrentDirectory=[Environment]::SystemDirectory
$me=[Security.Principal.WindowsIdentity]::GetCurrent()
$isAdmin=(New-Object Security.Principal.WindowsPrincipal $me).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

$homeDir=Join-Path $env:USERPROFILE 'Win81Layer'
$data=Join-Path $env:LOCALAPPDATA 'Win81Layer'
$before=Join-Path $homeDir 'before.json'
$keptSetup=Join-Path $homeDir 'setup'
$web=Join-Path $env:windir 'Web\Alchemy'   # the desktop pictures that come with the shell, beside those of Windows
$tasks='Win81Layer Logon','Win81Layer Boot','Win81Layer Warm'
$listed='HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\AlchemyShell'
$said=New-Object Collections.Generic.List[string]
function Say($t){ Write-Host $t; $said.Add($t) }
# What was typed before the words that are asked or said now were there is no answer to them: Enter pressed twice at a question, or while it works,
# would close the window before anybody could read how it went.
function Clear-Keys { try { while([Console]::KeyAvailable){ $null=[Console]::ReadKey($true) } } catch { } }
# The last words are said. ($Sign: many close the window with its X now, and then it ends as if it had been cut off. The window before this one
# finds the number in that file and knows better; after Enter the file is not needed.)
function Done($code){
  try { [Console]::TreatControlCAsInput=$false } catch { }
  if($Log){ try { [IO.File]::WriteAllLines($Log,$said) } catch { } }
  if($Sign){ try { [IO.File]::WriteAllText($Sign,"$code") } catch { } }
  if($script:one){ try { $script:one.ReleaseMutex() } catch { } }
  if(-not $Quiet){ Clear-Keys; Write-Host ''; Write-Host 'Press Enter to close.'; [void][Console]::ReadLine() }
  if($Sign){ try { [IO.File]::Delete($Sign) } catch { } }
  exit $code }
# Y or N, also with the Greek keyboard on (the same two keys, and "nai", which is yes). Whatever else is typed is asked again: a slip, or Enter alone, must
# not take anybody's settings away. $else: what counts when no answer comes at all, and with -enter for Enter alone.
function Ask($t,[bool]$else=$false,[switch]$enter){
  if($Quiet){ return $true }
  Write-Host ''
  foreach($try in 1..5){
    Clear-Keys; Write-Host "$t (Y/N) " -NoNewline; $a=[Console]::ReadLine(); if($null -eq $a){ break }
    $a=$a.Trim(); if(-not $a -and $enter){ break }
    if(@('y','yes','nai',[string][char]0x3C5,(-join [char[]](0x3BD,0x3B1,0x3B9))) -contains $a){ return $true }
    if(@('n','no',[string][char]0x3BD) -contains $a){ return $false }
    Write-Host 'Please type Y or N and press Enter. If that does not help: Windows key + Space gives another keyboard.' }
  return $else }
function Why($e){ $x=$e.Exception; while($x.InnerException){ $x=$x.InnerException }; return $x.Message.Trim() }
# What nobody thought of. The window must not close without a word, and the PC must not stay without a bar: $away is true from the moment
# the shell is stopped (Stop-Shell) until one runs (Start-Shell) or Windows' own bar is back (Show-WindowsBar). $begun: it was stopped once.
$script:away=$false; $script:begun=$false; $script:one=$null
trap {
  Say "This was not expected: $(Why $_) (line $($_.InvocationInfo.ScriptLineNumber))"
  if($script:away){ try { Show-WindowsBar; Say "Windows' own bar and Start menu are back." } catch { Say "If there is no bar: press Ctrl+Shift+Esc, choose Run new task and type explorer." } }
  Say $(if($script:begun){ 'The rest was not done. Run it again.' } else { 'Nothing was changed.' })
  Done 8 }

if($For -and $For -ne $me.User.Value){ Say 'These administrator rights belong to another user. Sign in as an administrator, or make this user one for the installation: the shell is installed for the user who runs it.'; Done 5 }

# --- what this PC is ---------------------------------------------------------------------------------------------------------
$os=Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion'
$build=[int]$os.CurrentBuildNumber
$machine=(Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Environment').PROCESSOR_ARCHITECTURE
$kind=switch($machine){ 'AMD64' {'x64'} 'ARM64' {'arm64'} default {''} }
$live=Join-Path $homeDir "Launcher-$kind"
# what runs; an older version in the same folder has only the first of its names
function Exe([string]$folder=$live){ foreach($n in 'AlchemyLauncher.exe','Win81Layer.exe'){ $p=Join-Path $folder $n; if(Test-Path $p){ return $p } }; return $p }

# --- what Windows had before: only what the shell may change ------------------------------------------------------------------
$places=@(
 @{Key='HKCU:\Software\Microsoft\Windows\DWM';Names='ColorPrevalence','AccentColor','AccentColorInactive','ColorizationColor'},
 @{Key='HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Accent';Names='AccentColorMenu','StartColorMenu','AccentPalette'},
 @{Key='HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize';Names='ColorPrevalence','AppsUseLightTheme','SystemUsesLightTheme','EnableTransparency'},
 @{Key='HKCU:\Software\Microsoft\Windows\CurrentVersion\PushNotifications';Names=@('ToastEnabled')},
 @{Key='HKCU:\Software\Microsoft\Windows\CurrentVersion\Run';Names=@('Win81Layer')},
 @{Key='HKCU:\Control Panel\Desktop';Names='WallPaper','WallpaperStyle','TileWallpaper'},
 @{Key='HKCU:\Control Panel\Cursors';All=$true},
 @{Key='HKCU:\Control Panel\Cursors\Schemes';All=$true},
 @{Key='HKCU:\AppEvents\Schemes';Names=@('')},
 @{Key='HKCU:\AppEvents\Schemes\Apps';Deep=$true;Only='\.Current$'},
 @{Key='HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\CLSID';Deep=$true;Only='DefaultIcon$'},
 @{Key='HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Shell Icons';All=$true},
 @{Key='HKCU:\Software\Classes\Applications\Explorer.exe\Drives';Deep=$true;Only='DefaultIcon$'},
 @{Key='HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Shell Icons';All=$true},
 @{Key='HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Power';Names=@('HiberbootEnabled')})

function Read-Value($k,$n){
  $v=$k.GetValue($n,$null,'DoNotExpandEnvironmentNames'); if($null -eq $v){ return $null }
  $t=[string]$k.GetValueKind($n)
  if($v -is [byte[]]){ $v=[Convert]::ToBase64String($v) } elseif($v -is [array]){ $v=$v -join "`n" }
  return "$t|$v" }
function Read-Places {
  $all=[ordered]@{}
  foreach($p in $places){
    $keys=@($p.Key); if($p.Deep -and (Test-Path -LiteralPath $p.Key)){ $keys=@(Get-ChildItem -LiteralPath $p.Key -Recurse -ErrorAction SilentlyContinue | Where-Object { $_.Name -match $p.Only } | ForEach-Object { $_.PSPath -replace '^.*?::HKEY_CURRENT_USER','HKCU:' -replace '^.*?::HKEY_LOCAL_MACHINE','HKLM:' }) }
    foreach($key in $keys){
      $k=Get-Item -LiteralPath $key -ErrorAction SilentlyContinue
      $names=if($p.Names){ $p.Names } elseif($k){ @($k.GetValueNames()) } else { @() }
      if($p.Deep){ $names=@('') }
      foreach($n in $names){ $all["$key|$n"]=$(if($k){ Read-Value $k $n } else { $null }) } } }
  return $all }
function Write-Back($id,$was){
  $key,$n=$id -split '\|',2
  if($null -eq $was){ if(Test-Path -LiteralPath $key){ $k=(Get-Item -LiteralPath $key); $w=$(if($key -like 'HKLM:*'){[Microsoft.Win32.Registry]::LocalMachine}else{[Microsoft.Win32.Registry]::CurrentUser}).OpenSubKey($key.Substring(6),$true); if($w){ $w.DeleteValue($n,$false); $w.Dispose() } }; return }
  $t,$v=$was -split '\|',2
  $value=switch($t){ 'DWord' {[int]$v} 'QWord' {[long]$v} 'Binary' {,[Convert]::FromBase64String($v)} 'MultiString' {,[string[]]($v -split "`n")} default {$v} }
  $w=$(if($key -like 'HKLM:*'){[Microsoft.Win32.Registry]::LocalMachine}else{[Microsoft.Win32.Registry]::CurrentUser}).CreateSubKey($key.Substring(6))
  $w.SetValue($n,$value,[Microsoft.Win32.RegistryValueKind]$t); $w.Dispose() }
function Compare-Before {
  $was=@{}; $j=(Get-Content -LiteralPath $before -Raw -Encoding UTF8 | ConvertFrom-Json).places; foreach($x in $j.PSObject.Properties){ $was[$x.Name]=$x.Value }
  $now=Read-Places; $ids=@($was.Keys)+@($now.Keys) | Sort-Object -Unique
  # the same file, only written another way (%SystemRoot% against C:\Windows)
  $same={ param($a,$b) $a -and $b -and [Environment]::ExpandEnvironmentVariables(($a -replace '^\w+\|','')) -eq [Environment]::ExpandEnvironmentVariables(($b -replace '^\w+\|','')) }
  # the shell never takes the picture of plain folders away while programs run (they would lose it), it names Windows' own there
  $folder={ param($id,$a,$b) -not $a -and $id -match 'Explorer\\Shell Icons\|[34]$' -and $b -match 'imageres\.dll,-[34]$' }
  foreach($id in $ids){ if([string]$was[$id] -cne [string]$now[$id]){ [pscustomobject]@{Id=$id;Was=$was[$id];Now=$now[$id]
    Ours=([string]$now[$id] -match '\\Win81Layer\\(?!pictures-own\\|seasonal-backup\\)') -or $id -like '*|HiberbootEnabled' -or $id -like '*CurrentVersion\Run|Win81Layer' -or $id -like '*Cursors\Schemes|Windows 8.1 cursors' -or $id -like '*Cursors\Schemes|Alchemy pointers' -or (& $same $was[$id] $now[$id]) -or (& $folder $id $was[$id] $now[$id])} } } }

# --- Microsoft Defender: its own interface, only the folder of the shell, only after a yes, and only called done when its own list shows it ---
# (it may not answer at all: nobody waits longer than 20 seconds for it)
$defender='root/Microsoft/Windows/Defender'
function Test-Defender {
  if([string](Get-Service WinDefend -ErrorAction SilentlyContinue).Status -ne 'Running'){ return $false }
  try { $s=Get-CimInstance -Namespace $defender -ClassName MSFT_MpComputerStatus -OperationTimeoutSec 20 -ErrorAction Stop; return ($s.AMRunningMode -eq 'Normal' -and $s.RealTimeProtectionEnabled -eq $true) } catch { return $false } }
# its list; nothing at all when it does not show it
function Get-LeftOut {
  try { $l=@((Get-CimInstance -Namespace $defender -ClassName MSFT_MpPreference -OperationTimeoutSec 20 -ErrorAction Stop).ExclusionPath | Where-Object { $_ }) } catch { return $null }
  if(@($l | Where-Object { $_ -like 'N/A:*' }).Count){ return $null }; return ,$l }
function Test-LeftOut($l){ return [bool]@($l | Where-Object { "$live\".StartsWith($_.TrimEnd('\')+'\','OrdinalIgnoreCase') }).Count }
function Set-LeftOut([ValidateSet('Add','Remove')][string]$how){
  try { $null=Invoke-CimMethod -Namespace $defender -ClassName MSFT_MpPreference -MethodName $how -Arguments @{ExclusionPath=[string[]]@($live)} -OperationTimeoutSec 20 -ErrorAction Stop } catch { Write-Host "  Defender says: $($_.Exception.Message.Trim())" }
  for($i=0;$i -lt 6;$i++){ if($i){ Start-Sleep -Milliseconds 300 }; $l=Get-LeftOut; if($null -eq $l){ break }; if(($l -contains $live) -eq ($how -eq 'Add')){ return $true } }
  return $false }
# a word of ours beside what Windows had before
# (what PowerShell says of a broken one has all of its text in it: only the reason is passed on)
function Read-Note { if(Test-Path -LiteralPath $before){
  try { return (Get-Content -LiteralPath $before -Raw -Encoding UTF8 | ConvertFrom-Json) }
  catch { throw "$before cannot be read: $((Why $_) -replace '(?s)(\s*\(\d+\): |[\r\n]).*','')" } } }
function Write-Note([string]$name,$what){
  $j=Read-Note; if($null -eq $j){ return }; $j | Add-Member -NotePropertyName $name -NotePropertyValue $what -Force; Save-Note $j }
# (to the disk itself before it takes the other one's place. It is written a moment before the folders move: after a power cut there, a file that
# only Windows' memory had would be full of zeros, and then neither an update nor the uninstaller could do its work any more)
function Save-Note($j){
  $b=(New-Object Text.UTF8Encoding $false).GetBytes(($j | ConvertTo-Json -Depth 4)); $f=[IO.File]::Create("$before.part")
  try { $f.Write($b,0,$b.Length); $f.Flush($true) } finally { $f.Dispose() }
  for($i=0;;$i++){
    try { if(Test-Path -LiteralPath $before){ [IO.File]::Replace("$before.part",$before,[NullString]::Value) } else { [IO.File]::Move("$before.part",$before) }; return }
    catch { if($i -ge 9){ throw }; Start-Sleep -Milliseconds 200 } } }   # (a scanner has it open)
function Get-DefenderNote { return [string](Read-Note).defender }
function Set-DefenderNote([string]$what){ Write-Note 'defender' $what }
# Windows asks before a program gets administrator rights. The launcher is started with them, from a folder that every program of this
# user can write into; no permission on that folder helps, because the profile around it is the user's. So it is said, and no is the answer without one.
function Test-Asks { return ((Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System' -ErrorAction SilentlyContinue).EnableLUA -ne 0) }

# --- the shell's own programs, found by where they run from -------------------------------------------------------------------
function Ours { @(Get-CimInstance Win32_Process -Filter "Name='AlchemyLauncher.exe' OR Name='AlchemyGuard.exe' OR Name='Win81Layer.exe' OR Name='Win81Watch.exe' OR Name='Win81Boot.exe'" | Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith("$homeDir\",'OrdinalIgnoreCase') }) }
# Windows shows its notifications again, by the notes the launcher made. Only files that know this word are called with it: older ones would
# start a second shell. Before the first is stopped (then nobody is left who would do it) and once more when all are gone.
function Give-Back([string]$from){
  $exe=Join-Path $from 'AlchemyLauncher.exe'; $dll=Join-Path $from 'Win81Layer.dll'
  try {   # (it must never keep the launcher from being stopped)
    if(-not (Test-Path 'HKCU:\Software\Win81Layer\Notices\Was') -or -not (Test-Path -LiteralPath $exe) -or -not (Test-Path -LiteralPath $dll)){ return }
    $word=-join('--notices-back'.ToCharArray() | ForEach-Object { "$_`0" })
    if(-not [Text.Encoding]::GetEncoding(28591).GetString([IO.File]::ReadAllBytes($dll)).Contains($word)){ return }
    $p=Start-Process -FilePath $exe -ArgumentList '--notices-back' -PassThru -WorkingDirectory ([Environment]::SystemDirectory); $null=$p.Handle
    if(-not $p.WaitForExit(5000)){ Stop-Process -Id $p.Id -Force; $null=$p.WaitForExit(2000) } } catch { } }
function Stop-Shell([string]$from=$live) {
  # (no Ctrl+C in the middle. No question either from here on: the console gives Enter without its line feed then, and ReadLine waits for another)
  $script:away=$true; $script:begun=$true; try { [Console]::TreatControlCAsInput=$true } catch { }
  Give-Back $from
  # the small guard first, then the supervisor: each would start the shell again
  $rank={ if($_.Name -in 'Win81Watch.exe','AlchemyGuard.exe'){0} elseif($_.CommandLine -match '--supervisor'){1} else {2} }
  Get-ScheduledTask -TaskName 'Win81Layer Logon' -ErrorAction SilentlyContinue | Stop-ScheduledTask -ErrorAction SilentlyContinue
  for($i=0;$i -lt 5;$i++){ $l=Ours | Sort-Object $rank; if(-not $l){ break }; foreach($p in $l){ Stop-Process -Id $p.ProcessId -Force -ErrorAction SilentlyContinue }; Start-Sleep -Milliseconds 400 }
  Give-Back $from
  return -not (Ours) }
# (never with the shell's own folder as the current one: a program that stands in a folder keeps Windows from renaming it)
function Invoke-Shell([string[]]$with,[int]$ms=60000){
  try {
    $p=Start-Process -FilePath (Exe) -ArgumentList $with -PassThru -WorkingDirectory ([Environment]::SystemDirectory); $null=$p.Handle
    if(-not $p.WaitForExit($ms)){ Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue; return 258 }; return $p.ExitCode }
  catch { Say "  The launcher's own program did not run: $(Why $_)"; return 1 } }
# True: it runs, and well. It never throws.
function Start-Shell {
  $beat=Join-Path $data 'heartbeat.dat'; $t=Get-Date
  try { Start-ScheduledTask -TaskName 'Win81Layer Logon' }
  catch {
    Say "  Its task did not start: $(Why $_)"
    try { Start-Process -FilePath (Exe) -ArgumentList '--supervisor' -WorkingDirectory ([Environment]::SystemDirectory) } catch { Say "  Nor did the program itself: $(Why $_)"; return $false } }
  # well: the shell is there, says so again and again, and is the same process for a while
  $id=0; $since=$null
  while(((Get-Date)-$t).TotalSeconds -lt 90){
    Start-Sleep -Milliseconds 500
    try {
      $s=Ours | Where-Object { $_.CommandLine -match '--managed' } | Select-Object -First 1
      if(-not $s){ $id=0; $since=$null; continue }
      if($s.ProcessId -ne $id){ $id=$s.ProcessId; $since=Get-Date; continue }
      if(((Get-Date)-$since).TotalSeconds -ge 12 -and (Test-Path $beat) -and ((Get-Date)-(Get-Item $beat).LastWriteTime).TotalSeconds -lt 10){ $script:away=$false; return $true } }
    catch { } }   # (asked in the moment it changed: the next look tells)
  return $false }
# (-here: only one that starts a program out of this user's folder. Another user of this PC may have the shell, and the names are the same)
function Remove-Tasks([switch]$here){ foreach($t in $tasks){ try { $x=Get-ScheduledTask -TaskName $t -ErrorAction SilentlyContinue
  if($x -and (-not $here -or @($x.Actions | Where-Object { "$($_.Execute)".Trim('"').StartsWith("$homeDir\",'OrdinalIgnoreCase') }).Count)){ Unregister-ScheduledTask -TaskName $t -Confirm:$false } } catch { $script:good=$false; Say "  NOT taken away: the task ${t}: $(Why $_)" } } }
# Windows' own desktop and bar start clean. Windows brings Explorer back by itself, with the right rights; where it is told not to, we do.
# Its Start menu and its search may still sleep, as a shell that was ended left them: they start anew too, when they are needed.
function Show-WindowsBar {
  $s=(Get-Process -Id $PID).SessionId; $gone=@()
  foreach($p in @(Get-Process StartMenuExperienceHost,SearchHost,SearchApp,explorer -ErrorAction SilentlyContinue | Where-Object { $_.SessionId -eq $s })){ $gone+=$p.Id; Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
  for($i=0;$i -lt 30;$i++){ Start-Sleep -Milliseconds 500; if(@(Get-Process explorer -ErrorAction SilentlyContinue | Where-Object { $_.SessionId -eq $s -and $gone -notcontains $_.Id }).Count){ break } }
  if($i -eq 30){ Start-Process explorer.exe }
  $script:away=$false }

# --- whole folders: the live one, and beside it .new (unpacked), .prev (the version before) and .bad (one that did not come up) ---
# True: it is gone. (Some tries: a scanner may hold a file for a moment)
function Remove-Folder([string]$p){
  for($i=0;$i -lt 5 -and (Test-Path -LiteralPath $p);$i++){ if($i){ Start-Sleep -Milliseconds 600 }; try { Remove-Item -LiteralPath $p -Recurse -Force } catch { } }
  return -not (Test-Path -LiteralPath $p) }
function Get-Beside([string]$what){ @(Get-ChildItem -LiteralPath $homeDir -Directory -ErrorAction SilentlyContinue | Where-Object { $_.Name -match "^Launcher-$kind\.($what)\d?$" } | ForEach-Object { $_.FullName }) }
# a free name beside the live folder. What has it is left from an earlier run and goes; when something holds it, the next name does as well
function Get-Aside([string]$what){
  foreach($n in @('')+(2..9)){ if(Remove-Folder "$live.$what$n"){ return "$live.$what$n" } }
  throw "$live.$what and the names after it are all in use." }
# Windows does not rename a folder while a program has a file in it open (error 5) or stands in it (error 32). A scanner and a program that
# is just ending let go after a moment, so it is tried for some seconds. Who stands in it does not let go: a console, or a program that was
# opened from a launcher that stood there itself. That mostly does not keep what is in the folder: so this moves, and the folder stays, empty.
function Move-Folder([string]$from,[string]$to,[int]$seconds=20){
  $code=0; $gone=0
  for($t=Get-Date;;Start-Sleep -Milliseconds $(if($gone -lt 2){400}else{3000})){   # (moving all of it and back again is not done all the time)
    $gone=((Get-Date)-$t).TotalSeconds
    try { if((Test-Path -LiteralPath $to) -or ($gone -ge 2 -and $code -in 5,32)){ Move-Inside $from $to } else { [IO.Directory]::Move($from,$to) }; return }
    catch { $e=$_.Exception; while($e.InnerException){ $e=$e.InnerException }; $code=$e.HResult -band 0xFFFF }
    if($gone -ge $seconds){ break } }
  throw "$from could not be moved. $($e.Message.Trim()) $(Get-InWay $from $code)" }
# all of it or nothing
function Move-Inside([string]$from,[string]$to){
  $null=New-Item -ItemType Directory -Force $to; $moved=@()
  try { foreach($x in @(Get-ChildItem -LiteralPath $from -Force)){ [IO.Directory]::Move($x.FullName,(Join-Path $to $x.Name)); $moved+=$x.Name } }
  catch {
    $no=$_; foreach($n in $moved){ for($i=0;$i -lt 10;$i++){ try { [IO.Directory]::Move((Join-Path $to $n),(Join-Path $from $n)); break } catch { Start-Sleep -Milliseconds 300 } } }
    try { [IO.Directory]::Delete($to) } catch { }
    throw $no }
  try { [IO.Directory]::Delete($from) } catch { } }
# Who has a file open is what Windows' own Restart Manager knows. It does not know who only stands in a folder.
function Get-InWay([string]$folder,[int]$code){
  if($code -ne 5 -and $code -ne 32){ return '' }
  $who=@()
  try {
    # (made in Windows' own folder for that: in a user's folder with letters that the code page of this Windows has not, the compiler fails)
    if(-not ('Alchemy.InUse' -as [type])){ $tmp=$env:TMP; $env:TMP=Join-Path $env:windir 'Temp'; try { Add-Type -TypeDefinition @'
using System; using System.Collections.Generic; using System.Runtime.InteropServices; using System.Text;
namespace Alchemy { public static class InUse {
  [StructLayout(LayoutKind.Sequential)] struct One { public int Id; public System.Runtime.InteropServices.ComTypes.FILETIME Since; }
  [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)] struct Info {
    public One Process; [MarshalAs(UnmanagedType.ByValTStr, SizeConst=256)] public string Name; [MarshalAs(UnmanagedType.ByValTStr, SizeConst=64)] public string Service;
    public int Kind; public uint Status; public uint Session; [MarshalAs(UnmanagedType.Bool)] public bool Restartable; }
  [DllImport("rstrtmgr.dll", CharSet=CharSet.Unicode)] static extern int RmStartSession(out uint session, int flags, StringBuilder key);
  [DllImport("rstrtmgr.dll", CharSet=CharSet.Unicode)] static extern int RmRegisterResources(uint session, uint files, string[] names, uint programs, IntPtr a, uint services, IntPtr b);
  [DllImport("rstrtmgr.dll")] static extern int RmGetList(uint session, out uint needed, ref uint count, [In, Out] Info[] list, out uint reasons);
  [DllImport("rstrtmgr.dll")] static extern int RmEndSession(uint session);
  public static string[] By(string[] files) {
    List<string> found = new List<string>(); uint s;
    if (RmStartSession(out s, 0, new StringBuilder(33)) != 0) return found.ToArray();
    try {
      uint needed, count = 64, reasons; Info[] list = new Info[64];
      if (RmRegisterResources(s, (uint)files.Length, files, 0, IntPtr.Zero, 0, IntPtr.Zero) == 0 && RmGetList(s, out needed, ref count, list, out reasons) == 0)
        for (int i = 0; i < count; i++) found.Add(list[i].Name + " (" + list[i].Process.Id + ")"); }
    finally { RmEndSession(s); }
    return found.ToArray(); } } }
'@ } finally { $env:TMP=$tmp } }
    $who=@([Alchemy.InUse]::By([string[]]@(Get-ChildItem -LiteralPath $folder -Recurse -File -Force | ForEach-Object { $_.FullName }))) }
  catch { }
  if($who.Count){ return "It is in use by $($who -join ', '). Close that, or wait until it is done." }
  return 'Something in it is in use, and by what could not be found out: an antivirus at work, or a PowerShell, Terminal or Command Prompt window that stands there. Close those, or sign out and in again.' }

# --- an update, and the way back from every step of it: $aside is where the version before stands, $placed: another stands in the live folder ---
$script:aside=''; $script:placed=$false; $script:ran=$false
# Where a version still stands aside because an earlier run ended in the middle or could not go back: as noted, or as older ones of these left it
function Get-Waiting {
  $p=[string](Read-Note).aside; if(-not $p -and -not (Test-Path (Exe))){ $p="$live.prev" }
  if($p -and (Test-Path (Exe $p))){ return $p }; return '' }
function Restore-Before {
  if($script:placed){ Move-Folder $live (Get-Aside 'bad'); $script:placed=$false }
  if($script:aside){ Move-Folder $script:aside $live; $script:aside=''; try { Write-Note 'aside' $null } catch { } } }
# True: the version before runs again. Otherwise Windows' own bar is there. Either way it says so.
function Undo-Install {
  try { $null=Stop-Shell } catch { }
  try { Restore-Before }
  catch {
    Say "The version before could not be put back: $(Why $_)"
    # (what stands there now did not come up: it is not started at the next sign-in either)
    Remove-Tasks; Show-WindowsBar
    Say "Windows' own bar and Start menu are back, and the launcher does not start with Windows for now."
    Say 'Restart the PC and run Install.cmd again: the version before is kept until then.'; return $false }
  $null=Invoke-Shell @('--ensure-logon-task')
  if(Start-Shell){ Say 'The version before is back and runs.'; return $true }
  try { $null=Stop-Shell } catch { }
  Show-WindowsBar
  Say "The version before is back in its place, but it did not come up now. Windows' own bar and Start menu are there; the launcher is tried again at the next sign-in."
  return $false }

# --- the rights it needs: a task that starts at sign-in, and one value of Windows' own start -------------------------------
# The work is done in a window of its own, also where the rights are there already: when that one is closed in the middle, this one looks after the PC.
if($Do -ne 'check' -and $For -and -not $isAdmin){ Say 'Nothing was changed: Windows gave no administrator rights. Sign in as an administrator and run it again.'; Done 5 }
if($Do -ne 'check' -and -not $For -and -not ($isAdmin -and $Quiet)){
  $last=[IO.Path]::Combine([IO.Path]::GetTempPath(),"alchemy-setup-$([guid]::NewGuid().ToString('N')).txt")
  $a='-NoProfile -ExecutionPolicy Bypass -File "{0}" -Do {1} -For {2} -Sign "{3}"' -f $PSCommandPath,$Do,$me.User.Value,$last
  if($Quiet){ $a+=' -Quiet' }; if($RemoveSettings){ $a+=' -RemoveSettings' }; if($DefenderExclusion){ $a+=' -DefenderExclusion' }; if($Log){ $a+=' -Log "{0}"' -f $Log }
  $ran=[bool](Ours); Write-Host 'It goes on in a window of its own. Please leave both open until that one says how it went.'
  try { $p=Start-Process powershell.exe -ArgumentList $a -Verb RunAs -PassThru } catch { Say 'Nothing was changed: administrator rights were not given.'; Done 5 }
  # (for that window alone: -Wait would wait for all it has started as well, and that can be the launcher itself, or Explorer)
  $code=$null; try { while(-not $p.WaitForExit(500)){ }; $code=$p.ExitCode } catch { }
  try { $n=[IO.File]::ReadAllText($last); if($n -match '^[0-8]$'){ $code=[int]$n }; [IO.File]::Delete($last) } catch { }   # (closed with its X, but after its last words)
  if($null -eq $code -or $code -eq 0 -or ($code -ge 2 -and $code -le 8)){ exit $code }   # (it has said it all in its own window)
  Say "The other window was closed before it was done, or could not begin (it ended with $code)."
  if($ran){
    for($i=0;$i -lt 20 -and -not (Ours);$i++){ Start-Sleep -Seconds 1 }
    if(Ours){ Say 'The launcher runs.' } else { Show-WindowsBar; Say "The launcher does not run now. Windows' own bar and Start menu are back." } }
  Say 'Run it again, and leave that window open until it says how it went.'; Done 8 }
# One at a time: two of them (Install.cmd double-clicked twice) would clear away each other's folders while they work.
if($Do -ne 'check'){
  $turn=New-Object Threading.Mutex($false,'Local\AlchemyLauncherSetup')
  try { if($turn.WaitOne(0)){ $script:one=$turn } } catch [Threading.AbandonedMutexException] { $script:one=$turn }   # (that one was closed in the middle)
  if(-not $script:one){ Say 'Another window of this is at work already. Nothing was changed by this one.'; Done 2 } }

# ==============================================================================================================================
if($Do -eq 'check'){
  Say ("Windows {0}, build {1}.{2}, processor {3}" -f $os.DisplayVersion,$build,$os.UBR,$machine)
  Say ("Installed here: {0}" -f $(if(Test-Path (Exe)){ (Get-Item (Exe)).VersionInfo.ProductVersion } else { 'no' }))
  $r=@(Ours); Say ("Running: {0}" -f $(if($r){ ($r | ForEach-Object { $_.Name + ' ' + $_.ProcessId }) -join ', ' } else { 'no' }))
  foreach($t in $tasks){ $x=Get-ScheduledTask -TaskName $t -ErrorAction SilentlyContinue; Say ("Task {0}: {1}" -f $t,$(if($x){ $x.State } else { 'none' })) }
  if(Test-Path $before){ $d=@(Compare-Before); Say "Different from before the installation: $($d.Count)"; $d | ForEach-Object { Say ("  {0}`n    was {1}`n    now {2}" -f $_.Id,$_.Was,$_.Now) } }
  Done 0 }

# ==============================================================================================================================
if($Do -eq 'install'){
  $zip=Join-Path (Split-Path $PSScriptRoot) "$kind.zip"
  if($build -lt 22000){ Say 'This shell is made for Windows 11. Nothing was changed.'; Done 2 }
  if(-not $kind -or -not (Test-Path -LiteralPath $zip)){ Say "There is no build for this processor ($machine) in this package. Nothing was changed."; Done 2 }
  $sum=Join-Path (Split-Path $PSScriptRoot) 'sums.txt'
  $want=(Get-Content -LiteralPath $sum | Where-Object { $_ -match "\s$kind\.zip$" }) -split '\s+' | Select-Object -First 1
  if((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $want){ Say "$kind.zip is not whole (its check number differs). Copy the package again. Nothing was changed."; Done 2 }
  $free=(New-Object IO.DriveInfo ($homeDir.Substring(0,1))).AvailableFreeSpace/1GB
  if($free -lt 1.5){ Say ('Only {0:0.0} GB are free; 1.5 GB are needed. Nothing was changed.' -f $free); Done 2 }
  $null=Read-Note   # (a note that is broken ends it here: nothing was asked yet, and the launcher runs on)
  $update=(Test-Path (Exe)) -or [bool](Get-Waiting)
  $look=Join-Path (Split-Path $PSScriptRoot) 'look'; $pictures=Join-Path (Split-Path $PSScriptRoot) 'pictures'
  Say ("Alchemy Launcher for this PC: Windows 11 {0} (build {1}), {2}." -f $os.DisplayVersion,$build,$kind)
  if(-not $Quiet){
    Write-Host ''
    Write-Host "What changes:"
    Write-Host "  - its files go to $live"
    Write-Host "  - three tasks start it with Windows"
    Write-Host "  - its bar and Start menu take the place of Windows' own while it runs"
    if(Test-Path -LiteralPath "$look\settings.json"){ Write-Host "  - your own look comes along: icons, sounds, pointers, and Fast Startup as it is on your other PC" }
    else { Write-Host "  - icons, sounds, pointers and colours of Windows stay as they are until you choose others" }
    Write-Host "What was there before is noted in $before, and Uninstall puts it back."
    if(-not (Ask $(if($update){ 'Update it now?' } else { 'Install it now?' }))){ Say 'Nothing was changed.'; Done 0 } }
  # Defender: asked once, never again after an answer, and not when the folder is left out already
  $leaveOut=$false; $refused=$false; $works=Test-Defender
  if($works){
    $noted=Get-DefenderNote; $l=Get-LeftOut
    if($null -eq $l){ if($DefenderExclusion){ Say 'Microsoft Defender does not show its list here, so it is left as it is.' } }
    elseif(Test-LeftOut $l){ }
    elseif($DefenderExclusion){ $leaveOut=$true }
    elseif(-not $Quiet -and -not $noted){
      Write-Host ''
      Write-Host 'One question about Microsoft Defender, the antivirus of this PC.'
      Write-Host "It can leave the launcher's own folder out of its checks:"
      Write-Host "  $live"
      Write-Host '  - what it is for: Defender then never takes the launcher for something harmful by mistake'
      Write-Host '  - the risk: a harmful file that something else puts into this folder would not be found'
      if(Test-Asks){
        Write-Host '  - and more than that on this PC: the launcher is started with administrator rights from this folder,'
        Write-Host '    so such a file could get them too, without the question Windows asks otherwise. Not sure? Then no.' }
      Write-Host "The launcher works without it too. You can change it at any time in the launcher's PC settings"
      Write-Host '(Privacy & security, Defender) or in Windows Security, and Uninstall takes it back.'
      $leaveOut=Ask 'Leave this folder out of the checks? Enter alone means no.' -enter
      $refused=-not $leaveOut } }
  else { Say "Microsoft Defender is not the antivirus that works here. If yours complains about the launcher, allow this folder in it by hand: $live" }
  New-Item -ItemType Directory -Force $homeDir | Out-Null
  $made=$false
  if(-not (Test-Path $before)){ Save-Note ([ordered]@{ made=(Get-Date).ToString('o'); windows="$build.$($os.UBR)"; places=Read-Places }); $made=$true; Say 'Noted what Windows has now.' }
  if($refused){ Set-DefenderNote 'no' }
  # beside the old one first: a copy that fails halfway leaves everything as it was
  $new=''
  try {
    foreach($x in Get-Beside 'new|bad'){ $null=Remove-Folder $x }   # (left from one that did not go well: it only takes room)
    $new=Get-Aside 'new'
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    Write-Host 'Unpacking. This takes about half a minute...'
    [IO.Compression.ZipFile]::ExtractToDirectory($zip,$new)
    Get-ChildItem -LiteralPath $new -Recurse -File | Unblock-File
    if(-not (Test-Path (Join-Path $new 'AlchemyLauncher.exe'))){ throw 'The package has no shell in it.' } }
  catch { Say "The files could not be unpacked: $(Why $_)"; Say 'Nothing was changed.'; if($new){ $null=Remove-Folder $new }
    if($made){ try { [IO.File]::Delete($before); [IO.Directory]::Delete($homeDir) } catch { } }   # (the next time notes anew what Windows has then)
    Done 2 }
  # From here on the launcher is away, until one runs. Every step can be taken back, and whatever goes wrong ends in Undo-Install.
  # (the note says where the version before stands: should this end in the middle, by a power cut or a closed window, the next run knows)
  Write-Host 'The launcher goes away for a moment now. Please leave this window open until it says how it went.'
  $no=''; $old=''
  try {
    $runs=[bool](Ours | Where-Object { $_.CommandLine -match '--managed' })   # (then the one in the live folder is good, whatever the note says)
    if(-not (Stop-Shell $new)){ throw 'The running shell could not be stopped.' }
    if(-not $runs){ $script:aside=Get-Waiting; if($script:aside){ $script:placed=Test-Path -LiteralPath $live; Restore-Before } }
    if($update){ foreach($keep in 'boot','golden'){ if(Test-Path -LiteralPath "$live\$keep"){ Copy-Item -LiteralPath "$live\$keep" -Destination "$new\$keep" -Recurse -Force } } }
    if(Test-Path -LiteralPath $live){ $old=Get-Aside 'prev'; Write-Note 'aside' $old; Move-Folder $live $old; $script:aside=$old }
    Move-Folder $new $live; $script:placed=$true }
  catch { $no=Why $_ }
  $tried=-not $no; $ok=$false
  if($no){ Say "The new files could not be put in their place: $no" }
  else {
    Say 'The files are in their place.'
    # (only now: while they were unpacked Defender has looked at every one of them. The note first: what is noted can be taken back)
    if($leaveOut){ try {
      Set-DefenderNote 'added'
      if(Set-LeftOut 'Add'){ Say "Microsoft Defender leaves this folder out of its checks, as you chose: $live" }
      else { $null=Set-LeftOut 'Remove'; Set-DefenderNote ''; Say "Microsoft Defender did not take it: its tamper protection or the rules of an organisation may not allow it. The launcher works without it." } }
      catch { Say "Microsoft Defender was not asked: $(Why $_)" } }
    # a look that came with the package, only where there is none yet
    try { if((Test-Path -LiteralPath "$look\settings.json") -and -not (Test-Path "$data\settings.json")){
      New-Item -ItemType Directory -Force $data | Out-Null; Get-ChildItem -LiteralPath $look -Force | Copy-Item -Destination $data -Recurse -Force; Say 'Your look came along.' } }
    catch { Say "Your look could not be copied: $(Why $_)" }
    try { New-Item -ItemType Directory -Force $keptSetup | Out-Null
      if($PSScriptRoot -ne $keptSetup){ Copy-Item -LiteralPath $PSCommandPath -Destination "$keptSetup\setup.ps1" -Force } }
    catch { Say "The uninstaller could not be copied, so keep this package for its Uninstall.cmd: $(Why $_)" }
    $ok=(Invoke-Shell @('--ensure-logon-task')) -eq 0
    if(-not $ok){ Say 'The task that starts the shell could not be made.' } else { Say 'Starting it...'; $script:ran=$true; $ok=Start-Shell } }
  if(-not $ok){
    if($update){
      if($tried){ Say 'The new version did not come up well.' }
      $back=Undo-Install; if(-not $tried){ $null=Remove-Folder $new }
      if($tried){ Say "What went wrong is in $data\log.txt" } elseif($back){ Say 'Nothing was changed. When that is put right, run Install.cmd again.' }
      Done $(if(-not $back){7}elseif($tried){4}else{3}) }
    Say "$(if($tried){ 'The shell did not come up well on this PC. ' })Putting everything back."; $Do='uninstall'; $script:gaveUp=$true }
  else {
    try { Write-Note 'aside' $null } catch { }
    foreach($x in Get-Beside 'new|prev|bad'){ if($x -ne $old){ $null=Remove-Folder $x } }
    try {
      New-Item $listed -Force | Out-Null
      $run='{0}\System32\WindowsPowerShell\v1.0\powershell.exe -NoProfile -ExecutionPolicy Bypass -File "{1}" -Do uninstall' -f $env:windir,"$keptSetup\setup.ps1"
      foreach($v in @('DisplayName','Alchemy Launcher'),@('DisplayVersion',(Get-Item (Exe)).VersionInfo.ProductVersion.Split('+')[0]),@('Publisher','AlchemyTweaks'),@('DisplayIcon',"$(Exe),0"),@('InstallLocation',$live),@('UninstallString',$run),@('QuietUninstallString',"$run -Quiet")){ Set-ItemProperty $listed $v[0] $v[1] }
      Set-ItemProperty $listed NoModify 1 -Type DWord; Set-ItemProperty $listed NoRepair 1 -Type DWord }
    catch { Say "The entry in Installed apps could not be made, so keep this package for its Uninstall.cmd: $(Why $_)" }
    if(Test-Path -LiteralPath "$pictures\pictures.json"){ try { New-Item -ItemType Directory -Force $web | Out-Null; Get-ChildItem -LiteralPath $pictures -File | Copy-Item -Destination $web -Force; Say 'The desktop pictures are in their place too. Yours stays until you choose another.' } catch { Say "The desktop pictures could not be copied: $($_.Exception.Message)" } }
    Say 'Alchemy Launcher runs. To take it away: Settings > Apps > Installed apps > Alchemy Launcher, or Uninstall.cmd.'; Done 0 } }

# ==============================================================================================================================
if($Do -eq 'uninstall'){
  $byHand=$false
  if(-not $gaveUp){
    if(-not (Test-Path (Exe)) -and -not (Test-Path $before)){ Remove-Tasks -here; Remove-Item $listed -Recurse -Force -ErrorAction SilentlyContinue; Say 'Alchemy Launcher is not installed for this user.'; Done 0 }
    if(-not (Ask "Take Alchemy Launcher away and put Windows back as it was? Your open windows stay open; the desktop is drawn again.")){ Say 'Nothing was changed.'; Done 0 }
    if(-not $Quiet -and -not $RemoveSettings){ $RemoveSettings=-not (Ask 'Keep your settings of the shell, for another time?' $true) }
    # no version is left that could put Windows back: an earlier run took the files, and noted what was not done
    try { if(-not $Quiet -and -not (Test-Path (Exe)) -and -not (Get-Waiting)){
      $no=@((Read-Note).notBack | Where-Object { $_ })
      if($no.Count){
        Write-Host ''; Write-Host 'What the shell itself could not put back the last time:'; $no | ForEach-Object { Write-Host "  $_" }
        $byHand=Ask 'Have you put that right by hand since?' } } }
    catch { } }   # (a note that cannot be read is said below)
  $good=$true; $ended=$false
  try { $ended=Stop-Shell } catch { Say "  $(Why $_)" }
  if(-not $ended){
    if(-not $gaveUp){
      Say 'The running shell could not be stopped. Nothing was changed.'
      if(Start-Shell){ Say 'It runs on.' } else { Show-WindowsBar; Say "It does not answer. Windows' own bar and Start menu are back; restart the PC and run this again." }
      Done 3 }
    $good=$false; Say '  NOT stopped: a program of the shell. Restart the PC after this.' }
  # (each part by itself: what fails is said, and the rest goes back all the same)
  # The shell's own part. The version in the live folder does it, also where a note of an earlier run says that the one before stands aside: that run may
  # have been cut off when the new one ran already, and only the newest knows all that was changed. The one aside does it when the first is not
  # there, or ends without a report: then it did nothing, or not all.
  $report=Join-Path $homeDir 'put-back.txt'; $code=$null; $lines=@(); $blocked=''
  try {
    foreach($which in 'live','aside'){
      if($which -eq 'aside'){ $script:aside=Get-Waiting; if(-not $script:aside){ break }; $script:placed=Test-Path -LiteralPath $live; Restore-Before }
      if(-not (Test-Path (Exe))){ continue }
      Remove-Item -LiteralPath $report -Force -ErrorAction SilentlyContinue
      $code=Invoke-Shell @('--put-all-back',"`"$report`"") 90000
      if(Test-Path -LiteralPath $report){ $lines=@(Get-Content -LiteralPath $report -Encoding UTF8 | ForEach-Object { "$_" }); break } } }
  catch { $good=$false; $blocked=Why $_ }
  # (a first installation whose program does not even run: it changed nothing, so its no to this says nothing either)
  if($gaveUp -and -not $script:ran -and -not $lines.Count){ $code=$null }
  $undone=$true
  try {
    $lines | ForEach-Object { Say "  $_" }
    if($code){ Say "  (the shell's own part ended with $code)" }
    # what it could not put back: its files go now, and when this runs again only the note knows of it
    # (not its word about its tasks: those are seen to right below, every time, and what stays of them is said there)
    $all=@($lines | Where-Object { $_ -like 'ERROR *' }); $no=@($all | Where-Object { $_ -notlike 'ERROR start with Windows:*' })
    if($blocked){ $no+="the shell's own part was not done: $blocked"; Say "  NOT done: the shell's own part. $blocked" }
    elseif(($code -and -not $all.Count) -or ($code -eq 0 -and -not $lines.Count -and -not $gaveUp)){   # (no report: a program that is broken, whatever it ends with)
      $no=@("the shell's own part, because its program does not work (it ended with $code)"); Say "  NOT done: $($no[0])."
      Say '  A whole version can do it: run Install.cmd once more, and then take the launcher away again.' }
    elseif($null -eq $code -and -not $byHand){
      $no=@((Read-Note).notBack | Where-Object { $_ })
      if($no.Count){ Say '  What the shell itself could not put back the last time:'; $no | ForEach-Object { Say "  $_" } } }
    $undone=[bool]$no.Count
    if($no.Count){ $good=$false; Write-Note 'notBack' ([string[]]$no) } else { Write-Note 'notBack' $null } }
  catch { $good=$false; Say "  NOT sure what the shell itself put back: $(Why $_)" }
  Remove-Tasks
  # whatever still points at the shell, and Fast Startup; anything else that differs may be the user's own choice since then
  try { if(Test-Path $before){
    foreach($d in @(Compare-Before)){
      if($d.Ours){ try { Write-Back $d.Id $d.Was; Say "  put back: $($d.Id)" } catch { $good=$false; Say "  NOT put back: $($d.Id): $($_.Exception.Message)" } }
      else { Say "  different from then, left as it is now: $($d.Id)" } } } }
  catch { $good=$false; Say "  NOT compared with what Windows had before: $(Why $_)" }
  # what Defender leaves out because of the installation. (What was added in the launcher's settings went back with the shell's own part.)
  try { if((Get-DefenderNote) -eq 'added'){
    $l=Get-LeftOut
    if($null -ne $l -and $l -notcontains $live){ Say '  Microsoft Defender checks the folder of the shell already' }
    elseif(Set-LeftOut 'Remove'){ Say '  Microsoft Defender checks the folder of the shell again' }
    else { $good=$false; Say "  NOT taken back: Microsoft Defender may still leave out $live. By hand: Windows Security, Virus & threat protection, Manage settings, Exclusions." } } }
  catch { $good=$false; Say "  NOT known whether Microsoft Defender still leaves out ${live}: $(Why $_)" }
  Show-WindowsBar
  foreach($x in @($live)+@(Get-Beside 'new|prev|bad')){
    if($blocked -and $x -eq $script:aside){ Say "  kept for the next time this is run, because it can do the rest: $x"; continue }
    if(Remove-Folder $x){ continue }
    if(Get-ChildItem -LiteralPath $x -Force -ErrorAction SilentlyContinue){ $good=$false; Say "  still there (in use): $x" } else { Say "  empty, and only still there because a program stands in it: $x" } }
  # what the screens show: Windows notes one name for all of them, or one for each
  $desk=Get-Item 'HKCU:\Control Panel\Desktop'; $shown=@($desk.GetValue('WallPaper'))
  foreach($n in @($desk.GetValueNames() | Where-Object { $_ -like 'TranscodedImageCache*' })){ $b=$desk.GetValue($n); if($b -is [byte[]] -and $b.Length -gt 26){ $shown+=([Text.Encoding]::Unicode.GetString($b,24,$b.Length-24) -split "`0")[0] } }
  # the pictures: only those on our own list, never one that is on a screen, and not while another user of this PC has the shell
  $others=@(Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\*' -ErrorAction SilentlyContinue | Where-Object { $_.ProfileImagePath -and $_.ProfileImagePath -ne $env:USERPROFILE -and (Test-Path -LiteralPath (Join-Path $_.ProfileImagePath 'Win81Layer\before.json')) }).Count
  if($others){ Say '  other users of this PC have the launcher too. If Windows shows one of them no notifications, AlchemyLauncher.exe --notices-back, started by that user, brings them back' }
  if($others -and -not $gaveUp -and (Test-Path "$web\pictures.json")){ Say "  the desktop pictures stay for the other users: $web" }
  if(-not $gaveUp -and -not $others -and (Test-Path "$web\pictures.json")){
    try { $stays=$false
      foreach($p in @(Get-Content "$web\pictures.json" -Raw -Encoding UTF8 | ConvertFrom-Json | ForEach-Object { $_ })){
        $f=Join-Path $web ([IO.Path]::GetFileName($p.file)); if(-not (Test-Path -LiteralPath $f)){ continue }
        if($shown -contains $f){ $stays=$true; Say "  on your desktop, so it stays: $f"; continue }
        Remove-Item -LiteralPath $f -Force }
      Remove-Item -LiteralPath "$web\pictures.json" -Force
      if(-not $stays -and -not (Get-ChildItem -LiteralPath $web -Force)){ Remove-Item -LiteralPath $web -Force } } catch { $good=$false; Say "  NOT taken away: $web ($($_.Exception.Message))" } }
  # (among them are the shell's own notes of what it has changed: as long as some of that is not put back, they are needed)
  if($RemoveSettings -and $undone -and (Test-Path $data)){ Say '  your settings of the shell stay until that is done: it has noted there what it changed' }
  elseif($RemoveSettings -and (Test-Path $data)){
    # what is not a setting stays: copies of your own desktop pictures, and of scheduled tasks you deleted
    $keep=@{}
    foreach($k in @('pictures-own','*','copies of your own desktop pictures'),@('seasonal-backup','original-*','copies of your own desktop pictures'),@('tasks','*.xml','copies of tasks you deleted (Task Scheduler can import them)')){
      $n=@(Get-ChildItem -LiteralPath (Join-Path $data $k[0]) -Filter $k[1] -File -ErrorAction SilentlyContinue).Count; if($n){ $keep[$k[0]]=$true; Say "  kept, $n $($k[2]): $(Join-Path $data $k[0])" } }
    Get-ChildItem -LiteralPath $data -Force | Where-Object { -not $keep[$_.Name] } | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
    if(-not $keep.Count){ Remove-Item -LiteralPath $data -Recurse -Force -ErrorAction SilentlyContinue }
    Say '  your settings of the shell are gone too' }
  # the entry in Installed apps goes when all is done. Until then it is the way to run this again (without its picture: that was in the files)
  $again=$false
  try { if(Test-Path $listed){
    if($good){ Remove-Item $listed -Recurse -Force }
    elseif(Test-Path -LiteralPath "$keptSetup\setup.ps1"){ $again=$true; Set-ItemProperty $listed DisplayName 'Alchemy Launcher (not finished)'; Remove-ItemProperty $listed DisplayIcon -ErrorAction SilentlyContinue } } }
  catch { Say "  the entry in Installed apps: $(Why $_)" }
  if($good){ Remove-Item -LiteralPath $before,(Join-Path $homeDir 'put-back.txt') -Force -ErrorAction SilentlyContinue; if($PSScriptRoot -ne $keptSetup -or $true){ Remove-Item -LiteralPath $keptSetup -Recurse -Force -ErrorAction SilentlyContinue }
    if((Test-Path $homeDir) -and -not (Get-ChildItem -LiteralPath $homeDir -Force)){ Remove-Item -LiteralPath $homeDir -Force -ErrorAction SilentlyContinue }
    Say $(if($gaveUp){ 'Windows is as it was before.' } else { 'Alchemy Launcher is gone and Windows is as it was.' }); Done $(if($gaveUp){4}else{0}) }
  Say "Not everything could be put back; the list is above, and what was there before stays noted in $before."
  Say "When that is put right, run it once more: $(if($again){ 'Settings > Apps > Installed apps > Alchemy Launcher (not finished), or '})Uninstall.cmd."; Done 6 }
