[CmdletBinding()]
param(
    [string] $SourceGraphRoot
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
if ([string]::IsNullOrWhiteSpace($SourceGraphRoot)) {
    $SourceGraphRoot = $env:SOURCEGRAPH_MCP_REPO_ROOT
}
if ([string]::IsNullOrWhiteSpace($SourceGraphRoot)) {
    $SourceGraphRoot = Join-Path `
        (Split-Path -Parent $root) `
        'DevBitsLab.Mcp.SourceGraph'
}
$SourceGraphRoot = [IO.Path]::GetFullPath($SourceGraphRoot)
$measurements = [ordered]@{}
$budgets = [ordered]@{
    locator_contract_process_ms = 3000
    path_domain_process_ms = 3000
    desktop_real_mcp_process_ms = 20000
    graph_150_node_jsdom_process_ms = 6000
}

function Measure-Gate {
    param(
        [Parameter(Mandatory)]
        [string] $Name,
        [Parameter(Mandatory)]
        [scriptblock] $Command
    )

    $watch = [Diagnostics.Stopwatch]::StartNew()
    & $Command | Out-Host
    $watch.Stop()
    if ($LASTEXITCODE -ne 0) {
        throw "$Name failed with exit code $LASTEXITCODE."
    }
    $measurements[$Name] = [Math]::Round(
        $watch.Elapsed.TotalMilliseconds,
        2)
    if ($measurements[$Name] -gt $budgets[$Name]) {
        throw "$Name exceeded its calibrated process budget of $($budgets[$Name]) ms."
    }
}

Push-Location $root
$previousSourceGraphRoot = $env:SOURCEGRAPH_MCP_REPO_ROOT
$env:SOURCEGRAPH_MCP_REPO_ROOT = $SourceGraphRoot
try {
    Measure-Gate 'locator_contract_process_ms' {
        dotnet test `
            tests/DevBitsLab.CodeGraphExplorer.Application.Tests `
            -c Release --no-build --no-restore `
            --filter 'FullyQualifiedName~StructuredMcpQueryServicesTests'
    }
    Measure-Gate 'path_domain_process_ms' {
        dotnet test `
            tests/DevBitsLab.CodeGraphExplorer.Application.Tests `
            -c Release --no-build --no-restore `
            --filter 'FullyQualifiedName~PathDomainTests'
    }
    Measure-Gate 'desktop_real_mcp_process_ms' {
        dotnet test `
            tests/DevBitsLab.CodeGraphExplorer.E2ETests `
            -c Release --no-build --no-restore
    }
    Push-Location src/DevBitsLab.CodeGraphExplorer.Web
    try {
        Measure-Gate 'graph_150_node_jsdom_process_ms' {
            npm run test -- --run PathVisualization.test.tsx
        }
    }
    finally {
        Pop-Location
    }
}
finally {
    $env:SOURCEGRAPH_MCP_REPO_ROOT = $previousSourceGraphRoot
    Pop-Location
}

[ordered]@{
    measured_at_utc = [DateTimeOffset]::UtcNow.ToString('O')
    machine = $env:COMPUTERNAME
    note = 'Process-level calibration includes runner startup; it is not UI-only latency.'
    measurements = $measurements
    budgets = $budgets
} | ConvertTo-Json -Depth 4
