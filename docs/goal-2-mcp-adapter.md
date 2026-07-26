# Goal 2 MCP adapter and lifecycle

## Runtime ownership

`Desktop.Api` owns one `IMcpClientManager`. The manager uses the official MCP
SDK stdio transport to start the existing `sourcegraph-mcp` command, completes
`initialize` and `tools/list`, and serializes calls through one lifecycle gate.
The React client never starts MCP and never reads its Markdown content.

The API Host registers an `IHostedService` that disposes the manager during
Host shutdown. Session disposal waits for the child completion signal within
the configured shutdown timeout. A crashed session may be replaced only up to
`Desktop:Mcp:MaxRestarts`; the default budget is one.

Configuration keys are:

```text
Desktop:Mcp:Command
Desktop:Mcp:Arguments:0..n
Desktop:Mcp:Name
Desktop:Mcp:HandshakeTimeoutSeconds
Desktop:Mcp:CallTimeoutSeconds
Desktop:Mcp:ShutdownTimeoutSeconds
Desktop:Mcp:MaxRestarts
```

Without `Desktop:Mcp:Command`, the health and query endpoints return the typed
`mcp.unavailable` problem response and do not start a fallback index.

## Structured mapping

`StructuredMcpQueryServices` reads only `CallToolResult.StructuredContent`.
Text content is deliberately absent from the Application transport contract,
so prose or Markdown changes cannot influence DTO mapping.

The first adapter slice is:

| Desktop use case | MCP tool | Desktop result |
|---|---|---|
| process health | initialize + tools/list snapshot | `McpHealthDto` |
| scopes/index state | `list_scopes` | `ScopeStatusDto[]` |
| candidate symbols | `find_symbol` | `SymbolSearchResultDto` |
| execution path | `trace_call_path` | `PathResultDto` |

Unknown object members are ignored. Required members are read by name and
wrong or missing types become `McpFailureKind.Protocol`; they never silently
receive fabricated defaults. Search always requires one explicit scope and
returns all hits as candidates. More than one hit creates an explicit
ambiguity object rather than selecting the first match.

Completeness is kept separate from transport success. Scope state, projection
state, truncation, retained-last-good, failures, and
`absence_authoritative` remain visible in Desktop DTOs.

## Stable failures

The adapter and API distinguish invalid input, ambiguity, partial scope,
timeout, truncation, process crash, protocol failure, structured tool error,
caller cancellation, and unavailable service. Classification uses exception
type or the MCP structured error code, never prose matching.

## Verification

Application tests use a replaceable fake transport to cover handshake,
tools/list, bounded restart, cancellation, timeout, structured errors,
unknown fields, and idempotent shutdown. Adapter contract fixtures cover
scope, search, path evidence, boundaries, completeness, and malformed required
fields.

`RealMcpApiIntegrationTests` starts the repository's real MCP server through
the configured stdio command against `MedInteropChain.slnx`, with embeddings
and history disabled and a unique temporary database. It verifies health,
scope status, symbol candidates, an evidence-backed XAML-to-managed path, and
that Host disposal leaves the manager stopped. The temporary database is
deleted after the process releases it.
