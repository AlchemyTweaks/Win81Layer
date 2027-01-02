# Alchemy Launcher: install, update, uninstall. Windows PowerShell 5.1, pure ASCII.
#
#   setup.ps1 -Do install     puts the right build for this PC in its place, notes what Windows had before, starts the shell,
#                             and goes back by itself when the shell does not come up well
#   setup.ps1 -Do uninstall   everything the shell changed goes back, then its files go
#   setup.ps1 -Do check       changes nothing: what this PC is, what is installed, what differs from before
#
# -Quiet asks nothing. -RemoveSettings also deletes the user's settings of the shell (uninstall only).
# -DefenderExclusion is the yes to the question about Microsoft Defender (install only): without it and with -Quiet, Defender is left alone.
param([ValidateSet('install','uninstall','check')][string]$Do='check',[switch]$Quiet,[switch]$RemoveSettings,[switch]$DefenderExclusion,[string]$For='',[string]$Log='')

$ErrorActionPreference='Stop'
$me=[Security.Principal.WindowsIdentity]::GetCurrent()
$isAdmin=(New-Object Security.Principal.WindowsPrincipal $me).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

# --- the rights it needs: a task that starts at sign-in, and one value of Windows' own start -------------------------------
if($Do -ne 'check' -and -not $isAdmin){
  $a='-NoProfile -ExecutionPolicy Bypass -File "{0}" -Do {1} -For {2}' -f $PSCommandPath,$Do,$me.User.Value
  if($Quiet){ $a+=' -Quiet' }; if($RemoveSettings){ $a+=' -RemoveSettings' }; if($DefenderExclusion){ $a+=' -DefenderExclusion' }; if($Log){ $a+=' -Log "{0}"' -f $Log }
  try { $p=Start-Process powershell.exe -ArgumentList $a -Verb RunAs -PassThru -Wait; exit $p.ExitCode } catch { Write-Host 'Nothing was changed: administrator rights were not given.'; exit 5 }
}

$homeDir=Join-Path $env:USERPROFILE 'Win81Layer'
$data=Join-Path $env:LOCALAPPDATA 'Win81Layer'
$before=Join-Path $homeDir 'before.json'
$keptSetup=Join-Path $homeDir 'setup'
$web=Join-Path $env:windir 'Web\Alchemy'   # the desktop pictures that come with the shell, beside those of Windows
$tasks='Win81Layer Logon','Win81Layer Boot','Win81Layer Warm'
$listed='HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\AlchemyShell'
$said=New-Object Collections.Generic.List[string]
function Say($t){ Write-Host $t; $said.Add($t) }
function Done($code){ if($Log){ [IO.File]::WriteAllLines($Log,$said) }; if(-not $Quiet){ Write-Host ''; Write-Host 'Press Enter to close.'; [void][Console]::ReadLine() }; exit $code }
function Ask($t){ if($Quiet){ return $true }; Write-Host ''; Write-Host "$t (Y/N) " -NoNewline; return ([Console]::ReadLine() -match '^\s*[yY]') }

if($For -and $For -ne $me.User.Value){ Say 'These administrator rights belong to another user. Sign in as an administrator, or make this user one for the installation: the shell is installed for the user who runs it.'; Done 5 }

# --- what this PC is ---------------------------------------------------------------------------------------------------------
$os=Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion'
$build=[int]$os.CurrentBuildNumber
$machine=(Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Environment').PROCESSOR_ARCHITECTURE
$kind=switch($machine){ 'AMD64' {'x64'} 'ARM64' {'arm64'} default {''} }
$live=Join-Path $homeDir "Launcher-$kind"
# what runs; an older version in the same folder has only the first of its names
function Exe { foreach($n in 'AlchemyLauncher.exe','Win81Layer.exe'){ $p=Join-Path $live $n; if(Test-Path $p){ return $p } }; return $p }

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
function Read-Note { if(Test-Path -LiteralPath $before){ return (Get-Content -LiteralPath $before -Raw -Encoding UTF8 | ConvertFrom-Json) } }
function Write-Note([string]$name,$what){
  $j=Read-Note; if($null -eq $j){ return }; $j | Add-Member -NotePropertyName $name -NotePropertyValue $what -Force
  [IO.File]::WriteAllText("$before.part",($j | ConvertTo-Json -Depth 4)); Move-Item -LiteralPath "$before.part" -Destination $before -Force }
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
  if(-not (Test-Path 'HKCU:\Software\Win81Layer\Notices\Was') -or -not (Test-Path -LiteralPath $exe) -or -not (Test-Path -LiteralPath $dll)){ return }
  $word=-join('--notices-back'.ToCharArray() | ForEach-Object { "$_`0" })
  if(-not [Text.Encoding]::GetEncoding(28591).GetString([IO.File]::ReadAllBytes($dll)).Contains($word)){ return }
  try { $p=Start-Process -FilePath $exe -ArgumentList '--notices-back' -PassThru -WorkingDirectory $from; $null=$p.Handle; if(-not $p.WaitForExit(5000)){ Stop-Process -Id $p.Id -Force } } catch { } }
function Stop-Shell([string]$from) {
  Give-Back $from
  # the small guard first, then the supervisor: each would start the shell again
  $rank={ if($_.Name -in 'Win81Watch.exe','AlchemyGuard.exe'){0} elseif($_.CommandLine -match '--supervisor'){1} else {2} }
  Get-ScheduledTask -TaskName 'Win81Layer Logon' -ErrorAction SilentlyContinue | Stop-ScheduledTask -ErrorAction SilentlyContinue
  for($i=0;$i -lt 5;$i++){ $l=Ours | Sort-Object $rank; if(-not $l){ break }; foreach($p in $l){ Stop-Process -Id $p.ProcessId -Force -ErrorAction SilentlyContinue }; Start-Sleep -Milliseconds 400 }
  Give-Back $from
  return -not (Ours) }
function Invoke-Shell([string[]]$with,[int]$ms=60000){
  $p=Start-Process -FilePath (Exe) -ArgumentList $with -PassThru -WorkingDirectory $live; $null=$p.Handle
  if(-not $p.WaitForExit($ms)){ Stop-Process -Id $p.Id -Force; return 258 }; return $p.ExitCode }
function Start-Shell {
  $beat=Join-Path $data 'heartbeat.dat'; $t=Get-Date
  Start-ScheduledTask -TaskName 'Win81Layer Logon'
  # well: the shell is there, says so again and again, and is the same process for a while
  $id=0; $since=$null
  while(((Get-Date)-$t).TotalSeconds -lt 90){
    Start-Sleep -Milliseconds 500
    $s=Ours | Where-Object { $_.CommandLine -match '--managed' } | Select-Object -First 1
    if(-not $s){ $since=$null; continue }
    if($s.ProcessId -ne $id){ $id=$s.ProcessId; $since=Get-Date; continue }
    if(((Get-Date)-$since).TotalSeconds -ge 12 -and (Test-Path $beat) -and ((Get-Date)-(Get-Item $beat).LastWriteTime).TotalSeconds -lt 10){ return $true } }
  return $false }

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
  if(-not $kind -or -not (Test-Path $zip)){ Say "There is no build for this processor ($machine) in this package. Nothing was changed."; Done 2 }
  $sum=Join-Path (Split-Path $PSScriptRoot) 'sums.txt'
  $want=(Get-Content $sum | Where-Object { $_ -match "\s$kind\.zip$" }) -split '\s+' | Select-Object -First 1
  if((Get-FileHash $zip -Algorithm SHA256).Hash -ne $want){ Say "$kind.zip is not whole (its check number differs). Copy the package again. Nothing was changed."; Done 2 }
  $free=(New-Object IO.DriveInfo ($homeDir.Substring(0,1))).AvailableFreeSpace/1GB
  if($free -lt 1.5){ Say ('Only {0:0.0} GB are free; 1.5 GB are needed. Nothing was changed.' -f $free); Done 2 }
  $update=Test-Path (Exe)
  $look=Join-Path (Split-Path $PSScriptRoot) 'look'; $pictures=Join-Path (Split-Path $PSScriptRoot) 'pictures'
  Say ("Alchemy Launcher for this PC: Windows 11 {0} (build {1}), {2}." -f $os.DisplayVersion,$build,$kind)
  if(-not $Quiet){
    Write-Host ''
    Write-Host "What changes:"
    Write-Host "  - its files go to $live"
    Write-Host "  - three tasks start it with Windows"
    Write-Host "  - its bar and Start menu take the place of Windows' own while it runs"
    if(Test-Path "$look\settings.json"){ Write-Host "  - your own look comes along: icons, sounds, pointers, and Fast Startup as it is on your other PC" }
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
      $leaveOut=Ask 'Leave this folder out of the checks? Enter alone means no.'
      $refused=-not $leaveOut } }
  else { Say "Microsoft Defender is not the antivirus that works here. If yours complains about the launcher, allow this folder in it by hand: $live" }
  New-Item -ItemType Directory -Force $homeDir | Out-Null
  if(-not (Test-Path $before)){
    $note=[ordered]@{ made=(Get-Date).ToString('o'); windows="$build.$($os.UBR)"; places=Read-Places }
    [IO.File]::WriteAllText($before,($note | ConvertTo-Json -Depth 4)); Say 'Noted what Windows has now.' }
  if($refused){ Set-DefenderNote 'no' }
  # beside the old one first: a copy that fails halfway leaves everything as it was
  $new="$live.new"; $old="$live.prev"
  if(Test-Path $new){ Remove-Item -LiteralPath $new -Recurse -Force }
  Add-Type -AssemblyName System.IO.Compression.FileSystem
  Write-Host 'Unpacking. This takes about half a minute...'
  [IO.Compression.ZipFile]::ExtractToDirectory($zip,$new)
  Get-ChildItem -LiteralPath $new -Recurse -File | Unblock-File
  if(-not (Test-Path (Join-Path $new 'AlchemyLauncher.exe'))){ Say 'The package has no shell in it. Nothing was changed.'; Remove-Item -LiteralPath $new -Recurse -Force; Done 2 }
  if(-not (Stop-Shell $new)){ Say 'The running shell could not be stopped. Nothing was changed.'; Remove-Item -LiteralPath $new -Recurse -Force; Done 3 }
  if($update){
    foreach($keep in 'boot','golden'){ if(Test-Path "$live\$keep"){ Copy-Item "$live\$keep" "$new\$keep" -Recurse -Force } }
    if(Test-Path $old){ Remove-Item -LiteralPath $old -Recurse -Force }
    Rename-Item -LiteralPath $live -NewName (Split-Path $old -Leaf) }
  Rename-Item -LiteralPath $new -NewName (Split-Path $live -Leaf)
  Say 'The files are in their place.'
  # (only now: while they were unpacked Defender has looked at every one of them. The note first: what is noted can be taken back)
  if($leaveOut){
    Set-DefenderNote 'added'
    if(Set-LeftOut 'Add'){ Say "Microsoft Defender leaves this folder out of its checks, as you chose: $live" }
    else { $null=Set-LeftOut 'Remove'; Set-DefenderNote ''; Say "Microsoft Defender did not take it: its tamper protection or the rules of an organisation may not allow it. The launcher works without it." } }
  # a look that came with the package, only where there is none yet
  if((Test-Path "$look\settings.json") -and -not (Test-Path "$data\settings.json")){
    New-Item -ItemType Directory -Force $data | Out-Null; Copy-Item "$look\*" $data -Recurse -Force; Say 'Your look came along.' }
  New-Item -ItemType Directory -Force $keptSetup | Out-Null
  if($PSScriptRoot -ne $keptSetup){ Copy-Item $PSCommandPath "$keptSetup\setup.ps1" -Force }
  $ok=(Invoke-Shell @('--ensure-logon-task')) -eq 0
  if(-not $ok){ Say 'The task that starts the shell could not be made.' } else { Say 'Starting it...'; $ok=Start-Shell }
  if(-not $ok){
    $null=Stop-Shell $live
    if($update){ Rename-Item -LiteralPath $live -NewName "$(Split-Path $live -Leaf).bad"; Rename-Item -LiteralPath $old -NewName (Split-Path $live -Leaf); $null=Invoke-Shell @('--ensure-logon-task'); $back=Start-Shell; Say "The new version did not come up well. The one before is back$(if($back){' and runs'}). What went wrong is in $data\log.txt"; Done 4 }
    Say 'The shell did not come up well on this PC. Putting everything back.'; $Do='uninstall'; $script:gaveUp=$true }
  else {
    New-Item $listed -Force | Out-Null
    $run='powershell.exe -NoProfile -ExecutionPolicy Bypass -File "{0}" -Do uninstall' -f "$keptSetup\setup.ps1"
    foreach($v in @('DisplayName','Alchemy Launcher'),@('DisplayVersion',(Get-Item (Exe)).VersionInfo.ProductVersion.Split('+')[0]),@('Publisher','AlchemyTweaks'),@('DisplayIcon',"$(Exe),0"),@('InstallLocation',$live),@('UninstallString',$run),@('QuietUninstallString',"$run -Quiet")){ Set-ItemProperty $listed $v[0] $v[1] }
    Set-ItemProperty $listed NoModify 1 -Type DWord; Set-ItemProperty $listed NoRepair 1 -Type DWord
    if(Test-Path "$pictures\pictures.json"){ try { New-Item -ItemType Directory -Force $web | Out-Null; Copy-Item "$pictures\*" $web -Force; Say 'The desktop pictures are in their place too. Yours stays until you choose another.' } catch { Say "The desktop pictures could not be copied: $($_.Exception.Message)" } }
    Say 'Alchemy Launcher runs. To take it away: Settings > Apps > Installed apps > Alchemy Launcher, or Uninstall.cmd.'; Done 0 } }

# ==============================================================================================================================
if($Do -eq 'uninstall'){
  if(-not $gaveUp){
    if(-not (Test-Path (Exe)) -and -not (Test-Path $before)){ Say 'Alchemy Launcher is not installed for this user.'; Done 0 }
    if(-not (Ask "Take Alchemy Launcher away and put Windows back as it was? Your open windows stay open; the desktop is drawn again.")){ Say 'Nothing was changed.'; Done 0 }
    if(-not $Quiet -and -not $RemoveSettings){ $RemoveSettings=-not (Ask 'Keep your settings of the shell, for another time?') } }
  if(-not (Stop-Shell $live)){ Say 'The running shell could not be stopped. Nothing was changed.'; Done 3 }
  $good=$true
  if(Test-Path (Exe)){
    $report=Join-Path $homeDir 'put-back.txt'; Remove-Item -LiteralPath $report -Force -ErrorAction SilentlyContinue
    $code=Invoke-Shell @('--put-all-back',"`"$report`"") 90000; $lines=@()
    if(Test-Path $report){ $lines=@(Get-Content $report -Encoding UTF8 | ForEach-Object { "$_" }); $lines | ForEach-Object { Say "  $_" } }
    if($code -ne 0){ $good=$false; Say "  (the shell's own part ended with $code)" }
    # what it could not put back: its files go now, and when this runs again only the note knows of it
    $no=@($lines | Where-Object { $_ -like 'ERROR *' }); if($code -ne 0 -and -not $no.Count){ $no=@("the shell's own part ended with $code") }
    if($no.Count){ Write-Note 'notBack' ([string[]]$no) } else { Write-Note 'notBack' $null } }
  else {
    $no=@((Read-Note).notBack | Where-Object { $_ })
    if($no.Count){
      Say '  What the shell itself could not put back the last time:'; $no | ForEach-Object { Say "  $_" }
      if($Quiet -or -not (Ask 'Have you put that right by hand since?')){ $good=$false } else { Write-Note 'notBack' $null } } }
  foreach($t in $tasks){ if(Get-ScheduledTask -TaskName $t -ErrorAction SilentlyContinue){ Unregister-ScheduledTask -TaskName $t -Confirm:$false } }
  # whatever still points at the shell, and Fast Startup; anything else that differs may be the user's own choice since then
  if(Test-Path $before){
    foreach($d in @(Compare-Before)){
      if($d.Ours){ try { Write-Back $d.Id $d.Was; Say "  put back: $($d.Id)" } catch { $good=$false; Say "  NOT put back: $($d.Id): $($_.Exception.Message)" } }
      else { Say "  different from then, left as it is now: $($d.Id)" } } }
  # what Defender leaves out because of the installation. (What was added in the launcher's settings went back with the shell's own part.)
  if((Get-DefenderNote) -eq 'added'){
    $l=Get-LeftOut
    if($null -ne $l -and $l -notcontains $live){ Say '  Microsoft Defender checks the folder of the shell already' }
    elseif(Set-LeftOut 'Remove'){ Say '  Microsoft Defender checks the folder of the shell again' }
    else { $good=$false; Say "  NOT taken back: Microsoft Defender may still leave out $live. By hand: Windows Security, Virus & threat protection, Manage settings, Exclusions." } }
  # Windows' own desktop and bar start clean; Windows brings Explorer back by itself, with the right rights
  $s=(Get-Process -Id $PID).SessionId; Get-Process explorer -ErrorAction SilentlyContinue | Where-Object { $_.SessionId -eq $s } | ForEach-Object { Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue }
  for($i=0;$i -lt 30 -and -not (Get-Process explorer -ErrorAction SilentlyContinue | Where-Object { $_.SessionId -eq $s });$i++){ Start-Sleep -Milliseconds 500 }
  if(-not (Get-Process explorer -ErrorAction SilentlyContinue | Where-Object { $_.SessionId -eq $s })){ Start-Process explorer.exe }
  foreach($x in $live,"$live.prev","$live.new","$live.bad"){ if(Test-Path $x){ for($i=0;$i -lt 5;$i++){ try { Remove-Item -LiteralPath $x -Recurse -Force; break } catch { Start-Sleep -Milliseconds 600 } }; if(Test-Path $x){ $good=$false; Say "  still there (in use): $x" } } }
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
  if($RemoveSettings -and (Test-Path $data)){
    # what is not a setting stays: copies of your own desktop pictures, and of scheduled tasks you deleted
    $keep=@{}
    foreach($k in @('pictures-own','*','copies of your own desktop pictures'),@('seasonal-backup','original-*','copies of your own desktop pictures'),@('tasks','*.xml','copies of tasks you deleted (Task Scheduler can import them)')){
      $n=@(Get-ChildItem -LiteralPath (Join-Path $data $k[0]) -Filter $k[1] -File -ErrorAction SilentlyContinue).Count; if($n){ $keep[$k[0]]=$true; Say "  kept, $n $($k[2]): $(Join-Path $data $k[0])" } }
    Get-ChildItem -LiteralPath $data -Force | Where-Object { -not $keep[$_.Name] } | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
    if(-not $keep.Count){ Remove-Item -LiteralPath $data -Recurse -Force -ErrorAction SilentlyContinue }
    Say '  your settings of the shell are gone too' }
  if(Test-Path $listed){ Remove-Item $listed -Recurse -Force }
  if($good){ Remove-Item -LiteralPath $before,(Join-Path $homeDir 'put-back.txt') -Force -ErrorAction SilentlyContinue; if($PSScriptRoot -ne $keptSetup -or $true){ Remove-Item -LiteralPath $keptSetup -Recurse -Force -ErrorAction SilentlyContinue }
    if((Test-Path $homeDir) -and -not (Get-ChildItem -LiteralPath $homeDir -Force)){ Remove-Item -LiteralPath $homeDir -Force -ErrorAction SilentlyContinue }
    Say $(if($gaveUp){ 'Windows is as it was before.' } else { 'Alchemy Launcher is gone and Windows is as it was.' }); Done $(if($gaveUp){4}else{0}) }
  Say "Not everything could be put back; the list is above, and what was there before stays noted in $before."; Done 6 }
