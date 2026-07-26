# Goal 5 unified locator

The locator is the only UI entry point for choosing path endpoints. `Ctrl+K`
opens it, while `Alt+S` and `Alt+T` open it in start or target mode. Results are
never auto-selected when multiple declarations match.

The Application service classifies name, qualified-name, and signature queries
and supports `file:<path suffix>` lookup through the MCP
`list_symbols_in_file` structured result. Search is single-scope, bounded to
100 rows per page and a 500-row offset. Results are grouped by scope, project,
and kind; each row shows language, kind, signature, project/scope, file range,
and exposes the canonical key only under advanced identity.

React debounces by 250 ms, aborts superseded requests, and uses a monotonic
request sequence so a late response cannot replace a newer query. It preserves
five recent queries and four recent targets for the current desktop session.
Partial scope status remains visible inside the dialog, including the fact that
an empty result is not authoritative.

The selected start can request execution-terminal recommendations. An explicit
start and target can be sent directly to the path endpoint without copying a
canonical key.

## Verification

- Application tests cover ambiguity, grouping, file lookup, kind filtering,
  paging, and bounded input.
- The real stdio API integration locates both a named symbol and methods in a
  file from `MedInteropChain`.
- React tests cover stale-response rejection, keyboard selection, and the full
  candidate-to-path-query transition.
