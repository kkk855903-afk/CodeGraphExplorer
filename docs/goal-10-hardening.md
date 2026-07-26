# Goal 10 reliability, security, performance, and accessibility gate

## Reliability and failure injection

Automated coverage exercises MCP handshake/call timeout, cancellation,
structured protocol failure, process crash, one bounded restart, exhausted
restart budget, bounded stderr, shutdown, SSE cancellation/replay, host stop,
partial/truncated completeness, stale files, source change during read, future
app database schema, and SQLite pool release on desktop shutdown. Empty or
unconfigured MCP state returns a typed unavailable problem rather than an
authoritative empty result.

The app database migration is transactional. Corruption/newer-schema failures
do not modify the graph index. Tests use isolated app databases and remove
their data after host disposal. Multiple launches use independent loopback
ports and session tokens; SQLite uses a busy timeout and WAL.

## Security gate

- Kestrel binds only to a random `127.0.0.1` port.
- Every API call requires a short-lived 256-bit session token, expected Host,
  and approved Origin; CORS is not opened broadly.
- Source reads are POST bodies, scope-authorized, size/range bounded, and
  reparse/traversal/privacy-exclude safe.
- The desktop bridge accepts one bounded JSON command and known editor IDs;
  process arguments use `ArgumentList`.
- Normal logs and diagnostics contain operation names, counts, durations, and
  stable failure kinds—never source text, tokens, request bodies, physical
  paths, or MCP stderr.
- Saved-path export redacts paths and omits source by default.

## Local observability

`System.Diagnostics.Metrics` publishes MCP calls/failures/duration, path
queries/duration/first-result time, node and edge counts, truncations, and
breakpoints. The authenticated local `/api/v1/diagnostics/metrics` snapshot is
count-only. Cache hits remain zero until a desktop cache exists; no synthetic
success is reported.

## Calibrated performance baseline

Measured on `PC-202505161254` on 2026-07-26. These values include test-runner
process startup and are deliberately reported rather than transformed into
claimed UI-only latency:

| Scenario | Measured | Regression budget |
| --- | ---: | ---: |
| Locator/structured contract (7 tests) | 1,335.33 ms | 3,000 ms |
| Path domain and typical path (19 tests) | 1,362.59 ms | 3,000 ms |
| Real MCP + desktop host (6 E2E tests) | 9,519.66 ms | 20,000 ms |
| 150-node graph budget/accessibility (4 tests) | 2,709.32 ms | 6,000 ms |

`eng/desktop/measure.ps1` reproduces these measurements and fails above the
calibrated budgets. Runtime in-app metrics give finer query/MCP durations
without recording source.

## Accessibility checklist

- Critical path/search/cancel/view/save/history actions are native buttons,
  inputs, or selects and are reachable by keyboard.
- Ctrl+K, Alt+S, Alt+T, and Alt+P have visible or labelled equivalents.
- Focus indicators are explicit; selected state uses text/ARIA/borders in
  addition to color.
- Boundaries, confidence, completeness, breakpoint reasons, graph nodes, and
  graph budget are available as text to screen readers.
- Read-only source has an accessible label; graph controls and architecture
  drill-down are keyboard focusable.
- `forced-colors` rules preserve selection/focus in Windows High Contrast.
- The three-column workspaces collapse to one column at high zoom/narrow width.
- Browser tests cover semantic roles and textual alternatives; manual Windows
  Narrator and 200% zoom checks remain a release-candidate checklist item.

## Release blockers and residual risk

Release is blocked by any locked-restore drift, build warning/error, failed
test, high/critical npm or NuGet vulnerability, external API bind, auth/origin
bypass, path-policy bypass, uncontrolled child process, or authoritative
absence from partial data.

Residual risks:

- ELK and Monaco lazy chunks are large; they do not block startup but remain a
  download/memory cost inside WebView2.
- Performance calibration is process-level and machine-dependent. It is a
  regression baseline, not a claim of universal UI latency.
- Narrator/high-contrast/install testing must be repeated on the candidate
  Windows package in Goal 11.
