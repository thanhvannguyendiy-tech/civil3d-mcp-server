param(
    [string]$Civil3DVersion = "2022",
    [string]$AcadDir = ""
)

$ErrorActionPreference = 'Stop'

$ver = 0
if ([string]::IsNullOrWhiteSpace($AcadDir) -and [int]::TryParse($Civil3DVersion, [ref]$ver) -and $ver -ge 2025) {
    throw "Civil 3D $Civil3DVersion targets .NET 8 ('dotnet build'), while this script compiles a .NET Framework 4.8 assembly for Civil 3D 2022-2024 (R24.0-R24.3). .NET 8 support for Civil 3D 2025+ is planned for v1.2."
}

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$outDir = Join-Path $scriptDir 'bin'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) {
    throw "C# compiler not found at $csc"
}

if ([string]::IsNullOrWhiteSpace($AcadDir)) {
    $acadDir = "C:\Program Files\Autodesk\AutoCAD $Civil3DVersion"
} else {
    $acadDir = $AcadDir
}
$c3dDir  = Join-Path $acadDir 'C3D'
$netDir  = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$outDll  = Join-Path $outDir 'Civil3DMcpBridge.dll'

$refs = @(
    "$acadDir\accoremgd.dll",
    "$acadDir\acdbmgd.dll",
    "$acadDir\acmgd.dll",
    "$acadDir\AecBaseMgd.dll",
    "$c3dDir\AeccDbMgd.dll",
    "$netDir\System.dll",
    "$netDir\System.Core.dll",
    "$netDir\System.Drawing.dll",
    "$netDir\System.Windows.Forms.dll",
    "$netDir\System.Web.Extensions.dll"
)

foreach ($r in $refs) {
    if (-not (Test-Path $r)) {
        throw "Required reference assembly missing: $r"
    }
}

$sources = @(
    (Join-Path $scriptDir 'JsonHelper.cs'),
    (Join-Path $scriptDir 'SafetyGuards.cs'),
    (Join-Path $scriptDir 'ActivityOverlay.cs'),
    (Join-Path $scriptDir 'Civil3DMcpBridge.cs'),
    (Join-Path $scriptDir 'DrawingHandlers.cs'),
    (Join-Path $scriptDir 'CivilHandlers.cs')
)

$argsList = @(
    '/nologo',
    '/target:library',
    '/platform:x64',
    '/optimize+',
    "/out:$outDll"
)
foreach ($r in $refs) {
    $argsList += "/reference:$r"
}
$argsList += $sources

Write-Host "Compiling Civil3DMcpBridge.dll for Civil 3D $Civil3DVersion (x64, .NET Framework 4.8) from $acadDir..."
& $csc @argsList
if ($LASTEXITCODE -ne 0) {
    throw "csc.exe failed with exit code $LASTEXITCODE"
}

$fi = Get-Item $outDll
Write-Host "SUCCESS: Built $($fi.FullName) ($($fi.Length) bytes)"
