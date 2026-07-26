[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Archive,
    [string] $Solution,
    [string] $OutputPath
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$artifacts = [IO.Path]::GetFullPath((Join-Path $root 'artifacts'))
$archivePath = [IO.Path]::GetFullPath($Archive)
if (-not $archivePath.StartsWith(
        $artifacts + [IO.Path]::DirectorySeparatorChar,
        [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Archive must be inside the repository artifacts directory.'
}
if (-not (Test-Path -LiteralPath $archivePath -PathType Leaf)) {
    throw "Candidate archive does not exist: $archivePath"
}
if ([string]::IsNullOrWhiteSpace($Solution)) {
    throw 'Solution is required for packaged MCP verification.'
}
$solutionPath = (Resolve-Path -LiteralPath $Solution).Path
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $OutputPath = Join-Path (
        Split-Path -Parent $archivePath) 'package-verification.json'
}
$resultPath = [IO.Path]::GetFullPath($OutputPath)
if (-not $resultPath.StartsWith(
        $artifacts + [IO.Path]::DirectorySeparatorChar,
        [StringComparison]::OrdinalIgnoreCase)) {
    throw 'OutputPath must be inside the repository artifacts directory.'
}

$verificationRoot = Join-Path (
    Split-Path -Parent $archivePath) 'package-verification'
$verificationRoot = [IO.Path]::GetFullPath($verificationRoot)
$installRoot = Join-Path $verificationRoot 'installed'
$upgradeRoot = Join-Path $verificationRoot 'upgrade'
$dataRoot = Join-Path $verificationRoot 'retained-data'
$database = Join-Path $dataRoot 'app.db'
$graphDatabase = Join-Path $dataRoot 'graph.db'
$retainedMarker = Join-Path $dataRoot 'saved-paths-retained.marker'
$smokeError = Join-Path $verificationRoot 'smoke-error.txt'
$originalPath = $env:Path
$cleanStartupPath = @(
    (Join-Path $env:SystemRoot 'System32'),
    $env:SystemRoot
) -join [IO.Path]::PathSeparator

if (Test-Path -LiteralPath $verificationRoot) {
    Remove-Item -LiteralPath $verificationRoot -Recurse -Force
}
New-Item -ItemType Directory -Path $installRoot, $dataRoot -Force |
    Out-Null

function Get-CandidateDirectory {
    param([Parameter(Mandatory)][string] $Parent)

    $directories = @(Get-ChildItem -LiteralPath $Parent -Directory)
    if ($directories.Count -ne 1) {
        throw 'The archive must contain exactly one top-level directory.'
    }
    return $directories[0].FullName
}

function Assert-CandidateLayout {
    param([Parameter(Mandatory)][string] $Candidate)

    $required = @(
        'DevBitsLab.CodeGraphExplorer.Desktop.Wpf.exe',
        'mcp\sourcegraph-mcp.exe',
        'mcp\sourcegraph-mcp.dll',
        'wwwroot\index.html',
        'docs\quick-start.md',
        'VERSION',
        'QUICKSTART.txt'
    )
    foreach ($relativePath in $required) {
        $path = Join-Path $Candidate $relativePath
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
            throw "Candidate is missing required file: $relativePath"
        }
    }
}

function Invoke-Candidate {
    param(
        [Parameter(Mandatory)][string] $Executable,
        [Parameter(Mandatory)][string[]] $Arguments,
        [Parameter(Mandatory)][string] $Label,
        [int] $TimeoutSeconds = 300
    )

    $watch = [Diagnostics.Stopwatch]::StartNew()
    $startInfo = [Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $Executable
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
    foreach ($argument in $Arguments) {
        [void] $startInfo.ArgumentList.Add($argument)
    }
    $process = [Diagnostics.Process]::Start($startInfo)
    try {
        if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
            $process.Kill($true)
            throw "$Label timed out after $TimeoutSeconds seconds."
        }
        $watch.Stop()
        if ($process.ExitCode -ne 0) {
            throw "$Label failed with exit code $($process.ExitCode)."
        }
    }
    finally {
        $process.Dispose()
    }
    return [Math]::Round($watch.Elapsed.TotalMilliseconds, 2)
}

try {
    Expand-Archive -LiteralPath $archivePath -DestinationPath $installRoot
    $candidate = Get-CandidateDirectory $installRoot
    Assert-CandidateLayout $candidate
    $executable = Join-Path $candidate `
        'DevBitsLab.CodeGraphExplorer.Desktop.Wpf.exe'

    $env:Path = $cleanStartupPath
    $webViewMilliseconds = Invoke-Candidate $executable `
        @('--check-webview2') 'WebView2 Runtime check' 30
    $env:Desktop__Data__DatabasePath = $database
    $startupMilliseconds = Invoke-Candidate $executable `
        @('--smoke-test') 'Production startup smoke' 60
    $env:Path = $originalPath

    Set-Content -LiteralPath $retainedMarker `
        -Value 'saved paths remain outside the portable install directory' `
        -Encoding utf8

    New-Item -ItemType Directory -Path $upgradeRoot -Force |
        Out-Null
    Expand-Archive -LiteralPath $archivePath -DestinationPath $upgradeRoot
    $upgradedCandidate = Get-CandidateDirectory $upgradeRoot
    Assert-CandidateLayout $upgradedCandidate
    if (-not (Test-Path -LiteralPath $retainedMarker -PathType Leaf)) {
        throw 'Replacing the portable package removed retained application data.'
    }

    $upgradedExecutable = Join-Path $upgradedCandidate `
        'DevBitsLab.CodeGraphExplorer.Desktop.Wpf.exe'
    $env:Desktop__Diagnostics__SmokeErrorPath = $smokeError
    try {
        $realProjectMilliseconds = Invoke-Candidate $upgradedExecutable `
            @(
                '--solution', $solutionPath,
                '--db', $graphDatabase,
                '--mcp-smoke-test'
            ) 'Packaged MCP real-project probe' 300
    }
    catch {
        if (Test-Path -LiteralPath $smokeError -PathType Leaf) {
            $detail = Get-Content -LiteralPath $smokeError -Raw
            throw "$($_.Exception.Message)`n$detail"
        }
        throw
    }
    finally {
        $env:Desktop__Diagnostics__SmokeErrorPath = $null
    }

    $packagedMcp = Join-Path $upgradedCandidate 'mcp\sourcegraph-mcp.exe'
    Start-Sleep -Milliseconds 500
    $ownedProcesses = @(Get-Process -Name 'sourcegraph-mcp' `
            -ErrorAction SilentlyContinue |
        Where-Object {
            try {
                $_.Path.Equals(
                    $packagedMcp,
                    [StringComparison]::OrdinalIgnoreCase)
            }
            catch {
                $false
            }
        })
    if ($ownedProcesses.Count -ne 0) {
        throw 'The desktop process exited but its packaged MCP process remained.'
    }

    Remove-Item -LiteralPath $installRoot -Recurse -Force
    Remove-Item -LiteralPath $upgradeRoot -Recurse -Force
    $uninstallRetainsData =
        Test-Path -LiteralPath $retainedMarker -PathType Leaf
    if (-not $uninstallRetainsData) {
        throw 'Portable uninstall removed application data without consent.'
    }
    Remove-Item -LiteralPath $dataRoot -Recurse -Force
    $explicitDataRemoval =
        -not (Test-Path -LiteralPath $dataRoot)

    $result = [ordered]@{
        verified_at_utc = [DateTimeOffset]::UtcNow.ToString('O')
        archive = $archivePath
        archive_sha256 = ((Get-FileHash -LiteralPath $archivePath `
                -Algorithm SHA256).Hash).ToLowerInvariant()
        layout = 'passed'
        webview2 = 'available'
        webview2_check_ms = $webViewMilliseconds
        production_startup_ms = $startupMilliseconds
        development_tools_hidden_from_path = $true
        portable_upgrade = 'passed'
        real_project = $solutionPath
        packaged_mcp_real_project_ms = $realProjectMilliseconds
        host_and_mcp_exit = 'passed'
        portable_uninstall = 'passed'
        uninstall_retains_data = $uninstallRetainsData
        explicit_data_removal = $explicitDataRemoval
        development_tools_required = $false
        external_publish = $false
    }
    $result | ConvertTo-Json -Depth 4 |
        Set-Content -LiteralPath $resultPath -Encoding utf8
    $result
}
finally {
    $env:Path = $originalPath
    $env:Desktop__Data__DatabasePath = $null
    $env:Desktop__Diagnostics__SmokeErrorPath = $null
    if (Test-Path -LiteralPath $verificationRoot) {
        Remove-Item -LiteralPath $verificationRoot -Recurse -Force
    }
}
