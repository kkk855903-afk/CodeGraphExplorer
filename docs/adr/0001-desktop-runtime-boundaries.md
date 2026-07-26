# ADR 0001: Desktop runtime, data, and security boundaries

- Status: Accepted
- Date: 2026-07-26
- Scope: Goals 0–11 of the Code Graph Explorer desktop MVP

## Context

The repository already has a single evidence graph, per-scope SQLite v14
storage, canonical keys, structured MCP output, projection completeness, and
an evidence-backed UI-to-native execution profile. The desktop product must
reuse those facts without coupling React to MCP SDK types or allowing the web
surface to gain arbitrary desktop privileges.

## Decision

### Runtime and ownership

The production desktop entry point is
`DevBitsLab.CodeGraphExplorer.Desktop.Wpf`.

1. WPF owns the desktop session and starts an in-process ASP.NET Core host.
2. ASP.NET Core binds only to `127.0.0.1` on an OS-assigned port.
3. The API/Application layer owns exactly one managed `sourcegraph-mcp` stdio
   child for the active desktop session. It performs MCP initialize,
   `tools/list`, calls, cancellation, bounded restart, and shutdown.
4. React calls only `/api/v1` and versioned progress endpoints. It never opens
   an MCP transport, a local file, or a process.
5. Closing WPF cancels API work, stops the MCP manager, waits for the child,
   terminates only the still-owned child tree if the grace period expires, and
   then stops Kestrel.

```mermaid
sequenceDiagram
    participant User
    participant WPF as "WPF desktop owner"
    participant API as "ASP.NET Core (in process)"
    participant MCP as "sourcegraph-mcp (stdio child)"
    participant Web as "React in WebView2"

    User->>WPF: Start application
    WPF->>WPF: Generate session token
    WPF->>API: Start on 127.0.0.1:0
    API->>MCP: Start and initialize
    MCP-->>API: capabilities and tools/list
    WPF->>Web: Navigate to approved origin with fragment bootstrap
    Web->>API: /api/v1 with session header
    API->>MCP: structured tools/call
    MCP-->>API: structuredContent
    API-->>Web: versioned DTO
    User->>WPF: Close
    WPF->>API: Cancel and stop
    API->>MCP: Close stdin and wait
    MCP-->>API: Exit
    API-->>WPF: Stopped
```

WPF owns startup and shutdown; ASP.NET Core owns business orchestration; the
MCP server remains independently runnable and keeps its 0.9.0 stdio behavior.

### Development and published startup

- Development: WPF starts the in-process API and navigates WebView2 to an
  explicitly configured Vite origin. The exact Vite origin is the only
  additional allowed origin. Browser-only React debugging may use the same
  API under an explicit development switch.
- Published: WPF starts the in-process API and navigates WebView2 to Kestrel,
  which serves the built React assets. Vite and an external browser are not
  runtime dependencies.
- API diagnostics may be run independently in development, but this is not the
  production ownership model.

### Session, port, host, and origin

- Kestrel binds `127.0.0.1:0`; the selected port is discovered only after
  startup. It does not listen on wildcard, IPv6 wildcard, or LAN interfaces.
- Every desktop launch creates a cryptographically random 256-bit token.
- WPF passes the token in the initial URL fragment. React removes the fragment
  immediately, retains the token only in memory, and sends it in
  `X-SourceGraph-Session` on every API request.
- Streaming uses authenticated `fetch` over a newline-delimited/SSE response;
  native `EventSource` is not used because it cannot set the session header.
- API middleware validates the token in constant time, the exact `Host`, and
  the exact approved `Origin`. Production does not enable permissive CORS.
- Tokens, source text, and full sensitive paths are excluded from ordinary
  logs. A token dies with its host and is never persisted.

### Data boundary

New project names are frozen as:

- `DevBitsLab.CodeGraphExplorer.Contracts`
- `DevBitsLab.CodeGraphExplorer.Application`
- `DevBitsLab.CodeGraphExplorer.Api`
- `DevBitsLab.CodeGraphExplorer.Desktop.Wpf`
- `DevBitsLab.CodeGraphExplorer.Web`
- matching Application, API, and E2E test projects

Reference direction is:

```text
Desktop.Wpf ─┐
             ├─> Desktop.Api ─> Application ─> Desktop.Contracts
Desktop.Web ─┘         │
                      └─> managed MCP transport (adapter only)
```

`Desktop.Contracts` has no dependency on the MCP SDK, ASP.NET Core, WPF,
WebView2, SQLite, or server implementation assemblies. UI DTOs use camel-case
JSON under `/api/v1`; the Application MCP adapter alone understands the
server's snake-case `structuredContent`. MCP prose is never parsed.

Canonical keys remain the internal identity. UI DTOs also carry readable names
and context. Ambiguity, `partial`, `truncated`, `absence_authoritative`,
`retained_last_good`, projection failures, producer, confidence, and evidence
are preserved rather than collapsed.

### Source file and desktop command boundary

`SourceFileService` is the only source-text boundary:

- Input is an authorized scope plus an indexed relative path/evidence
  reference, never an arbitrary client-selected absolute path.
- It reuses `ScopePathPolicy`, resolves physical path identity, rejects `..`,
  scope escape, symlink/junction/reparse escape, excluded directories, and
  unknown scopes.
- It returns a bounded line range (default 80, hard maximum 400) with a bounded
  UTF-8 payload (hard maximum 256 KiB), file timestamp, content SHA-256, and
  index freshness information.
- It does not persist source bodies in the app database or ordinary logs and
  does not maintain a long-lived full-file cache.

The WebView2 bridge is a small, versioned command allowlist. MVP commands are
theme/version handshake, authorized file picker, and open an already
authorized indexed file at a validated positive line/column in an allowlisted
IDE. No command accepts shell text, arbitrary executable paths, or generic
process arguments.

### Packaging boundary

The local candidate package contains WPF/API binaries, React static assets,
and a version-matched manageable MCP runtime. It checks for the WebView2
Evergreen Runtime and provides diagnostic installation guidance. Goal 11 may
produce local portable/installer candidates, checksums, and an SBOM, but does
not upload or formally publish them.

## Consequences

- The existing index and MCP compatibility suite remain the source of truth.
- Desktop lifetime tests can substitute the MCP transport without modifying
  the MCP server.
- React can be developed in a browser but has no extra filesystem or process
  authority when hosted by WebView2.
- Authentication protects against unrelated localhost callers; it is not an
  OS sandbox. The existing MSBuild/plugin risks R-006 and R-007 remain release
  risks and are not silently solved by the desktop shell.

## Rejected alternatives

- React calling MCP directly: leaks protocol and desktop authority into UI.
- React reading SQLite or source files: duplicates policy and bypasses
  Application completeness semantics.
- A second graph/index database: creates inconsistent facts and evidence.
- A production Vite server or manually launched browser: violates the desktop
  delivery contract.
- A fixed localhost port or bearer token in a query string: increases
  collision and leakage risk.
