# Goal 11 — Windows candidate and MVP acceptance

## Candidate disposition

`0.1.0-rc.1` is a local-only, unsigned, portable `win-x64` release candidate.
It is not uploaded, published, installed machine-wide, or registered for
automatic updates. `eng/desktop/package.ps1` is the repeatable production build;
`eng/desktop/verify-package.ps1` validates the archive after extraction.

The package contains the production React assets, self-contained WPF/API host,
self-contained `sourcegraph-mcp`, documentation and version marker. External
build tools are hidden from `PATH` during the clean-start probe. WebView2
Evergreen is the only separately installed runtime prerequisite and has an
explicit detector.

## Executable acceptance matrix

| Area | Evidence | Result |
|---|---|---|
| Locked, repeatable build | solution `--locked-mode`; `package.ps1`; per-file `manifest.json` | Pass |
| No Vite/browser/manual server | extracted `wwwroot`; WPF owns random-loopback Host; packaged MCP resolver | Pass |
| Clean startup | self-contained exe started with development tools removed from `PATH` | Pass |
| WebView2 diagnosis | `--check-webview2`, missing-runtime native error, Microsoft install guide | Pass |
| Portable install/layout | clean archive extraction and required-file assertions | Pass |
| Upgrade boundary | replace package in a fresh directory while external data sentinel remains | Pass |
| Uninstall/data retention | delete program directories; external data retained until explicit removal | Pass |
| Host/MCP ownership | packaged MCP handshakes and loads a real project; exact packaged path has no residual process | Pass |
| Search and explicit ambiguity | real MCP API search/file search; locator debounce/cancel/keyboard/group tests | Pass |
| Path strategies/constraints | `PathDomainTests`; three rankings, depth/candidate limits, must-pass/exclusion | Pass |
| Streaming/cancel/failure states | API session and desktop E2E SSE first-path/completed tests | Pass |
| MedInteropChain eight-hop path | contract, API and desktop E2E tests from XAML through gRPC/P/Invoke/native | Pass |
| Confirmed real product project | Core project `IsExcluded → IsExcludedCore → NormalizeSeparators`, required middle node | Pass |
| Multi-implementation/async/event/boundaries | domain fixtures, compression invariants, step labels and branch controls | Pass |
| Evidence and IDE | path-policy/source freshness tests; allowlisted IDE bridge process-capture tests | Pass |
| Breakpoints and candidate next hops | breakpoint domain and visualization interaction tests | Pass |
| Save/revalidate/export | transactional SQLite restart/migration/history/revalidation/API/UI tests | Pass |
| Architecture mini-map/graph/list | shared-selection tests; 100-node cap and 150-node budget | Pass |
| Crash/timeout/security/accessibility | Goal 10 fault, token/origin/path, forced-colors/focus/zoom gates | Pass |
| Dependency security | `npm audit`, NuGet vulnerable scan, npm/.NET SBOM | Pass |
| External publication | candidate metadata records `external_publish: false` | Pass |

The matrix maps user-visible flows to automated evidence; it does not replace
the underlying tests. Detailed evidence by slice is in `goal-2` through
`goal-10` documents.

## Timings and size

Final machine-readable values are written by the build to:

- `artifacts/desktop/candidate.json` — archive/unpacked bytes, file count,
  archive hash, startup and real-project package probe;
- `artifacts/desktop/package-verification.json` — WebView2, layout,
  upgrade/uninstall/data, packaged handshake/project load, ownership and timing;
- Goal 10 measurement output from `eng/desktop/measure.ps1`.

Goal 10 measured the real desktop/MCP E2E process at 9.52 seconds and the
150-node graph process at 2.71 seconds on the acceptance machine. The
real-product-source cold index plus constrained path test is enforced inside
the five-minute first-use target. Process-level measurements
include runner and indexing startup and are intentionally not presented as
pure UI latency.

## SBOM, dependency and integrity artifacts

- `dotnet-sbom.json`: direct and transitive .NET packages for the solution.
- `npm-sbom.json`: resolved production/development npm dependency tree.
- `manifest.json`: every packaged file, byte size and SHA-256.
- `SHA256SUMS.txt`: release archive SHA-256.
- `candidate.json`: version, RID, size, counts and candidate disposition.

The package is generated only after `npm ci`, React production build and locked
.NET restore. Goal 10's full gate found zero npm audit vulnerabilities and no
known vulnerable NuGet packages at the time of the candidate.

## Residual risks and release blockers

The following are explicit limitations, not hidden completion claims:

- The RC is portable and unsigned. Machine-wide installer registration,
  Authenticode signing and automatic update are formal external-distribution
  blockers, but are not blockers for the requested local candidate.
- WebView2 Evergreen is external. The detector and offline/online Microsoft
  instructions are included; a machine without it cannot display the UI.
- Project-specific SDKs, C++ toolchains or generated-code workloads can leave a
  scope partial. Partial status remains persistent and empty results are not
  authoritative.
- Large Monaco/ELK chunks increase download and memory cost. The graph is capped
  and measured, but further code splitting is deferred beyond MVP.
- The no-development-tools check sanitizes `PATH` and runs self-contained
  binaries; a second physical clean-machine certification and code-signing
  reputation test remain required before public distribution.
- Schema v1 has transactional migration and future-schema refusal. Roll back by
  closing the app and restoring the prior portable directory; preserve/backup
  app data before attempting any future schema downgrade.

No open high-risk security defect or failed local MVP gate is being waived.
Any future matrix row that fails must change candidate disposition to blocked;
documentation alone cannot turn it green.
