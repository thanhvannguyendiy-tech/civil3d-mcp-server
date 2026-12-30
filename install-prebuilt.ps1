#requires -Version 5.1
<#
.SYNOPSIS
    1-click installer for prebuilt Civil 3D MCP Bridge & MCP Server (Windows x64).
    Works both from an extracted Release ZIP and from a cloned repo after build.
#>
$ErrorActionPreference = 'Stop'

$rootDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$mcpDir = Join-Path $rootDir 'mcp-server'
$bundleDest = Join-Path $env:APPDATA 'Autodesk\ApplicationPlugins\Civil3DMcpBridge.bundle'
$contentsDest = Join-Path $bundleDest 'Contents'

# Locate prebuilt DLL and PackageContents.xml
$zipBundleXml = Join-Path $rootDir 'Civil3DMcpBridge.bundle\PackageContents.xml'
$zipBundleDll = Join-Path $rootDir 'Civil3DMcpBridge.bundle\Contents\Civil3DMcpBridge.dll'
$repoXml = Join-Path $rootDir 'bundle-template\PackageContents.xml'
$repoDll = Join-Path $rootDir 'bridge-dotnet\bin\Civil3DMcpBridge.dll'

if ((Test-Path $zipBundleXml) -and (Test-Path $zipBundleDll)) {
    $srcXml = $zipBundleXml
    $srcDll = $zipBundleDll
} elseif ((Test-Path $repoXml) -and (Test-Path $repoDll)) {
    $srcXml = $repoXml
    $srcDll = $repoDll
} else {
    Write-Host '[ERROR] Prebuilt Civil3DMcpBridge.dll not found.' -ForegroundColor Red
    Write-Host '        Download Civil3DMcpBridge-v1.2.0-win64.zip from GitHub Releases,' -ForegroundColor Yellow
    Write-Host '        or run .\build-and-install.ps1 to compile from source.' -ForegroundColor Yellow
    exit 1
}

Write-Host '=== [1/4] Checking if Civil 3D / AutoCAD is closed ===' -ForegroundColor Cyan
$acadProcs = Get-Process -Name 'acad' -ErrorAction SilentlyContinue
if ($acadProcs) {
    Write-Host '[ERROR] Autodesk Civil 3D / AutoCAD is currently running (DLL may be locked).' -ForegroundColor Red
    Write-Host '        Please save your drawings, close Civil 3D completely, and re-run INSTALL.bat.' -ForegroundColor Yellow
    exit 1
}

Write-Host '=== [2/4] Installing Civil 3D Autoloader Bundle ===' -ForegroundColor Cyan
New-Item -ItemType Directory -Force -Path $contentsDest | Out-Null
Copy-Item -Path $srcXml -Destination (Join-Path $bundleDest 'PackageContents.xml') -Force
try {
    Copy-Item -Path $srcDll -Destination (Join-Path $contentsDest 'Civil3DMcpBridge.dll') -Force
} catch {
    Write-Host "[ERROR] Could not copy Civil3DMcpBridge.dll: $($_.Exception.Message)" -ForegroundColor Red
    Write-Host '        Close Civil 3D completely and try again.' -ForegroundColor Yellow
    exit 1
}
Write-Host "Installed bundle to: $bundleDest" -ForegroundColor Green

Write-Host '=== [3/4] Checking Node.js & Installing MCP dependencies ===' -ForegroundColor Cyan
$nodeCmd = Get-Command node -ErrorAction SilentlyContinue
if (-not $nodeCmd) {
    Write-Host '[ERROR] Node.js 20+ is not installed on this machine.' -ForegroundColor Red
    Write-Host '        Please install the LTS version from https://nodejs.org/ and re-run INSTALL.bat.' -ForegroundColor Yellow
    exit 1
}
$nodeVersionRaw = (& node -v).Trim()
$nodeMajor = 0
if ($nodeVersionRaw -match '^v(\d+)') {
    $nodeMajor = [int]$Matches[1]
}
if ($nodeMajor -lt 20) {
    Write-Host "[ERROR] Node.js $nodeVersionRaw detected, but Node.js 20+ is required." -ForegroundColor Red
    Write-Host '        Please upgrade from https://nodejs.org/ and re-run INSTALL.bat.' -ForegroundColor Yellow
    exit 1
}
Write-Host "Detected Node.js $nodeVersionRaw" -ForegroundColor Green

$npmCmd = (Get-Command npm.cmd -ErrorAction SilentlyContinue).Source
if (-not $npmCmd) {
    $fallbackNpm = 'C:\Program Files\nodejs\npm.cmd'
    if (Test-Path $fallbackNpm) {
        $npmCmd = $fallbackNpm
    } else {
        Write-Host '[ERROR] npm.cmd was not found. Reinstall Node.js LTS from https://nodejs.org/.' -ForegroundColor Red
        exit 1
    }
}

Push-Location $mcpDir
try {
    if (Test-Path (Join-Path $mcpDir 'package-lock.json')) {
        & $npmCmd ci --omit=dev --no-audit --no-fund
    } else {
        & $npmCmd install --omit=dev --no-audit --no-fund
    }
    if ($LASTEXITCODE -ne 0) {
        Write-Host "[ERROR] npm install failed with exit code $LASTEXITCODE." -ForegroundColor Red
        exit $LASTEXITCODE
    }
} finally {
    Pop-Location
}

Write-Host '=== [4/4] Generating Ready-to-Paste MCP Configuration ===' -ForegroundColor Cyan
$serverJsPath = Join-Path $mcpDir 'server.js'
$configObj = [ordered]@{
    mcpServers = [ordered]@{
        civil3d = [ordered]@{
            command = 'node'
            args    = @($serverJsPath)
        }
    }
}
$configOutPath = Join-Path $rootDir 'READY_TO_PASTE_MCP_CONFIG.json'
$configJson = $configObj | ConvertTo-Json -Depth 5
[System.IO.File]::WriteAllText($configOutPath, $configJson + [Environment]::NewLine, (New-Object System.Text.UTF8Encoding($false)))

Write-Host ''
Write-Host '================================================================' -ForegroundColor Green
Write-Host ' DONE! Civil 3D MCP Server is installed and ready to use.' -ForegroundColor Green
Write-Host '================================================================' -ForegroundColor Green
Write-Host ''
Write-Host '1. Claude Code (one-line command):' -ForegroundColor White
Write-Host "   claude mcp add civil3d -- node `"$serverJsPath`"" -ForegroundColor Yellow
Write-Host ''
Write-Host '2. Claude Desktop / Cursor config written to:' -ForegroundColor White
Write-Host "   $configOutPath" -ForegroundColor Yellow
Write-Host ''
Write-Host '3. Verify inside Civil 3D (2022-2024):' -ForegroundColor White
Write-Host '   Open Civil 3D -> type MCPSTATUS in the command line.' -ForegroundColor Yellow
Write-Host '   Expected port: 127.0.0.1:18765 (coexists with AutoCAD on 18766).' -ForegroundColor Gray
Write-Host '   Toggle the floating ModelSpace HUD anytime with MCPHUD.' -ForegroundColor Gray
Write-Host ''
