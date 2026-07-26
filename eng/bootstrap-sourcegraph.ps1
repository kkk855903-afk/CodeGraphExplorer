[CmdletBinding()]
param(
    [string] $SourceGraphRoot
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$lock = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'sourcegraph.lock.json') -Raw |
    ConvertFrom-Json

if ([string]::IsNullOrWhiteSpace($SourceGraphRoot)) {
    $SourceGraphRoot = $env:SOURCEGRAPH_MCP_REPO_ROOT
}
if ([string]::IsNullOrWhiteSpace($SourceGraphRoot)) {
    $SourceGraphRoot = Join-Path (Split-Path -Parent $repositoryRoot) 'DevBitsLab.Mcp.SourceGraph'
}
$SourceGraphRoot = [IO.Path]::GetFullPath($SourceGraphRoot)

if (-not (Test-Path -LiteralPath $SourceGraphRoot)) {
    git clone $lock.repository $SourceGraphRoot
    if ($LASTEXITCODE -ne 0) {
        throw 'Cloning the pinned SourceGraph repository failed.'
    }
}

if (-not (Test-Path -LiteralPath (Join-Path $SourceGraphRoot '.git'))) {
    throw "SourceGraphRoot is not a Git checkout: $SourceGraphRoot"
}

$remote = (& git -C $SourceGraphRoot remote get-url origin | Out-String).Trim()
if ($LASTEXITCODE -ne 0 -or
    -not ($remote -match 'kkk855903-afk/DevBitsLab\.Mcp\.SourceGraph(?:\.git)?$')) {
    throw "Unexpected SourceGraph origin: $remote"
}

$status = (& git -C $SourceGraphRoot status --porcelain | Out-String).Trim()
if (-not [string]::IsNullOrEmpty($status)) {
    throw "The SourceGraph checkout is dirty; refusing to change it: $SourceGraphRoot"
}

$head = (& git -C $SourceGraphRoot rev-parse HEAD | Out-String).Trim()
if ($head -ne $lock.commit) {
    git -C $SourceGraphRoot fetch origin $lock.commit
    if ($LASTEXITCODE -ne 0) {
        throw "Fetching pinned SourceGraph commit $($lock.commit) failed."
    }
    git -C $SourceGraphRoot checkout --detach $lock.commit
    if ($LASTEXITCODE -ne 0) {
        throw "Checking out pinned SourceGraph commit $($lock.commit) failed."
    }
}

Write-Output $SourceGraphRoot
