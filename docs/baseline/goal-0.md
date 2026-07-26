# Goal 0 baseline: repository and MedInteropChain

- Captured: 2026-07-26 (Asia/Shanghai)
- Branch: `codex/improve-semantic-indexing`
- HEAD: `ceb5df0c719538d2619c12e48c4ba68efaac368d`
- Upstream delta: ahead 1, behind 0
- .NET SDK observed: `10.0.301`
- Node.js observed: `v24.13.0`
- npm observed: `11.6.2`
- Tracked `.csproj`: 34
- Tracked C# files under `tests/`: 237

The two pre-existing untracked planning files were preserved:

- `Codex-目标模式分段实施计划.md`
- `GPT-5.6-Pro-UI规划输入.md`

The plan's SDK snapshot was 10.0.201. The actual SDK is recorded rather than
rolled back because `global.json` permits the installed 10.0 feature band and
all baseline gates passed.

## Repeatable golden input

Fixture: `tests/fixtures/MedInteropChain`

Contract: `tests/fixtures/MedInteropChain/Expected/graph-contract.json`

Query:

```text
from = xaml:element:ManagedApp/Views/MainWindow.xaml#RunAlgorithmButton
to   = cpp:F:NativeLibrary/src/algorithm.cpp::Algorithm::Calculate(const NativeInput &)
profile = execution
maxDepth = 8
maxPaths = 10
maxNodes = 1000
detail = detail
```

Expected contiguous relations:

```text
binds-path
→ command-executes
→ calls
→ grpc-calls
→ rpc-dispatches-to
→ calls
→ pinvoke-maps-to
→ calls
```

Expected result invariants:

- exactly 8 hops and 9 stable canonical-key nodes;
- each hop has at least one occurrence with file, positive 1-based range,
  confidence, and producer;
- path and scope are not truncated;
- execution state is `complete`;
- `partial=false`;
- `retained_last_good=false`;
- `absence_authoritative=true`;
- every applicable projection is authoritative and complete (`scope` is
  authoritative with status `ok`);
- terminal discovery from the exact XAML key reaches the same C++ algorithm;
- the reverse server-handler `implements-rpc` relation is retained as a
  separate audit edge.

## Measured baseline

Commands were run serially from the repository root to avoid shared `obj`
contention.

| Gate | Result | Observed time |
|---|---|---:|
| `dotnet restore ... --locked-mode` | passed; all projects up to date | 1.8 s |
| Release solution build, no restore, one MSBuild node | passed; 0 warnings, 0 errors | 3.36 s |
| full Release solution tests, no build, one MSBuild node | passed | 733.39 s |
| `MedInteropFixtureContractTests` | 3 passed, 0 failed/skipped | 8 s test time / 11.7 s process |
| structured output, path, and scope contract subset | 42 passed, 0 failed/skipped | 32 s test time / 36.0 s process |
| transitive NuGet vulnerability JSON scan | passed; no vulnerable package entries | 45.2 s |

The first attempted Release build overlapped a still-running build launched
with an insufficient command wait and observed file locks. No source or build
artifact was deleted. After the earlier process ended, the serial
`--disable-build-servers /m:1` command passed and is the recorded baseline.

These are local measurements, not product latency promises. Goal 10 must
calibrate API/search/path/UI budgets on the completed vertical slice.

## Reuse classification

### Directly reuse

- per-scope SQLite v14 graph, FTS5, canonical keys, read versions;
- Roslyn, XAML, protobuf/gRPC, native, Interop, ABI indexers/linkers;
- `list_scopes`, `verify_scope`, search, definition/reference/caller/callee,
  and execution-path structured MCP tools;
- occurrence evidence, confidence, producer, metadata;
- query budgets, cancellation, ambiguity, truncation, projection completeness,
  retained-last-good, and authority semantics;
- `MedInteropChain` and platform-specific WPF/Clang fixtures.

### Adapt

- MCP snake-case structured DTOs into independent `/api/v1` contracts;
- stdio process lifetime, handshake, cancellation, restart, and diagnostics;
- path candidates into ranked/compressed/explained Application models;
- indexed evidence paths into authorized bounded source reads;
- existing metrics into privacy-safe desktop observations.

### Add

- Contracts, Application, API, WPF, React, and their tests;
- localhost session security and WebView2 command allowlist;
- source evidence preview and IDE open;
- path ranking/compression/breakpoint presentation;
- app history database, revalidation, Markdown export;
- desktop packaging, WebView2 runtime diagnostics, accessibility and E2E gates.

### Deferred until after MVP

- full architecture-health center and aggregate score;
- runtime log ingestion/online tracing;
- project knowledge CMS and collaboration;
- IDE plugins, Git/PR automation, cloud upload, natural-language whole-project
  explanation, and automated code modification.

## Goal 0 completion check

- Existing backend baseline is repeatable: yes.
- UI requires a second index: no; existing structured facts are sufficient.
- Search, scope state, and execution-path structured fields support a vertical
  slice: yes, covered by 42 contract tests and the golden contract.
- Process, data, startup, port, session, source-read, project-name, and
  packaging decisions are closed by ADR 0001.
- Existing MCP public behavior changed: no.

Goal 1 may proceed.
