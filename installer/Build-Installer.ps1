<#
.SYNOPSIS
    Builds the BIM Issue Manager add-in and packages it into a single setup executable.

.DESCRIPTION
    Stages the add-in output, embeds it as payload.zip into the setup program and
    compiles installer/BIMIssueManagerSetup.cs with the .NET Framework C# compiler.
    The resulting setup can install, upgrade and uninstall the Navisworks add-in.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\installer\Build-Installer.ps1
#>
[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [switch]$SkipBuild,
    [switch]$KeepStaging,
    [switch]$IncludeRevit
)

$ErrorActionPreference = 'Stop'
$installerRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Split-Path -Parent $installerRoot
$stagingRoot = Join-Path $installerRoot 'staging'
$appDir = Join-Path $stagingRoot 'app'
$objDir = Join-Path $installerRoot 'obj'
$outputDir = Join-Path $installerRoot 'output'
$payloadPath = Join-Path $stagingRoot 'payload.zip'

Write-Host "BIM Issue Manager - build installer" -ForegroundColor Cyan

if (-not $SkipBuild) {
    if (Test-Path $appDir) { Remove-Item $appDir -Recurse -Force }
    New-Item -ItemType Directory -Path $appDir -Force | Out-Null
    Write-Host "Building add-in ($Configuration)..." -ForegroundColor DarkGray
    & dotnet build (Join-Path $repoRoot 'BIMIssueManager.AddIn.csproj') `
        --configuration $Configuration `
        --output $appDir
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed with exit code $LASTEXITCODE." }
}

$addInDll = Join-Path $appDir 'BIMIssueManager.AddIn.dll'
if (-not (Test-Path $addInDll)) { throw "Add-in output was not found at $addInDll." }
$version = (Get-Item $addInDll).VersionInfo.FileVersion
if ([string]::IsNullOrWhiteSpace($version)) { $version = '1.0.0.0' }
$assemblyVersion = $version
if ($version.Split('.').Count -lt 4) {
    $assemblyVersion = ($version.Split('.') + @('0','0','0'))[0..3] -join '.'
}
Write-Host "Add-in version: $version" -ForegroundColor DarkGray

New-Item -ItemType Directory -Path $stagingRoot, $objDir, $outputDir -Force | Out-Null
if (Test-Path $payloadPath) { Remove-Item $payloadPath -Force }

Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory(
    $appDir,
    $payloadPath,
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

Write-Host "Compiling setup executable..." -ForegroundColor DarkGray
$arguments = @(
    '/nologo',
    '/target:winexe',
    '/platform:anycpu',
    '/optimize+',
    ('/out:' + $setupExe),
    ('/resource:' + $payloadPath + ',payload.zip'),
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
}

$hash = (Get-FileHash $setupExe -Algorithm SHA256).Hash
$sizeMb = [math]::Round((Get-Item $setupExe).Length / 1MB, 2)
Write-Host ''
Write-Host "Setup created: $setupExe" -ForegroundColor Green
Write-Host "  Version : $version"
Write-Host "  Size    : $sizeMb MB"
Write-Host "  SHA256  : $hash"
Write-Host ''
Write-Host 'Usage:' -ForegroundColor Cyan
Write-Host '  BIMIssueManager-Setup.exe                     (interactive)'
Write-Host '  BIMIssueManager-Setup.exe --silent            (install quietly)'
Write-Host '  BIMIssueManager-Setup.exe --uninstall         (uninstall quietly)'
Write-Host '  BIMIssueManager-Setup.exe --extract=<folder>  (payload only)'

if ($IncludeRevit) {
    Write-Host ''
    & (Join-Path $installerRoot 'Build-RevitInstaller.ps1') `
        -Configuration $Configuration `
        -SkipBuild:$SkipBuild `
        -KeepStaging:$KeepStaging
    if ($LASTEXITCODE -ne 0) { throw "Revit installer build failed with exit code $LASTEXITCODE." }
}
