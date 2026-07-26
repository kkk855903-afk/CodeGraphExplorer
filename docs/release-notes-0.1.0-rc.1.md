# Code Graph Explorer 0.1.0-rc.1

Local Windows MVP release candidate; not externally published.

## Highlights

- WPF + WebView2 desktop shell owns a versioned local ASP.NET Core API and the
  packaged Sourcegraph MCP process.
- Complete English and Simplified Chinese interface with an in-app,
  restart-persistent language switch.
- Scope status refreshes throughout indexing instead of remaining on its
  startup snapshot, and opening a real solution no longer runs a
  fixture-specific path query.
- Terminal recommendation shows in-progress and empty-result feedback;
  dynamic status, symbol-kind, breakpoint and diagnostic text is localized.
- Qualified method signatures retain the method name in locator results
  instead of displaying the final parameter type.
- The scope, path and evidence panels have two accessible draggable dividers;
  keyboard adjustments and persisted width proportions are supported.
- Unified symbol/file/signature locator with explicit ambiguity and partial
  scope handling.
- Explainable shortest, highest-confidence and key-boundary path strategies,
  progressive results, cancellation, constraints and breakpoint recovery.
- Key-step, list, ELK relationship graph and architecture mini-map views with
  shared selection, compression expansion and 100-node graph budget.
- Guarded source evidence and allowlisted Visual Studio/Rider/VS Code bridge.
- Separate local SQLite store for saved paths, notes, favorites, manual
  relations, history/privacy settings, revalidation and redacted Markdown.
- Local metrics, crash/timeout recovery, security hardening, accessibility and
  calibrated performance gates.
- Self-contained `win-x64` portable package with WebView2 detection, SBOMs,
  checksums, file manifest and install/upgrade/uninstall verification.

## Validated scenarios

- `MedInteropChain`: XAML element/command through managed async service, gRPC,
  P/Invoke and C++ terminal, including evidence, boundaries and lifecycle.
- Real product source: constrained
  `IsExcluded → IsExcludedCore → NormalizeSeparators` path in the shipped Core
  project.
- Extracted candidate: clean startup, real-project packaged MCP handshake/load,
  process reaping, replacement upgrade and retained-data uninstall policy.

## Known limitations

- Portable/unsigned local candidate only; no machine-wide installer, signing or
  auto-update.
- Microsoft Edge WebView2 Evergreen must already be installed.
- Project-specific build workloads can produce partial scopes.
- Large editor/layout chunks remain a memory/download optimization opportunity.
- Public release still requires a separate physical clean-machine and signing
  certification; no upload or release action was authorized in this work.

## Upgrade and rollback

Exit the app, extract the new archive to a new directory and validate saved
paths before deleting the old directory. App data remains under
`%LocalAppData%\DevBitsLab\CodeGraphExplorer`. Roll back by closing the new
version and reopening the previous portable directory. Back up app data before
any future schema downgrade.
