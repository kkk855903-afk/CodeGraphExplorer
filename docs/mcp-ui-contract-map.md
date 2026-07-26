# MCP structured output to desktop use-case map

The Application adapter consumes `CallToolResult.structuredContent`. It does
not parse the accompanying Markdown. Field names below are the current
snake-case MCP wire names; `/api/v1` exposes separate versioned DTOs.

| UI use case | MCP operation | Inputs used by desktop | Required structured fields | Adapter notes |
|---|---|---|---|---|
| MCP process health | protocol `initialize`, `tools/list`, `ping` | managed process configuration | protocol version, server identity, capabilities, tool catalog/output schemas | Health is a manager state plus protocol result, not parsed tool prose. |
| Scope picker and persistent completeness banner | `list_scopes` | none | `default_scope`; `scopes[].id`, `name`, `root`, `status`, `status_message`, `isolated`, `last_indexed_at`, `project_count`, `failed_projects[]`, `failed_files[]` | `partial`, `degraded`, and `indexing` remain distinct. Root is not sent to normal React views unless required and authorized. |
| Scope diagnostics | `verify_scope` | `scope` | `scopes[].scope`, `status`, `status_message`, `schema_version`, `views_schema_version`, `last_indexed_at`, `row_counts`, `integrity_check`, `drift_sample` | Read-only diagnostic. Changed paths are treated as sensitive. |
| Unified symbol search | `search_code` or `find_symbol` (`search_symbols` implementation) | `query`, optional `kind`, `top_k`, `scope`, cancellation | `hits[].symbol_id`, `canonical_key`, `fqn`, `kind`, `relation`, `confidence`, `file_path`, source range, `signature`, `xml_summary` | All hits are candidates. The adapter never silently selects one ambiguous hit. |
| Execution path with explicit target | `trace_call_path` or `trace_call` | exact/readable `from`, `to`, `profile=execution`, bounded depth/paths/nodes, scope, detail | request echo and limits; `scopes[].status`, `paths`, `truncated`, `truncation`, `expanded_nodes`, `ambiguous_role`, `candidates`, `execution_state` | Exact canonical input never falls back to fuzzy selection. |
| Execution terminal recommendation | `trace_call_path` | exact canonical `from`, no `to`, `profile=execution`, bounds | `destination_mode=execution-terminal`, `terminal_definition`, path summaries, execution state | Used as a recommendation, not an invented terminal. |
| Path steps and evidence | path response above | selected path | `paths[].confidence`, `hop_count`, `hops[].from/to`, `relation`, `confidence`, `evidence[]`, `evidence_truncated`; evidence file/range, confidence, producer, metadata | Every automatic hop shown as verified must retain at least one evidence occurrence. |
| No-path and degraded explanation | path response above | selected query | `path_search_executed`, `note`, `truncated`, `truncation.truncated_by`, `execution_state.status`, `partial`, `absence_authoritative`, `retained_last_good`, `projections[]`, `failures[]` | Empty means “known absent” only when `absence_authoritative=true`. |

## Compatibility rules

1. The MCP adapter ignores unknown object fields and accepts additive enum
   values as `unknown` plus the original token.
2. Missing fields required by the current adapter version produce a protocol
   contract error, not a fabricated default.
3. MCP diagnostic responses may omit `structuredContent`. The manager maps
   protocol `isError`, cancellation, timeout, process exit, and validation
   failures into versioned Application error categories. It never extracts an
   error code from Markdown.
4. Successful empty typed collections remain successful structured results.
5. `outputSchema` from `tools/list` is recorded at handshake and checked by
   contract tests; C# source-generated DTO tests remain the server-side guard.

## Evidence that the first vertical slice is supported

- `ListScopesResult` carries index status and project/file failures.
- `SearchSymbolsResult` carries stable identity, readable symbol context, and
  source range.
- `TraceCallPathResult` carries paths, per-hop evidence, ambiguity,
  truncation, and the full execution projection state.
- `MedInteropFixtureContractTests` proves the eight-hop path is complete,
  untruncated, authoritative for absence, and evidence-backed at every hop.

These fields are sufficient for the Goal 4 read-only shell without building a
new index or parsing MCP Markdown.
