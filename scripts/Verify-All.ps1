param(
    [switch]$SkipDesktop,
    [switch]$SkipWeb,
    [switch]$IncludeWebBuild,
    [string]$NavisworksDir
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot

function Invoke-Step {
    param(
        [string]$Label,
        [scriptblock]$Action
    )
    Write-Host ""
    Write-Host "=== $Label ===" -ForegroundColor Cyan
    & $Action
    if ($LASTEXITCODE -ne 0) {
        throw "Step failed ($LASTEXITCODE): $Label"
    }
}

Push-Location $RepoRoot
try {
    if (-not $SkipDesktop) {
        $resolvedNavisDir = $NavisworksDir
        if ([string]::IsNullOrWhiteSpace($resolvedNavisDir)) {
            $candidates = @(
                "C:\Program Files\Autodesk\Navisworks Manage 2027",
                "C:\Program Files\Autodesk\Navisworks Manage 2026",
                "C:\Program Files\Autodesk\Navisworks Manage 2025"
            )
            foreach ($cand in $candidates) {
                if (Test-Path (Join-Path $cand "Autodesk.Navisworks.Api.dll")) {
                    $resolvedNavisDir = $cand
                    break
                }
            }
        }
        if ([string]::IsNullOrWhiteSpace($resolvedNavisDir) -or -not (Test-Path $resolvedNavisDir)) {
            throw "Navisworks Manage installation folder not found. Pass -NavisworksDir explicitly."
        }

        Invoke-Step "Build Navisworks Add-in (Release)" {
            dotnet build .\BIMIssueManager.AddIn.csproj -c Release
        }

        Invoke-Step "Build Revit Add-in (Release)" {
            dotnet build .\Revit\BIMIssueManager.Revit.csproj -c Release
        }

        Invoke-Step "Build Desktop Regression Tests (Release)" {
            dotnet build .\tests\BIMIssueManager.RegressionTests\BIMIssueManager.RegressionTests.csproj -c Release
        }

        $testExe = Join-Path $RepoRoot "tests\BIMIssueManager.RegressionTests\bin\Release\net48\BIMIssueManager.RegressionTests.exe"
        $savedPath = $env:PATH
        $env:PATH = "$resolvedNavisDir;$savedPath"
        try {
            foreach ($suite in @("pure", "sqlite", "files", "process")) {
                Invoke-Step "Desktop Regression Suite: $suite" {
                    & $testExe $suite
                }
            }
        }
        finally {
            $env:PATH = $savedPath
        }
    }

    if (-not $SkipWeb) {
        Push-Location (Join-Path $RepoRoot "web-portal")
        try {
            Invoke-Step "Web Portal TypeScript Typecheck" {
                npm.cmd run typecheck
            }

            Invoke-Step "Web Portal Test Suites (npm test)" {
                npm.cmd test
            }

            if ($IncludeWebBuild) {
                Invoke-Step "Web Portal Next.js Production Build" {
                    npm.cmd run build
                }
            }
        }
        finally {
            Pop-Location
        }
    }

    Write-Host ""
    Write-Host "ALL VERIFICATION STEPS PASSED." -ForegroundColor Green
}
finally {
    Pop-Location
}
