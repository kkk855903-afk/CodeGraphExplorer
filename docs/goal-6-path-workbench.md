# Goal 6 path workbench

Path queries can run synchronously for simple integrations or as bounded
sessions for the desktop workbench. `POST /api/v1/path-sessions` allocates an
in-memory session, `GET /api/v1/paths/{id}/events` emits ordered SSE events, and
`DELETE /api/v1/paths/{id}` cancels the MCP call. The event endpoint accepts
`Last-Event-ID` and an `after` query value, replays retained events, disables
proxy buffering, and terminates after completed, cancelled, or failed state.

The store allows at most 16 active sessions, retains at most 64 sessions and
256 events per session, and cancels all workers during Host shutdown. Sessions
never persist source data.

React consumes SSE through authenticated streaming `fetch` because native
`EventSource` cannot supply the per-launch desktop token. It reconnects twice
from the last sequence, ignores duplicate replay events, aborts superseded
runs, and uses a local run generation so an old callback cannot update a newer
query.

The workbench exposes shortest, highest-confidence, and key-boundary strategies;
depth/candidate budgets; must-pass and excluded-module constraints; terminal
recommendation; cancellation; candidate switching; score factors; and linked
step/summary selection. Empty results distinguish authoritative absence from
partial/truncated uncertainty. `Alt+S`, `Alt+T`, and `Alt+P` focus the core
endpoint and strategy controls.

## Verification

- API tests prove ordered streaming, replay, cancellation, typed missing-session
  responses, and background shutdown.
- The real Windows host test executes both synchronous and SSE paths against
  `MedInteropChain`.
- React tests prove reconnect/deduplication, stale locator protection, keyboard
  selection, and candidate-to-session query flow.
