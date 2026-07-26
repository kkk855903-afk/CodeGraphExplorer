# Goal 8 path visualization and architecture context

`PathVisualization` presents the same candidate and selected canonical symbol
through step, virtualized-list, graph, architecture-map, and evidence views.
Changing views does not issue a new query or reset candidate/step selection.
Every boundary is written as text; selected nodes use both a border and
selection state, so color is not the only signal.

The compressed view exposes the number of hidden nodes and the Application
compression reason. The full-path switch reconstructs the ordered intermediate
steps from `collapsedSteps`. Wrapper filtering always retains endpoints,
pinned nodes, non-application roles, and the protected boundary set. This UI
rule supplements (and does not replace) the Application compression invariant.

The React Flow view uses a local ELK layered layout. Each layout generation is
cancelled logically when input or view changes. Only 100 nodes are submitted by
default; larger candidates show an explicit count and a user-controlled
100-node continuation. The list view uses `react-window` for large candidates.
Duplicate/recursive symbols receive a symbol-plus-occurrence graph identity.

The architecture strip groups the expanded path by project/scope, language,
and process/native or other protected boundary. It also reports shared prefix,
shared suffix, and candidate branch counts. Each group drills back to its first
path step and therefore to the same evidence panel.

Breakpoints are rendered in a separately labelled drawer with their structured
reason, message, candidate next symbols, and suggestions. Candidate selection,
exclusion removal, waypoint change, endpoint change, and completeness review
are wired to workbench state rather than presented as inert controls.

## Verification

- Compression tests prove that hidden intermediates can be restored and that
  protected boundaries remain visible when wrappers are hidden.
- A 150-node candidate proves the 100-node initial budget and explicit
  continuation behavior.
- Breakpoint tests exercise candidate actions and textual reason output.
- Graph tests exercise screen-reader labels and shared selection callbacks.
- The standard and full desktop verification scripts cover the production
  bundle, all React checks, contracts, real desktop/MCP E2E, locked restore,
  Release build, vulnerability scans, and the full solution suite.
