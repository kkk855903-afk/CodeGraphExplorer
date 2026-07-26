# Desktop development and contract workflow

## Project boundaries

```text
Desktop.Wpf -> Desktop.Api -> Application -> Desktop.Contracts
Desktop.Web -> generated OpenAPI TypeScript declarations
```

`Desktop.Contracts` is transport-neutral and intentionally cannot reference
MCP SDK, ASP.NET Core, WPF, WebView2, or storage assemblies. The API project
generates OpenAPI 3.1 at build time. React consumes only the generated
`src/api/generated.ts`; readable aliases live in `src/api/contracts.ts`.

The WPF project targets `net10.0-windows` and sets
`EnableWindowsTargeting=true` so solution restore remains deterministic on
non-Windows CI. It is the only Windows-targeted new project; Contracts,
Application, and API remain `net10.0`.

## Commands

From the repository root:

```powershell
$env:SOURCEGRAPH_MCP_REPO_ROOT = '..\DevBitsLab.Mcp.SourceGraph'
dotnet restore CodeGraphExplorer.slnx --locked-mode
dotnet build CodeGraphExplorer.slnx -c Release --no-restore
dotnet test tests/DevBitsLab.CodeGraphExplorer.Application.Tests -c Release
dotnet test tests/DevBitsLab.CodeGraphExplorer.Api.Tests -c Release
dotnet test tests/DevBitsLab.CodeGraphExplorer.E2ETests -c Release
```

From `src/DevBitsLab.CodeGraphExplorer.Web`:

```powershell
npm ci
npm run lint
npm run typecheck
npm run test
npm run build
npm run check:api
npm audit --audit-level=high
```

The repository-wide shortcut is:

```powershell
pwsh -NoProfile -File eng/desktop/verify.ps1
```

Use `-Full` to run the complete desktop solution test suite.

## Running the desktop vertical slice

Build the web assets first, then launch the WPF entry point with a solution:

```powershell
Push-Location src/DevBitsLab.CodeGraphExplorer.Web
npm ci
npm run build
Pop-Location
dotnet run --project src/DevBitsLab.CodeGraphExplorer.Desktop.Wpf `
  -c Release -- --solution `
  ..\DevBitsLab.Mcp.SourceGraph\tests\fixtures\MedInteropChain\MedInteropChain.slnx
```

The source checkout falls back to the Release-built Server project when a
complete packaged `sourcegraph-mcp` runtime is not present.

For Vite development, use two terminals:

```powershell
# Terminal 1
Set-Location src/DevBitsLab.CodeGraphExplorer.Web
npm run dev

# Terminal 2
$env:CODE_GRAPH_EXPLORER_DEV_ORIGIN='http://127.0.0.1:5173'
dotnet run --project src/DevBitsLab.CodeGraphExplorer.Desktop.Wpf `
  -c Release -- --solution `
  ..\DevBitsLab.Mcp.SourceGraph\tests\fixtures\MedInteropChain\MedInteropChain.slnx
```

The development origin is an explicit security boundary; do not use a wildcard.
Unset `CODE_GRAPH_EXPLORER_DEV_ORIGIN` to return to production static-resource
mode. Use `--smoke-test` for a headless host start/stop check.

## Changing a contract

1. Change the C# record in `Desktop.Contracts`.
2. Add or update the endpoint metadata in `Desktop.Api`.
3. Build the API project; this rewrites
   `Desktop.Api/openapi/DevBitsLab.CodeGraphExplorer.Api.json`.
4. Run `npm run generate:api` in the Web project.
5. Update serialization/API/frontend tests.
6. Run `npm run check:api`. It independently regenerates into a temporary
   directory and fails if the committed TypeScript declaration drifted.

Do not hand-edit `src/api/generated.ts`.

## Supply-chain notes

NuGet and npm dependencies are locked. `Microsoft.OpenApi` is centrally pinned
to the fixed compatible 2.x line because versions before 2.7.5 are affected by
GHSA-v5pm-xwqc-g5wc. npm overrides keep `js-yaml` and `brace-expansion` on
patched versions used by the OpenAPI generator. Do not suppress either audit
gate when updating these packages.
