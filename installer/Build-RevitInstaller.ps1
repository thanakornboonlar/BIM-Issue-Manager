<#
.SYNOPSIS
    Builds the BIM Issue Manager Revit add-in and packages it into a standalone setup executable.

.DESCRIPTION
    Stages only the required Revit add-in binaries (BIMIssueManager.Revit.dll, System.Data.SQLite.dll,
    SQLite.Interop.dll, x64\SQLite.Interop.dll, and BIMIssueManager.Revit.addin) into revit-payload.zip
    and compiles installer/BIMIssueManagerRevitSetup.cs with the .NET Framework C# compiler.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\installer\Build-RevitInstaller.ps1
#>
[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [string]$RevitTargetFramework = 'net10.0-windows',
    [switch]$SkipBuild,
    [switch]$KeepStaging
)

$ErrorActionPreference = 'Stop'
$installerRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Split-Path -Parent $installerRoot
$stagingRoot = Join-Path $installerRoot 'staging'
$revitBuildDir = Join-Path $stagingRoot 'revit'
$revitPackageDir = Join-Path $stagingRoot 'revit-package'
$objDir = Join-Path $installerRoot 'obj'
$outputDir = Join-Path $installerRoot 'output'
$payloadPath = Join-Path $stagingRoot 'revit-payload.zip'

Write-Host "BIM Issue Manager (Revit) - build installer" -ForegroundColor Cyan

if (-not $SkipBuild) {
    if (Test-Path $revitBuildDir) { Remove-Item $revitBuildDir -Recurse -Force }
    New-Item -ItemType Directory -Path $revitBuildDir -Force | Out-Null
    Write-Host "Building Revit add-in ($Configuration, $RevitTargetFramework)..." -ForegroundColor DarkGray
    & dotnet build (Join-Path $repoRoot 'Revit\BIMIssueManager.Revit.csproj') `
        --configuration $Configuration `
        --no-restore `
        -p:NuGetAudit=false `
        -p:RevitTargetFramework=$RevitTargetFramework `
        --output $revitBuildDir
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed with exit code $LASTEXITCODE." }
}

$addInDll = Join-Path $revitBuildDir 'BIMIssueManager.Revit.dll'
if (-not (Test-Path $addInDll)) { throw "Revit add-in output was not found at $addInDll." }
$version = (Get-Item $addInDll).VersionInfo.FileVersion
if ([string]::IsNullOrWhiteSpace($version)) { $version = '1.0.0.0' }
$assemblyVersion = $version
if ($version.Split('.').Count -lt 4) {
    $assemblyVersion = ($version.Split('.') + @('0','0','0'))[0..3] -join '.'
}
Write-Host "Revit add-in version: $version" -ForegroundColor DarkGray

if (Test-Path $revitPackageDir) { Remove-Item $revitPackageDir -Recurse -Force }
New-Item -ItemType Directory -Path $stagingRoot, $revitPackageDir, (Join-Path $revitPackageDir 'x64'), $objDir, $outputDir -Force | Out-Null

$requiredRootFiles = @(
    'BIMIssueManager.Revit.addin',
    'BIMIssueManager.Revit.dll',
    'System.Data.SQLite.dll',
    'SQLite.Interop.dll'
)
foreach ($fileName in $requiredRootFiles) {
    $src = Join-Path $revitBuildDir $fileName
    if (-not (Test-Path $src)) {
        throw "Required Revit add-in file missing from staging: $src"
    }
    Copy-Item $src (Join-Path $revitPackageDir $fileName) -Force
}

$pdbPath = Join-Path $revitBuildDir 'BIMIssueManager.Revit.pdb'
if (Test-Path $pdbPath) {
    Copy-Item $pdbPath (Join-Path $revitPackageDir 'BIMIssueManager.Revit.pdb') -Force
}

$x64InteropSrc = Join-Path $revitBuildDir 'x64\SQLite.Interop.dll'
if (Test-Path $x64InteropSrc) {
    Copy-Item $x64InteropSrc (Join-Path $revitPackageDir 'x64\SQLite.Interop.dll') -Force
}
else {
    Copy-Item (Join-Path $revitBuildDir 'SQLite.Interop.dll') (Join-Path $revitPackageDir 'x64\SQLite.Interop.dll') -Force
}

if (Test-Path $payloadPath) { Remove-Item $payloadPath -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory(
    $revitPackageDir,
    $payloadPath,
    [System.IO.Compression.CompressionLevel]::Optimal,
    $false)

$versionFile = Join-Path $objDir 'SetupRevitVersion.cs'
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

$setupExe = Join-Path $outputDir ("BIMIssueManager-Revit-Setup-{0}.exe" -f $version)
$setupLatest = Join-Path $outputDir 'BIMIssueManager-Revit-Setup.exe'
$frameworkDir = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
$references = @(
    (Join-Path $frameworkDir 'System.dll'),
    (Join-Path $frameworkDir 'System.Core.dll'),
    (Join-Path $frameworkDir 'System.Drawing.dll'),
    (Join-Path $frameworkDir 'System.Windows.Forms.dll'),
    (Join-Path $frameworkDir 'System.IO.Compression.dll'),
    (Join-Path $frameworkDir 'System.IO.Compression.FileSystem.dll')
) | ForEach-Object { '/reference:' + $_ }

Write-Host "Compiling Revit setup executable..." -ForegroundColor DarkGray
$arguments = @(
    '/nologo',
    '/target:winexe',
    '/platform:anycpu',
    '/optimize+',
    ('/out:' + $setupExe),
    ('/resource:' + $payloadPath + ',payload.zip'),
    ('/win32icon:' + (Join-Path $installerRoot 'BIMIssueManager.ico')),
    ('/win32manifest:' + (Join-Path $installerRoot 'revit.manifest'))
) + $references + @(
    (Join-Path $installerRoot 'BIMIssueManagerRevitSetup.cs'),
    $versionFile
)
$iconPath = Join-Path $installerRoot 'BIMIssueManager.ico'
if (-not (Test-Path $iconPath)) {
    $arguments = $arguments | Where-Object { $_ -notlike '/win32icon:*' }
}

& $csc $arguments
if ($LASTEXITCODE -ne 0) { throw "Revit setup compilation failed with exit code $LASTEXITCODE." }
Copy-Item $setupExe $setupLatest -Force

if (-not $KeepStaging) {
    Remove-Item $payloadPath -Force -ErrorAction SilentlyContinue
    Remove-Item $revitPackageDir -Recurse -Force -ErrorAction SilentlyContinue
}

$hash = (Get-FileHash $setupExe -Algorithm SHA256).Hash
$sizeMb = [math]::Round((Get-Item $setupExe).Length / 1MB, 2)
Write-Host ''
Write-Host "Revit Setup created: $setupExe" -ForegroundColor Green
Write-Host "  Version : $version"
Write-Host "  Size    : $sizeMb MB"
Write-Host "  SHA256  : $hash"
Write-Host ''
Write-Host 'Usage:' -ForegroundColor Cyan
Write-Host '  BIMIssueManager-Revit-Setup.exe                       (interactive)'
Write-Host '  BIMIssueManager-Revit-Setup.exe --silent              (install quietly for detected Revit year)'
Write-Host '  BIMIssueManager-Revit-Setup.exe --per-user            (install to %APPDATA% without admin)'
Write-Host '  BIMIssueManager-Revit-Setup.exe --uninstall           (uninstall quietly)'
Write-Host '  BIMIssueManager-Revit-Setup.exe --extract=<folder>    (payload only)'
