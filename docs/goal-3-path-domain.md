# Goal 3 path-domain technical validation

## Decision

The existing `trace_call_path(profile="execution")` traversal remains the
only graph search. Application receives its evidence-backed candidates and
performs transport-independent filtering, normalization, ranking,
compression, breakpoint explanation, and progress publication. It does not
open SQLite or create another index.

The MCP contract needed one additive change. A no-path response previously
carried the frontier only in prose. `TraceCallPathScopeResult` now optionally
returns `last_resolved` and `candidate_next_steps`, selected from the deepest
deterministic evidence-backed frontier. Existing fields, tool names,
traversal, limits, and Markdown remain unchanged.

## Ownership

| Capability | Existing MCP | Application |
|---|---|---|
| canonical resolution and ambiguity | source of truth | exposes candidates; never guesses |
| bounded execution traversal | source of truth | does not re-traverse |
| per-hop evidence and projection state | source of truth | preserves and evaluates |
| `maxDepth` / `maxCandidates` | enforces search budgets | validates and caps returned candidates |
| `mustPass` / `excludedModules` | unchanged | deterministic post-filter with explicit breakpoint |
| relation/boundary normalization | raw evidence relation | user-facing role and boundary vocabulary |
| path ranking | MCP stable candidate order | three explicit score decompositions |
| reversible compression | none | hides only ordinary linear implementation nodes |
| breakpoint guidance | structured frontier | reason, last node, candidates, and action |
| progressive result contract | one structured response | started/searching/first/candidate/limit/final events |

## Normalization

Confidence weights are deliberately monotonic:

| Confidence | Weight |
|---|---:|
| exact | 1.00 |
| semantic | 0.85 |
| runtime | 0.80 |
| inferred | 0.55 |
| manual | 0.50 |
| unknown | 0.25 |

Known producer weights are Roslyn 1.00, gRPC/native linkers 0.98, XAML and
Clang 0.95, and manual 0.50. Unknown producers remain visible and receive
0.70 rather than being treated as compiler proof.

| Relations/shapes | Normalized boundary |
|---|---|
| `implements`, `interface-dispatches-to` | interface |
| evidence with a condition | conditional |
| `schedules`, `awaits` | async |
| `handles-event`, `raises-event` | event |
| `starts-process` | process |
| `grpc-calls`, `rpc-dispatches-to` | gRPC |
| `pinvoke-maps-to` | P/Invoke |
| language crossing into native | native |
| `writes` | state change |
| `reads-file`, `writes-file` | I/O |
| `throws`, `catches` | exception |

Unknown additive relations keep their original token and upstream boundary.

## Ranking

All strategies return `PathScoreDto.Factors`; the reported total is the sum
of the visible factors.

- Shortest: depth 65%, weakest confidence 25%, evidence coverage 10%.
- Highest confidence: weakest confidence 55%, producer provenance 25%,
  evidence coverage 15%, depth tie-break 5%.
- Key boundaries: boundary coverage 55%, weakest confidence 25%, producer
  provenance 10%, evidence coverage 10%.

Partial results receive a visible -0.08 factor and truncation a visible -0.12
factor. Ties use hop count and then the ordinal canonical-key sequence, so
input ordering cannot change the result.

## Compression and expansion

The first and last nodes are always visible. Interface, conditional, async,
event, process, gRPC, P/Invoke, native, state-change, I/O, and exception
boundaries are never placed in a collapsed group. Ordinary linear
implementation nodes may be attached to the next visible step with either
`LinearImplementationDetail` or `GeneratedGlue`.

Each collapsed record retains original index, symbol, incoming edge, role,
boundary, and evidence. `PathCompressor.Expand` restores the exact original
canonical-key and relation sequence.

## Breakpoints and completeness

Breakpoints distinguish ambiguity, required-waypoint rejection, excluded
module, truncation, incomplete index, and authoritative no-evidence. Constraint
breakpoints retain the last candidate node and blocked next symbol. MCP
frontier breakpoints use `last_resolved` and `candidate_next_steps`.

`CompletenessEvaluator` permits “no evidence-backed path exists” only when
absence is authoritative, the result is neither partial nor truncated,
retained-last-good is false, and every applicable projection is authoritative
and failure-free. Otherwise the message explicitly says absence is not
authoritative.

## Progress and cancellation

`IExecutionPathService.QueryProgressAsync` is an API-consumable async stream.
It emits monotonically sequenced `Started`, `Searching`, `FirstPath`,
subsequent `Candidate`, optional `LimitReached`, and `Completed` events.
Cancellation is checked before each candidate and produces a terminal
`Cancelled` event. Goal 6 will connect this contract to the persisted query/SSE
lifecycle; Goal 3 does not introduce that UI/job infrastructure early.

## Evidence

- The fixed eight-hop Application fixture normalizes the UI–command–managed–
  gRPC–P/Invoke–native chain into readable roles.
- Three fixed candidate sets produce different deterministic winners for
  shortest, highest-confidence, and key-boundary strategies.
- Compression expansion restores every node and relation.
- Parameterized tests prove every protected boundary remains visible.
- Ambiguous, partial, truncated, authoritative-empty, `mustPass`, and
  `excludedModules` cases return structured explanations.
- Progress tests prove first-path ordering and cancellation after the first
  result.
- Existing `MedInteropFixtureContractTests` continue to prove the real unified
  graph produces the evidence-backed eight-hop source candidates.
- `TraceCallPathToolsTests` prove a depth-bounded real graph response returns
  a deterministic last frontier and candidate next step.
