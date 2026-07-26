# Code Graph Explorer desktop delivery

This directory contains the decisions and repeatable evidence for the Windows
desktop product built on top of the existing `sourcegraph-mcp` server.

The desktop product does not own a second index. It consumes the server's
structured MCP output through an Application adapter and exposes a separately
versioned `/api/v1` contract to React.

## Goal 0 documents

- [ADR 0001](adr/0001-desktop-runtime-boundaries.md) freezes the runtime,
  process, data, and security boundaries.
- [MCP to UI contract map](mcp-ui-contract-map.md) records which structured
  fields are sufficient for the first vertical slice.
- [Goal 0 baseline](baseline/goal-0.md) freezes the golden execution chain,
  completeness expectations, measured commands, and reuse classification.

## Implemented runtime slices

- [Desktop development](development.md) describes the project and generated
  contract workflow.
- [Goal 2 MCP adapter](goal-2-mcp-adapter.md) describes stdio ownership,
  structured mapping, stable failures, and real-process verification.
- [Goal 3 path domain](goal-3-path-domain.md) records the ranking,
  reversible-compression, breakpoint, completeness, and progress validation.
- [Goal 4 desktop vertical slice](goal-4-desktop-vertical-slice.md) records the
  WebView2/Host integration, session boundary, resource modes, and lifecycle
  evidence.
- [Goal 5 unified locator](goal-5-unified-locator.md) records search modes,
  explicit disambiguation, endpoint selection, and stale-response protection.
- [Goal 6 path workbench](goal-6-path-workbench.md) records streaming sessions,
  cancellation/replay, query controls, and linked candidate/step state.
- [Goal 7 source evidence](goal-7-source-evidence.md) records the shared path
  policy, bounded read contract, read-only Monaco view, and IDE allowlist.
- [Goal 8 path visualization](goal-8-path-visualization.md) records reversible
  compression, branch/breakpoint actions, budgeted graph/list views, linked
  selection, and architecture context.
- [Goal 9 saved paths](goal-9-saved-paths.md) records the separate app
  database, history privacy, restart-safe saved paths, revalidation, manual
  metadata separation, and redacted Markdown export.
- [Goal 10 hardening](goal-10-hardening.md) records failure injection,
  security invariants, local metrics, accessibility checks, release blockers,
  and residual risks.
- [Goal 11 acceptance](goal-11-acceptance.md) is the local Windows candidate
  acceptance matrix, dependency/integrity inventory, and risk record.
- [Quick start](quick-start.md), [privacy](privacy.md), and
  [troubleshooting](troubleshooting.md) are the packaged user guides.
- [0.1.0-rc.1 release notes](release-notes-0.1.0-rc.1.md) record the candidate
  scope, validated scenarios, limitations, and rollback boundary.

## Verification

From the repository root:

```powershell
pwsh -NoProfile -File eng/desktop/verify.ps1
pwsh -NoProfile -File eng/desktop/verify.ps1 -Full
```

The default command runs locked restore, Release build, the golden path tests,
the structured-output contract tests, and the vulnerability gate. `-Full`
also runs the complete solution test suite.
