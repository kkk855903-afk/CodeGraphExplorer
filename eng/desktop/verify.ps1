[CmdletBinding()]
param(
    [switch] $Full,
    [string] $SourceGraphRoot
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$solutionPath = Join-Path $repositoryRoot 'CodeGraphExplorer.slnx'
if ([string]::IsNullOrWhiteSpace($SourceGraphRoot)) {
    $SourceGraphRoot = $env:SOURCEGRAPH_MCP_REPO_ROOT
}
if ([string]::IsNullOrWhiteSpace($SourceGraphRoot)) {
    $SourceGraphRoot = Join-Path `
        (Split-Path -Parent $repositoryRoot) `
        'DevBitsLab.Mcp.SourceGraph'
}
$SourceGraphRoot = [IO.Path]::GetFullPath($SourceGraphRoot)
if (-not (Test-Path -LiteralPath (Join-Path $SourceGraphRoot `
        'DevBitsLab.Mcp.SourceGraph.slnx'))) {
    throw "SourceGraph repository not found: $SourceGraphRoot"
}
$lock = Get-Content -LiteralPath (Join-Path $repositoryRoot `
    'eng\sourcegraph.lock.json') -Raw | ConvertFrom-Json
$sourceGraphHead = (& git -C $SourceGraphRoot rev-parse HEAD | Out-String).Trim()
if ($sourceGraphHead -ne $lock.commit) {
    throw "SourceGraph HEAD $sourceGraphHead does not match pinned commit $($lock.commit)."
}
$applicationTestProject = Join-Path $repositoryRoot 'tests\DevBitsLab.CodeGraphExplorer.Application.Tests\DevBitsLab.CodeGraphExplorer.Application.Tests.csproj'
$apiTestProject = Join-Path $repositoryRoot 'tests\DevBitsLab.CodeGraphExplorer.Api.Tests\DevBitsLab.CodeGraphExplorer.Api.Tests.csproj'
$e2eTestProject = Join-Path $repositoryRoot 'tests\DevBitsLab.CodeGraphExplorer.E2ETests\DevBitsLab.CodeGraphExplorer.E2ETests.csproj'
$sourceGraphServerProject = Join-Path $SourceGraphRoot 'src\DevBitsLab.Mcp.SourceGraph.Server\DevBitsLab.Mcp.SourceGraph.Server.csproj'
$webRoot = Join-Path $repositoryRoot 'src\DevBitsLab.CodeGraphExplorer.Web'

function Invoke-Checked {
    param(
        [Parameter(Mandatory)]
        [string] $Label,

        [Parameter(Mandatory)]
        [scriptblock] $Command
    )

    Write-Host "==> $Label"
    $stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
    & $Command
    $stopwatch.Stop()
    if ($LASTEXITCODE -ne 0) {
        throw "$Label failed with exit code $LASTEXITCODE."
    }

    Write-Host ("<== {0} passed in {1:N2}s" -f $Label, $stopwatch.Elapsed.TotalSeconds)
}

Push-Location $repositoryRoot
$previousSourceGraphRoot = $env:SOURCEGRAPH_MCP_REPO_ROOT
$env:SOURCEGRAPH_MCP_REPO_ROOT = $SourceGraphRoot
try {
    Invoke-Checked 'locked restore' {
        dotnet restore $solutionPath --locked-mode `
            -p:SourceGraphRepoRoot=$SourceGraphRoot
    }

    Invoke-Checked 'SourceGraph MCP Release build' {
        dotnet build $sourceGraphServerProject -c Release --no-restore `
            --disable-build-servers /m:1
    }

    Invoke-Checked 'Release build' {
        dotnet build $solutionPath -c Release --no-restore --disable-build-servers /m:1
    }

    Invoke-Checked 'Application tests' {
        dotnet test $applicationTestProject -c Release --no-build `
            --disable-build-servers
    }

    Invoke-Checked 'Desktop API contract tests' {
        dotnet test $apiTestProject -c Release --no-build `
            --disable-build-servers
    }

    Invoke-Checked 'Desktop E2E contract tests' {
        dotnet test $e2eTestProject -c Release --no-build `
            --disable-build-servers
    }

    Push-Location $webRoot
    try {
        Invoke-Checked 'frontend locked install' {
            npm ci
        }
        Invoke-Checked 'frontend API contract drift' {
            npm run check:api
        }
        Invoke-Checked 'frontend lint' {
            npm run lint
        }
        Invoke-Checked 'frontend typecheck' {
            npm run typecheck
        }
        Invoke-Checked 'frontend tests' {
            npm run test
        }
        Invoke-Checked 'frontend production build' {
            npm run build
        }
        Invoke-Checked 'frontend vulnerability audit' {
            npm audit --audit-level=high
        }
    }
    finally {
        Pop-Location
    }

    if ($Full) {
        Invoke-Checked 'full solution tests' {
            dotnet test $solutionPath -c Release --no-build --disable-build-servers /m:1
        }
    }

    Invoke-Checked 'transitive vulnerability scan' {
        dotnet package list --project $solutionPath --vulnerable `
            --include-transitive --format json --output-version 1 --no-restore
    }
}
finally {
    $env:SOURCEGRAPH_MCP_REPO_ROOT = $previousSourceGraphRoot
    Pop-Location
}
