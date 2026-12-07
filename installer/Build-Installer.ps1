<#
.SYNOPSIS
    Builds the unified BIM Issue Manager add-in installer (Navisworks + Revit) and packages setup executables.

.DESCRIPTION
    Stages Navisworks add-in output (payload.zip) and Revit add-in output (revit-payload.zip),
    embeds both payloads into the unified setup executable (BIMIssueManager-Setup-{version}.exe),
    and optionally builds the standalone Revit-only setup executable when -IncludeRevit is specified.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\installer\Build-Installer.ps1
#>
[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [string]$RevitTargetFramework = 'net10.0-windows',
    [switch]$SkipBuild,
    [switch]$KeepStaging,
    [switch]$IncludeRevit
)

$ErrorActionPreference = 'Stop'
$installerRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Split-Path -Parent $installerRoot
$stagingRoot = Join-Path $installerRoot 'staging'
$appDir = Join-Path $stagingRoot 'app'
$revitBuildDir = Join-Path $stagingRoot 'revit'
$revitPackageDir = Join-Path $stagingRoot 'revit-package'
$objDir = Join-Path $installerRoot 'obj'
$outputDir = Join-Path $installerRoot 'output'
$payloadPath = Join-Path $stagingRoot 'payload.zip'
$revitPayloadPath = Join-Path $stagingRoot 'revit-payload.zip'

Write-Host "BIM Issue Manager - build installer" -ForegroundColor Cyan

if (-not $SkipBuild) {
    if (Test-Path $appDir) { Remove-Item $appDir -Recurse -Force }
    New-Item -ItemType Directory -Path $appDir -Force | Out-Null
    Write-Host "Building Navisworks add-in ($Configuration)..." -ForegroundColor DarkGray
    & dotnet build (Join-Path $repoRoot 'BIMIssueManager.AddIn.csproj') `
        --configuration $Configuration `
        --no-restore `
        -p:NuGetAudit=false `
        --output $appDir
    if ($LASTEXITCODE -ne 0) { throw "Navisworks dotnet build failed with exit code $LASTEXITCODE." }

    if (Test-Path $revitBuildDir) { Remove-Item $revitBuildDir -Recurse -Force }
    New-Item -ItemType Directory -Path $revitBuildDir -Force | Out-Null
    Write-Host "Building Revit add-in ($Configuration, $RevitTargetFramework)..." -ForegroundColor DarkGray
    & dotnet build (Join-Path $repoRoot 'Revit\BIMIssueManager.Revit.csproj') `
        --configuration $Configuration `
        --no-restore `
        -p:NuGetAudit=false `
        -p:RevitTargetFramework=$RevitTargetFramework `
        --output $revitBuildDir
    if ($LASTEXITCODE -ne 0) { throw "Revit dotnet build failed with exit code $LASTEXITCODE." }
}

$addInDll = Join-Path $appDir 'BIMIssueManager.AddIn.dll'
if (-not (Test-Path $addInDll)) { throw "Navisworks add-in output was not found at $addInDll." }
$version = (Get-Item $addInDll).VersionInfo.FileVersion
if ([string]::IsNullOrWhiteSpace($version)) { $version = '1.0.0.0' }
$assemblyVersion = $version
if ($version.Split('.').Count -lt 4) {
    $assemblyVersion = ($version.Split('.') + @('0','0','0'))[0..3] -join '.'
}
Write-Host "Add-in version: $version" -ForegroundColor DarkGray

$revitDll = Join-Path $revitBuildDir 'BIMIssueManager.Revit.dll'
if (-not (Test-Path $revitDll)) { throw "Revit add-in output was not found at $revitDll. Run without -SkipBuild first." }

New-Item -ItemType Directory -Path $stagingRoot, $revitPackageDir, (Join-Path $revitPackageDir 'x64'), $objDir, $outputDir -Force | Out-Null
if (Test-Path $payloadPath) { Remove-Item $payloadPath -Force }
if (Test-Path $revitPayloadPath) { Remove-Item $revitPayloadPath -Force }

if (Test-Path $revitPackageDir) { Remove-Item $revitPackageDir -Recurse -Force }
New-Item -ItemType Directory -Path $revitPackageDir, (Join-Path $revitPackageDir 'x64') -Force | Out-Null
foreach ($fileName in @('BIMIssueManager.Revit.addin', 'BIMIssueManager.Revit.dll', 'System.Data.SQLite.dll', 'SQLite.Interop.dll')) {
    $src = Join-Path $revitBuildDir $fileName
    if (-not (Test-Path $src)) { throw "Required Revit add-in file missing: $src" }
    Copy-Item $src (Join-Path $revitPackageDir $fileName) -Force
}
$revitPdb = Join-Path $revitBuildDir 'BIMIssueManager.Revit.pdb'
if (Test-Path $revitPdb) { Copy-Item $revitPdb (Join-Path $revitPackageDir 'BIMIssueManager.Revit.pdb') -Force }
$x64Interop = Join-Path $revitBuildDir 'x64\SQLite.Interop.dll'
if (Test-Path $x64Interop) {
    Copy-Item $x64Interop (Join-Path $revitPackageDir 'x64\SQLite.Interop.dll') -Force
}
else {
    Copy-Item (Join-Path $revitBuildDir 'SQLite.Interop.dll') (Join-Path $revitPackageDir 'x64\SQLite.Interop.dll') -Force
}

Set-Content -Path (Join-Path $revitPackageDir 'revit-runtime.txt') -Value ("tfm={0}" -f $RevitTargetFramework) -Encoding ASCII
$revit2025Api = 'C:\Program Files\Autodesk\Revit 2025\RevitAPI.dll'
if (-not $SkipBuild -and $RevitTargetFramework.StartsWith('net10.0') -and (Test-Path $revit2025Api)) {
    $revitNet8Dir = Join-Path $stagingRoot 'revit-net8'
    if (Test-Path $revitNet8Dir) { Remove-Item $revitNet8Dir -Recurse -Force }
    New-Item -ItemType Directory -Path $revitNet8Dir -Force | Out-Null
    Write-Host "Building Revit add-in (.NET 8 compatibility payload for Revit 2025)..." -ForegroundColor DarkGray
    & dotnet build (Join-Path $repoRoot 'Revit\BIMIssueManager.Revit.csproj') `
        --configuration $Configuration `
        --no-restore `
        -p:NuGetAudit=false `
        -p:RevitTargetFramework=net8.0-windows `
        -p:RevitApiDir=(Split-Path -Parent $revit2025Api) `
        --output $revitNet8Dir
    if ($LASTEXITCODE -eq 0 -and (Test-Path (Join-Path $revitNet8Dir 'BIMIssueManager.Revit.dll'))) {
        $net8PkgDir = Join-Path $revitPackageDir 'net8'
        New-Item -ItemType Directory -Path $net8PkgDir -Force | Out-Null
        foreach ($fileName in @('BIMIssueManager.Revit.addin', 'BIMIssueManager.Revit.dll', 'System.Data.SQLite.dll', 'SQLite.Interop.dll')) {
            $srcNet8 = Join-Path $revitNet8Dir $fileName
            if (Test-Path $srcNet8) { Copy-Item $srcNet8 (Join-Path $net8PkgDir $fileName) -Force }
        }
    }
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory(
    $appDir,
    $payloadPath,
    [System.IO.Compression.CompressionLevel]::Optimal,
    $false)
[System.IO.Compression.ZipFile]::CreateFromDirectory(
    $revitPackageDir,
    $revitPayloadPath,
    [System.IO.Compression.CompressionLevel]::Optimal,
    $false)

$versionFile = Join-Path $objDir 'SetupVersion.cs'
@"
using System.Reflection;
[assembly: AssemblyVersion("$assemblyVersion")]
[assembly: AssemblyFileVersion("$assemblyVersion")]
[assembly: AssemblyInformationalVersion("$version")]
"@ | Set-Content -Path $versionFile -Encoding UTF8

$csc = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) {
    throw "The .NET Framework C# compiler was not found at $csc."
}

$setupExe = Join-Path $outputDir ("BIMIssueManager-Setup-{0}.exe" -f $version)
$setupLatest = Join-Path $outputDir 'BIMIssueManager-Setup.exe'
$frameworkDir = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
$references = @(
    (Join-Path $frameworkDir 'System.dll'),
    (Join-Path $frameworkDir 'System.Core.dll'),
    (Join-Path $frameworkDir 'System.Drawing.dll'),
    (Join-Path $frameworkDir 'System.Windows.Forms.dll'),
    (Join-Path $frameworkDir 'System.IO.Compression.dll'),
    (Join-Path $frameworkDir 'System.IO.Compression.FileSystem.dll')
) | ForEach-Object { '/reference:' + $_ }

Write-Host "Compiling unified setup executable..." -ForegroundColor DarkGray
$arguments = @(
    '/nologo',
    '/target:winexe',
    '/platform:anycpu',
    '/optimize+',
    ('/out:' + $setupExe),
    ('/resource:' + $payloadPath + ',payload.zip'),
    ('/resource:' + $revitPayloadPath + ',revit-payload.zip'),
    ('/win32icon:' + (Join-Path $repoRoot 'installer\BIMIssueManager.ico')),
    ('/win32manifest:' + (Join-Path $installerRoot 'app.manifest'))
) + $references + @(
    (Join-Path $installerRoot 'BIMIssueManagerSetup.cs'),
    $versionFile
)
$iconPath = Join-Path $installerRoot 'BIMIssueManager.ico'
if (-not (Test-Path $iconPath)) {
    $arguments = $arguments | Where-Object { $_ -notlike '/win32icon:*' }
}

& $csc $arguments
if ($LASTEXITCODE -ne 0) { throw "Setup compilation failed with exit code $LASTEXITCODE." }
Copy-Item $setupExe $setupLatest -Force

if (-not $KeepStaging) {
    Remove-Item $payloadPath -Force -ErrorAction SilentlyContinue
    Remove-Item $revitPayloadPath -Force -ErrorAction SilentlyContinue
    Remove-Item $revitPackageDir -Recurse -Force -ErrorAction SilentlyContinue
}

$hash = (Get-FileHash $setupExe -Algorithm SHA256).Hash
$sizeMb = [math]::Round((Get-Item $setupExe).Length / 1MB, 2)
Write-Host ''
Write-Host "Unified Setup created: $setupExe" -ForegroundColor Green
Write-Host "  Version : $version"
Write-Host "  Size    : $sizeMb MB"
Write-Host "  SHA256  : $hash"
Write-Host ''
Write-Host 'Usage:' -ForegroundColor Cyan
Write-Host '  BIMIssueManager-Setup.exe                       (interactive: Navisworks & Revit)'
Write-Host '  BIMIssueManager-Setup.exe --silent              (install Navisworks quietly)'
Write-Host '  BIMIssueManager-Setup.exe --silent --with-revit (install Navisworks + Revit)'
Write-Host '  BIMIssueManager-Setup.exe --silent --revit-only (install Revit only)'
Write-Host '  BIMIssueManager-Setup.exe --uninstall           (uninstall quietly)'
Write-Host '  BIMIssueManager-Setup.exe --extract=<folder>    (extract payloads only)'

if ($IncludeRevit) {
    Write-Host ''
    & (Join-Path $installerRoot 'Build-RevitInstaller.ps1') `
        -Configuration $Configuration `
        -RevitTargetFramework $RevitTargetFramework `
        -SkipBuild:$true `
        -KeepStaging:$KeepStaging
    if ($LASTEXITCODE -ne 0) { throw "Standalone Revit installer build failed with exit code $LASTEXITCODE." }
}
