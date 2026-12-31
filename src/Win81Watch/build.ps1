# build.ps1: builds Win81Watch.exe into bin\ the way ..\Win81Boot\build.ps1 builds the sign-in cover (the reasons are there).
# No binary is ever committed. Runs the compiler with its own deadline and stops only the process it started, by its pid.
# The static CRT is on purpose: the antivirus's machine-learning scan judges the PE shape, and the same program built without
# a CRT and with the hybrid CRT was flagged at its first launch. No packing or obfuscation, ever. /Brepro and /BREPRO make the
# output depend on the sources only: the same sources give the same SHA-256, so a binary the antivirus gate has passed can be
# recognised by its hash, and a rebuild of the same sources is that same binary. Pure ASCII.
param([int]$TimeoutMs = 120000)
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$obj = Join-Path $here 'obj'
$bin = Join-Path $here 'bin'
New-Item -ItemType Directory -Force $obj | Out-Null
New-Item -ItemType Directory -Force $bin | Out-Null

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (-not (Test-Path $vswhere)) { Write-Output 'FAILED: vswhere.exe not found'; exit 2 }
$vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vs) { Write-Output 'FAILED: no Visual C++ x64 tools found'; exit 2 }
$vcvars = Join-Path $vs 'VC\Auxiliary\Build\vcvars64.bat'
if (-not (Test-Path $vcvars)) { Write-Output "FAILED: $vcvars not found"; exit 2 }

# The resource compiler: the Windows SDK's own, or the one in the NuGet package Microsoft.Windows.SDK.BuildTools.
$rc = Get-ChildItem -Path "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\rc.exe", "$env:USERPROFILE\.nuget\packages\microsoft.windows.sdk.buildtools\*\bin\*\x64\rc.exe" -ErrorAction SilentlyContinue |
    Sort-Object FullName | Select-Object -Last 1 -ExpandProperty DirectoryName
if (-not $rc) { Write-Output 'FAILED: no resource compiler (rc.exe) found'; exit 2 }

# The icon: 32x32, 32 bpp, four tiles on a dark ground. Drawn here, no third-party artwork.
$w = 32
$h = 32
$ms = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter($ms)
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]1)
$bw.Write([byte]$w); $bw.Write([byte]$h); $bw.Write([byte]0); $bw.Write([byte]0)
$bw.Write([uint16]1); $bw.Write([uint16]32)
$maskBytes = [int]([math]::Floor(($w / 8 + 3) / 4) * 4 * $h)
$imageBytes = 40 + $w * $h * 4 + $maskBytes
$bw.Write([uint32]$imageBytes); $bw.Write([uint32]22)
$bw.Write([uint32]40); $bw.Write([int32]$w); $bw.Write([int32]($h * 2)); $bw.Write([uint16]1); $bw.Write([uint16]32)
$bw.Write([uint32]0); $bw.Write([uint32]0); $bw.Write([int32]0); $bw.Write([int32]0); $bw.Write([uint32]0); $bw.Write([uint32]0)
for ($y = $h - 1; $y -ge 0; $y--) {
    for ($x = 0; $x -lt $w; $x++) {
        $tile = ((5 -le $x -and $x -le 14) -or (17 -le $x -and $x -le 26)) -and ((5 -le $y -and $y -le 14) -or (17 -le $y -and $y -le 26))
        if ($tile) { $bw.Write([byte]0xEF); $bw.Write([byte]0xA4); $bw.Write([byte]0x00) }
        else { $bw.Write([byte]0x20); $bw.Write([byte]0x20); $bw.Write([byte]0x20) }
        $bw.Write([byte]255)
    }
}
$bw.Write((New-Object byte[] $maskBytes))
$bw.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $obj 'Win81Watch.ico'), $ms.ToArray())

$cmdFile = Join-Path $obj 'build.cmd'
$log = Join-Path $obj 'build.log'
$exe = Join-Path $bin 'Win81Watch.exe'
$lines = @(
    '@echo off',
    ('set "PATH=%PATH%;{0};{1}"' -f (Split-Path -Parent $vswhere), $rc),   # vcvars64.bat looks for vswhere there
    ('call "{0}" >nul' -f $vcvars),
    ('cd /d "{0}"' -f $here),
    'rc /nologo /fo obj\Win81Watch.res Win81Watch.rc || exit /b 11',
    'cl /nologo /O1 /MT /W4 /Brepro /DUNICODE /D_UNICODE /c Win81Watch.c /Fo:obj\Win81Watch.obj || exit /b 12',
    'link /nologo /SUBSYSTEM:WINDOWS /OPT:REF /OPT:ICF /MANIFEST:NO /DYNAMICBASE /NXCOMPAT /BREPRO obj\Win81Watch.obj obj\Win81Watch.res kernel32.lib user32.lib /OUT:bin\Win81Watch.exe || exit /b 13'
)
[System.IO.File]::WriteAllLines($cmdFile, $lines, (New-Object System.Text.ASCIIEncoding))

if (Test-Path $exe) { Remove-Item -Force $exe -Confirm:$false }
$p = Start-Process -FilePath $env:ComSpec -ArgumentList @('/c', "`"$cmdFile`"") -PassThru -NoNewWindow -RedirectStandardOutput $log -RedirectStandardError (Join-Path $obj 'build.err.log')
if (-not $p.WaitForExit($TimeoutMs)) {
    Stop-Process -Id $p.Id -Force -Confirm:$false
    Write-Output "FAILED: build timed out (stopped pid $($p.Id))"
    exit 3
}
Get-Content $log | Where-Object { $_ -match 'warning|error' } | ForEach-Object { Write-Output $_ }
if (-not (Test-Path $exe)) {
    Get-Content $log | Select-Object -Last 30 | ForEach-Object { Write-Output $_ }
    Write-Output "FAILED: no exe (cmd exit $($p.ExitCode))"
    exit 4
}
$size = (Get-Item $exe).Length
$hash = (Get-FileHash -Algorithm SHA256 $exe).Hash
Write-Output ("Win81Watch.exe {0} bytes sha256 {1}" -f $size, $hash)
if ($size -gt 204800) { Write-Output 'FAILED: over 200 KB'; exit 5 }
exit 0
