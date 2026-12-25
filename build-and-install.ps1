param(
    [string]$Civil3DVersion = "2022",
    [string]$AcadDir = ""
)

$ErrorActionPreference = 'Stop'

$rootDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$bridgeDir = Join-Path $rootDir 'bridge-dotnet'
$mcpDir = Join-Path $rootDir 'mcp-server'
$templateXml = Join-Path $rootDir 'bundle-template\PackageContents.xml'
$bundleDir = Join-Path $env:APPDATA 'Autodesk\ApplicationPlugins\Civil3DMcpBridge.bundle'
$contentsDir = Join-Path $bundleDir 'Contents'

Write-Host '=== [1/3] Compiling Civil3DMcpBridge.dll ==='
& (Join-Path $bridgeDir 'build.ps1') -Civil3DVersion $Civil3DVersion -AcadDir $AcadDir

Write-Host '=== [2/3] Installing Autoloader Bundle ==='
New-Item -ItemType Directory -Force -Path $contentsDir | Out-Null
Copy-Item $templateXml (Join-Path $bundleDir 'PackageContents.xml') -Force
try {
    Copy-Item (Join-Path $bridgeDir 'bin\Civil3DMcpBridge.dll') (Join-Path $contentsDir 'Civil3DMcpBridge.dll') -Force
} catch {
    throw "Could not overwrite Civil3DMcpBridge.dll (Civil 3D is probably currently open and locking the DLL). Close Civil 3D and re-run this script. Details: $_"
}
Write-Host "Installed bundle to: $bundleDir"

Write-Host '=== [3/3] Ensuring Node.js MCP dependencies ==='
if (-not (Test-Path (Join-Path $mcpDir 'node_modules'))) {
    Push-Location $mcpDir
    try {
        $npmCmd = (Get-Command npm.cmd -ErrorAction SilentlyContinue).Source
        if (-not $npmCmd) {
            $npmCmd = 'C:\Program Files\nodejs\npm.cmd'
        }
        & $npmCmd install --no-audit --no-fund
    } finally {
        Pop-Location
    }
}

Write-Host "DONE: Civil 3D $Civil3DVersion MCP Bridge & Server are ready."
