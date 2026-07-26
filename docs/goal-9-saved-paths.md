# Goal 9 saved paths, history, revalidation, and export

The desktop application owns a separate SQLite database at
`%LocalAppData%\DevBitsLab\CodeGraphExplorer\app.db` by default. Tests and
packaging can override it with `Desktop:Data:DatabasePath`. This database is
not an index: it stores query JSON, path DTO metadata, canonical keys, scope,
index timestamp, optional Git revision, notes, layout, favorites, and manual
metadata. It never stores source bodies or MCP stderr.

Schema version 1 is installed in a transaction and recorded with SQLite
`user_version`. A migration failure rolls back the transaction. A database
from a newer application version fails closed instead of being downgraded.
Manual relations live in a dedicated child table and are labelled as
user-authored in exports; they are never copied into automatic path edges.

The Saved workspace supports save, reopen, favorite, copy, rename, revalidate,
accept-update, Markdown export, and delete. Query history has an independent
privacy toggle and clear action. Disabling history prevents subsequent path
queries from being persisted but does not remove explicitly saved paths.

Revalidation executes the stored query against the current MCP/index and
compares stable canonical-key sequences. Results are `Valid`, `Changed`,
`PartiallyInvalid`, or `Unverifiable`. A preview updates validation status only;
the stored path snapshot changes only after the user selects **Accept update**.

Markdown export includes the summary, ordered relations, confidence,
boundaries, completeness, compression, breakpoint, notes, and clearly
separated manual metadata. Paths are redacted to a filename by default.
Evidence metadata and scope-relative paths require explicit export options;
source code is not persisted and is excluded by default.

## Verification

- Application tests reopen a saved path through a new store instance, verify
  history-off behavior and clearing, distinguish preview from confirmed
  revalidation, prove manual/automatic separation and export redaction, and
  reject future schemas without downgrading.
- API tests exercise versioned save/list/delete and privacy endpoints against
  an isolated temporary application database.
- React tests exercise save, revalidation, Markdown export, and the history
  privacy toggle.
- Desktop API and E2E tests use isolated temporary app databases, so test
  queries cannot contaminate a developer's real history.
