# Goal 7 source evidence and IDE bridge

`SourceFileService` is the single authorization point for both API previews and
desktop IDE opening. It obtains the physical scope root and configured excludes
from structured `list_scopes` output, then applies Core `ScopePathPolicy`.
Lexical traversal, mandatory privacy exclusions, configured exclusions,
out-of-root absolute paths, and symlink/junction/reparse escapes fail closed.

`POST /api/v1/source` accepts a JSON body so ordinary HTTP request logs do not
contain source paths. A request is limited to 400 lines, a start line of one
million, and a 10 MiB source file. The service streams the selected range,
computes SHA-256 without storing content, detects changes during the read, and
returns only a scope-relative path. File modification time is compared with the
scope's last completed index time so the UI can mark potentially stale ranges.
Source bodies are not persisted, cached, or written to application logs.

React loads Monaco from packaged local assets, creates a read-only model,
highlights the evidence range, supports multiple occurrences, and displays the
version/staleness state.

The WebView2 bridge accepts only a bounded JSON `ide.open` request. It validates
the source through `SourceFileService`, recognizes only Visual Studio, Rider,
and VS Code installations at known locations, and constructs arguments with
`ProcessStartInfo.ArgumentList`. It never accepts an executable or arbitrary
argument from React. Failure responses use stable codes and do not include the
physical source path.

## Verification

- Application tests cover range/file budgets, traversal, configured and
  mandatory privacy exclusions, and physical-link escape where the OS permits
  link creation.
- The real MCP/API integration reads an indexed `MedInteropChain` method and
  confirms that only a relative path is returned.
- Desktop bridge tests cover the allowlist, structured argument isolation,
  unknown-command rejection, and path-redacted authorization failure.
- React tests cover stale evidence and the fixed bridge request shape.
