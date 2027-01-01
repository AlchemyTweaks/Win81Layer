# Makes the package that Install.cmd belongs to. Pure ASCII.
#   pack.ps1 -out <new folder> -x64 <publish folder> [-arm64 <publish folder>] [-look <folder with settings.json and mods>] [-pictures <folder with pictures.json>] [-client]
#   -client: without the "assets" folder, whose Windows 8.1 pictures belong to Microsoft and are not ours to hand on.
param([Parameter(Mandatory)][string]$out,[string]$x64='',[string]$arm64='',[string]$look='',[string]$pictures='',[switch]$client)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression; Add-Type -AssemblyName System.IO.Compression.FileSystem
if(Test-Path $out){ "there is already something at $out"; exit 2 }
New-Item -ItemType Directory -Force "$out\setup" | Out-Null
$sums=@()
foreach($b in @('x64',$x64),@('arm64',$arm64)){
  $kind,$from=$b; if(-not $from){ continue }
  if(-not (Test-Path "$from\Win81Layer.exe")){ "no build at $from"; exit 2 }
  $zip="$out\$kind.zip"; $fs=[IO.File]::Open($zip,'CreateNew'); $z=New-Object IO.Compression.ZipArchive($fs,'Create'); $n=0
  foreach($f in Get-ChildItem -LiteralPath $from -Recurse -File){
    $rel=$f.FullName.Substring($from.TrimEnd('\').Length+1)
    if($rel -match '^(boot|golden|mods)\\' -or $rel -match '\.pdb$' -or ($client -and $rel -match '^assets\\')){ continue }
    $e=$z.CreateEntry($rel.Replace('\','/'),'Optimal'); $e.LastWriteTime=$f.LastWriteTime
    $in=[IO.File]::OpenRead($f.FullName); $o=$e.Open(); $in.CopyTo($o); $o.Dispose(); $in.Dispose(); $n++ }
  $z.Dispose(); $fs.Dispose()
  $sums+=(Get-FileHash $zip -Algorithm SHA256).Hash+"  $kind.zip"
  "$kind`: $n files, $([math]::Round((Get-Item $zip).Length/1MB,1)) MB" }
[IO.File]::WriteAllLines("$out\sums.txt",$sums)
Copy-Item "$PSScriptRoot\Install.cmd","$PSScriptRoot\Uninstall.cmd","$PSScriptRoot\READ ME.txt","$PSScriptRoot\..\..\THIRD-PARTY-NOTICES.txt" $out
Copy-Item "$PSScriptRoot\setup.ps1" "$out\setup"
if($look){ Copy-Item $look "$out\look" -Recurse }
if($pictures){ Copy-Item $pictures "$out\pictures" -Recurse }
"package: $out"
