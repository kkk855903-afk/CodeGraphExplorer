[CmdletBinding()]
param(
    [string] $Version = '0.1.0-rc.1',
    [string] $RuntimeIdentifier = 'win-x64',
    [string] $OutputRoot,
    [string] $SourceGraphRoot
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$sourceGraphRoot = (& (Join-Path $root 'eng\bootstrap-sourcegraph.ps1') `
    -SourceGraphRoot $SourceGraphRoot | Select-Object -Last 1)
if ([string]::IsNullOrWhiteSpace($sourceGraphRoot)) {
    throw 'The pinned SourceGraph repository could not be resolved.'
}
$sourceGraphRoot = [IO.Path]::GetFullPath($sourceGraphRoot)
if ([string]::IsNullOrWhiteSpace($OutputRoot)) {
    $OutputRoot = Join-Path $root 'artifacts\desktop'
}
$output = [IO.Path]::GetFullPath($OutputRoot)
$allowedRoot = [IO.Path]::GetFullPath((Join-Path $root 'artifacts'))
if (-not $output.StartsWith(
        $allowedRoot + [IO.Path]::DirectorySeparatorChar,
        [StringComparison]::OrdinalIgnoreCase) -and
    -not $output.Equals(
        $allowedRoot,
        [StringComparison]::OrdinalIgnoreCase)) {
    throw 'OutputRoot must be inside the repository artifacts directory.'
}

$candidateName = "CodeGraphExplorer-$Version-$RuntimeIdentifier"
$work = Join-Path $output 'work'
$app = Join-Path $work $candidateName
$mcp = Join-Path $app 'mcp'
$archive = Join-Path $output "$candidateName.zip"
$legacyVerification = Join-Path $output 'verification'

if (Test-Path -LiteralPath $work) {
    Remove-Item -LiteralPath $work -Recurse -Force
}
if (Test-Path -LiteralPath $legacyVerification) {
    Remove-Item -LiteralPath $legacyVerification -Recurse -Force
}
if (Test-Path -LiteralPath $archive) {
    Remove-Item -LiteralPath $archive -Force
}
New-Item -ItemType Directory -Path $app, $mcp -Force |
    Out-Null

Push-Location (Join-Path $root 'src\DevBitsLab.CodeGraphExplorer.Web')
try {
    npm ci
    if ($LASTEXITCODE -ne 0) { throw 'npm ci failed.' }
    npm run build
    if ($LASTEXITCODE -ne 0) { throw 'React production build failed.' }
    npm ls --all --json |
        Set-Content -LiteralPath (Join-Path $output 'npm-sbom.json') -Encoding utf8
}
finally {
    Pop-Location
}

$desktopProject = Join-Path $root `
    'src\DevBitsLab.CodeGraphExplorer.Desktop.Wpf\DevBitsLab.CodeGraphExplorer.Desktop.Wpf.csproj'
$serverProject = Join-Path $sourceGraphRoot `
    'src\DevBitsLab.Mcp.SourceGraph.Server\DevBitsLab.Mcp.SourceGraph.Server.csproj'
$portableMcpLock = "obj\portable-$RuntimeIdentifier.packages.lock.json"
dotnet restore (Join-Path $root 'CodeGraphExplorer.slnx') `
    --locked-mode -p:SourceGraphRepoRoot=$sourceGraphRoot
if ($LASTEXITCODE -ne 0) { throw 'Desktop solution locked restore failed.' }
# SourceGraph's committed locks cover its multi-RID server and normal project
# restores. A single-RID publish propagates that RID to every referenced project,
# so generate isolated runtime locks under ignored obj directories instead of
# rewriting the pinned dependency repository's committed lock files.
dotnet restore $serverProject -r $RuntimeIdentifier --force-evaluate `
    -p:NuGetLockFilePath=$portableMcpLock
if ($LASTEXITCODE -ne 0) { throw 'MCP runtime restore failed.' }

dotnet publish `
    $desktopProject `
    -c Release -r $RuntimeIdentifier --self-contained true `
    --no-restore -p:Version=$Version -o $app
if ($LASTEXITCODE -ne 0) { throw 'Desktop publish failed.' }

dotnet publish `
    $serverProject `
    -c Release -r $RuntimeIdentifier --self-contained true `
    --no-restore -p:Version=$Version `
    -p:NuGetLockFilePath=$portableMcpLock -o $mcp
if ($LASTEXITCODE -ne 0) { throw 'MCP publish failed.' }

Copy-Item -LiteralPath (Join-Path $root 'docs') `
    -Destination (Join-Path $app 'docs') -Recurse
Set-Content -LiteralPath (Join-Path $app 'VERSION') `
    -Value $Version -Encoding ascii
@"
Code Graph Explorer $Version

Run DevBitsLab.CodeGraphExplorer.Desktop.Wpf.exe with:
  --solution C:\path\to\solution.slnx

The package is self-contained and does not require the .NET SDK, Vite, or a
separate browser. Microsoft Edge WebView2 Runtime is required. Run:
  DevBitsLab.CodeGraphExplorer.Desktop.Wpf.exe --check-webview2
Exit code 0 means available; exit code 2 means install Evergreen WebView2.

Application data is retained in:
  %LocalAppData%\DevBitsLab\CodeGraphExplorer
Delete that folder manually only when an uninstall should remove saved paths.
"@ | Set-Content -LiteralPath (Join-Path $app 'QUICKSTART.txt') -Encoding utf8

dotnet package list `
    --project (Join-Path $root 'CodeGraphExplorer.slnx') `
    --include-transitive --format json --output-version 1 --no-restore |
    Set-Content -LiteralPath (Join-Path $output 'dotnet-sbom.json') -Encoding utf8
if ($LASTEXITCODE -ne 0) { throw '.NET SBOM generation failed.' }

$manifest = Get-ChildItem -LiteralPath $app -File -Recurse |
    Sort-Object FullName |
    ForEach-Object {
        [ordered]@{
            path = ([IO.Path]::GetRelativePath(
                $app,
                $_.FullName)).Replace('\', '/')
            bytes = $_.Length
            sha256 = ((Get-FileHash -LiteralPath $_.FullName `
                -Algorithm SHA256).Hash).ToLowerInvariant()
        }
    }
$manifest | ConvertTo-Json -Depth 4 |
    Set-Content -LiteralPath (Join-Path $output 'manifest.json') -Encoding utf8

Compress-Archive -LiteralPath $app -DestinationPath $archive `
    -CompressionLevel Optimal
$archiveHash = ((Get-FileHash -LiteralPath $archive `
    -Algorithm SHA256).Hash).ToLowerInvariant()
"$archiveHash  $candidateName.zip" |
    Set-Content -LiteralPath (Join-Path $output 'SHA256SUMS.txt') -Encoding ascii

& (Join-Path $PSScriptRoot 'verify-package.ps1') `
    -Archive $archive `
    -Solution (Join-Path $sourceGraphRoot `
        'tests\fixtures\Sample.sln') `
    -OutputPath (Join-Path $output 'package-verification.json') |
    Out-Host
$verification = Get-Content `
    -LiteralPath (Join-Path $output 'package-verification.json') `
    -Raw | ConvertFrom-Json
$unpackedBytes = ($manifest |
    ForEach-Object { [long] $_['bytes'] } |
    Measure-Object -Sum).Sum

$result = [ordered]@{
    version = $Version
    runtime_identifier = $RuntimeIdentifier
    archive = $archive
    archive_bytes = (Get-Item -LiteralPath $archive).Length
    unpacked_bytes = $unpackedBytes
    file_count = $manifest.Count
    sha256 = $archiveHash
    webview2 = $verification.webview2
    smoke_test = $verification.layout
    production_startup_ms = $verification.production_startup_ms
    packaged_mcp_real_project_ms =
        $verification.packaged_mcp_real_project_ms
    host_and_mcp_exit = $verification.host_and_mcp_exit
    portable_upgrade = $verification.portable_upgrade
    portable_uninstall = $verification.portable_uninstall
    uninstall_retains_data = $verification.uninstall_retains_data
    external_publish = $false
}
$result | ConvertTo-Json -Depth 4 |
    Set-Content -LiteralPath (Join-Path $output 'candidate.json') -Encoding utf8
$result | ConvertTo-Json -Depth 4
Remove-Item -LiteralPath $work -Recurse -Force
