import {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
  type CSSProperties,
  type MouseEvent,
} from "react";
import {
  Background,
  Controls,
  MarkerType,
  ReactFlow,
  type Edge,
  type Node,
} from "@xyflow/react";
import { List } from "react-window";
import "@xyflow/react/dist/style.css";
import type {
  BreakpointSuggestion,
  PathCandidate,
  PathStep,
  Symbol,
} from "./api/contracts";
import {
  useI18n,
  type Translate,
} from "./i18n-context";

type ViewMode = "steps" | "list" | "graph";

interface PathVisualizationProps {
  candidate: PathCandidate;
  alternatives: PathCandidate[];
  selectedKey: string | undefined;
  onSelect(step: PathStep): void;
  onBreakpointAction(
    suggestion: BreakpointSuggestion,
    candidate?: Symbol,
  ): void;
}

interface VirtualRowProps {
  steps: PathStep[];
  selectedKey: string | undefined;
  onSelect(step: PathStep): void;
  t: Translate;
}

const protectedBoundary = new Set([
  "Interface",
  "Conditional",
  "Async",
  "Event",
  "Process",
  "Grpc",
  "PInvoke",
  "Native",
  "StateChange",
  "InputOutput",
  "Exception",
]);

function VirtualRow({
  index,
  style,
  ariaAttributes,
  steps,
  selectedKey,
  onSelect,
  t,
}: {
  index: number;
  style: CSSProperties;
  ariaAttributes: {
    "aria-posinset": number;
    "aria-setsize": number;
    role: "listitem";
  };
} & VirtualRowProps) {
  const step = steps[index];
  return (
    <div
      {...ariaAttributes}
      style={style}
      className={
        selectedKey === step.symbol.canonicalKey
          ? "virtual-path-row selected"
          : "virtual-path-row"
      }
    >
      <button onClick={() => onSelect(step)}>
        <span>{Number(step.index) + 1}</span>
        <strong>{step.symbol.displayName}</strong>
        <small>
          {t(step.incomingEdge?.relation ?? "Entry")} · {t(step.boundary)}
        </small>
      </button>
    </div>
  );
}

export function PathVisualization({
  candidate,
  alternatives,
  selectedKey,
  onSelect,
  onBreakpointAction,
}: PathVisualizationProps) {
  const { t } = useI18n();
  const [view, setView] = useState<ViewMode>("steps");
  const [expanded, setExpanded] = useState(false);
  const [hideWrappers, setHideWrappers] = useState(false);
  const [graphLimit, setGraphLimit] = useState(100);
  const [pinned, setPinned] = useState<Set<string>>(new Set());
  const [nodes, setNodes] = useState<Node[]>([]);
  const [edges, setEdges] = useState<Edge[]>([]);
  const [layoutStatus, setLayoutStatus] = useState("Ready");
  const layoutGeneration = useRef(0);

  const expandedSteps = useMemo(
    () => expandCandidate(candidate),
    [candidate],
  );
  const projectedSteps = useMemo(() => {
    const source = expanded ? expandedSteps : candidate.steps;
    if (!hideWrappers || source.length < 3) return source;
    return source.filter((step, index) =>
      index === 0
      || index === source.length - 1
      || pinned.has(step.symbol.canonicalKey)
      || protectedBoundary.has(step.boundary)
      || step.roleKind !== "Application");
  }, [candidate.steps, expanded, expandedSteps, hideWrappers, pinned]);
  const graphSteps = useMemo(
    () => projectedSteps.slice(0, graphLimit),
    [graphLimit, projectedSteps],
  );

  useEffect(() => {
    if (view !== "graph") return;
    let cancelled = false;
    const generation = ++layoutGeneration.current;
    Promise.resolve().then(() => setLayoutStatus(t("Laying out…")));
    import("elkjs/lib/elk.bundled.js").then(async ({ default: ELK }) => {
      const elk = new ELK();
      const layout = await elk.layout({
        id: "root",
        layoutOptions: {
          "elk.algorithm": "layered",
          "elk.direction": "RIGHT",
          "elk.spacing.nodeNode": "42",
          "elk.layered.spacing.nodeNodeBetweenLayers": "74",
        },
        children: graphSteps.map((step, index) => ({
          id: pathNodeId(step, index),
          width: 188,
          height: 72,
        })),
        edges: graphSteps.slice(1).map((step, index) => ({
          id: `edge-${index}`,
          sources: [pathNodeId(graphSteps[index], index)],
          targets: [pathNodeId(step, index + 1)],
        })),
      });
      if (cancelled || generation !== layoutGeneration.current) return;
      const nextNodes: Node[] = graphSteps.map((step, index) => {
        const id = pathNodeId(step, index);
        const positioned = layout.children?.find(
          (item) => item.id === id,
        );
        return {
          id,
          position: {
            x: positioned?.x ?? 0,
            y: positioned?.y ?? 0,
          },
          data: {
            label: (
              <div className="graph-node-label">
                <strong>{step.symbol.displayName}</strong>
                <span>{t(step.symbol.language)} · {t(step.role)}</span>
                <small>{t(step.boundary)}</small>
              </div>
            ),
          },
          className: selectedKey === step.symbol.canonicalKey
            ? "path-graph-node selected"
            : "path-graph-node",
          ariaLabel: t("{name}, {role}, {boundary} boundary", {
            name: step.symbol.displayName,
            role: t(step.role),
            boundary: t(step.boundary),
          }),
        };
      });
      const nextEdges: Edge[] = graphSteps.slice(1).map((step, index) => ({
        id: `edge-${index}`,
        source: pathNodeId(graphSteps[index], index),
        target: pathNodeId(step, index + 1),
        label: t(step.incomingEdge?.relation ?? "next"),
        markerEnd: { type: MarkerType.ArrowClosed },
      }));
      setNodes(nextNodes);
      setEdges(nextEdges);
      setLayoutStatus(t("Showing {count} nodes", {
        count: nextNodes.length,
      }));
    }).catch(() => {
      if (!cancelled && generation === layoutGeneration.current) {
        setLayoutStatus(t("Graph layout unavailable; use the list view."));
      }
    });
    return () => {
      cancelled = true;
    };
  }, [graphLimit, graphSteps, selectedKey, t, view]);

  const selectGraphNode = useCallback(
    (_event: MouseEvent, node: Node) => {
      const step = graphSteps[Number(node.id.split("::").at(-1))];
      if (step) onSelect(step);
    },
    [graphSteps, onSelect],
  );
  const rowKey = useCallback(
    (index: number, data: VirtualRowProps) =>
      pathNodeId(data.steps[index], index),
    [],
  );

  const architecture = useMemo(
    () => architectureGroups(expandedSteps, t),
    [expandedSteps, t],
  );
  const commonPrefix = sharedPrefixLength(alternatives);
  const commonSuffix = sharedSuffixLength(alternatives);

  return (
    <section className="path-visualization">
      <div className="view-toolbar">
        <div aria-label={t("Path view")}>
          {(["steps", "list", "graph"] as const).map((mode) => (
            <button
              key={mode}
              aria-pressed={view === mode}
              onClick={() => setView(mode)}
            >
              {t(mode)}
            </button>
          ))}
        </div>
        <button
          aria-pressed={expanded}
          onClick={() => setExpanded((value) => !value)}
        >
          {expanded ? t("Full path") : t("Compressed path")}
        </button>
        <label>
          <input
            type="checkbox"
            checked={hideWrappers}
            onChange={(event) => setHideWrappers(event.target.checked)}
          />
          {t("Hide allowed wrappers")}
        </label>
      </div>

      {view === "steps" && (
        <ol className="steps">
          {projectedSteps.map((step, index) => (
            <li
              key={pathNodeId(step, index)}
              className={
                step.symbol.canonicalKey === selectedKey
                  ? "selected-step"
                  : ""
              }
            >
              <span className={`language language-${step.symbol.language}`}>
                {t(step.symbol.language)}
              </span>
              <button className="step-main" onClick={() => onSelect(step)}>
                <strong>{step.symbol.displayName}</strong>
                <p>
                  {step.incomingEdge
                    ? `${t(step.incomingEdge.relation)} · ${t(step.incomingEdge.confidence)}`
                    : t(step.role)}
                </p>
                {Number(step.collapsedNodeCount) > 0 && (
                  <small>
                    {step.collapsedNodeCount} {t("hidden")} ·{" "}
                    {t(step.compressionReason)}
                  </small>
                )}
              </button>
              <div className="step-affordances">
                <span className="boundary">{t(step.boundary)}</span>
                <button
                  aria-label={t("Pin {name}", {
                    name: step.symbol.displayName,
                  })}
                  aria-pressed={pinned.has(step.symbol.canonicalKey)}
                  onClick={() => setPinned(toggleSet(
                    pinned,
                    step.symbol.canonicalKey,
                  ))}
                >
                  {t("pin")}
                </button>
              </div>
            </li>
          ))}
        </ol>
      )}

      {view === "list" && (
        <List
          className="virtual-path-list"
          defaultHeight={420}
          rowComponent={VirtualRow}
          rowCount={projectedSteps.length}
          rowHeight={66}
          rowKey={rowKey}
          rowProps={{ steps: projectedSteps, selectedKey, onSelect, t }}
          style={{ height: 420 }}
        />
      )}

      {view === "graph" && (
        <>
          <p className="graph-status" role="status">{layoutStatus}</p>
          <div
            className="path-graph"
            aria-label={t("Path relationship graph")}
          >
            <ReactFlow
              nodes={nodes}
              edges={edges}
              onNodeClick={selectGraphNode}
              nodesDraggable={false}
              nodesConnectable={false}
              fitView
              minZoom={0.25}
              maxZoom={1.5}
            >
              <Background />
              <Controls showInteractive={false} />
            </ReactFlow>
          </div>
          {projectedSteps.length > graphLimit && (
            <div className="graph-budget-warning">
              {t("Graph limited to {limit} of {count} nodes.", {
                limit: graphLimit,
                count: projectedSteps.length,
              })}
              <button
                onClick={() => setGraphLimit((value) =>
                  Math.min(value + 100, projectedSteps.length))}
              >
                {t("Continue with next 100")}
              </button>
            </div>
          )}
        </>
      )}

      <aside
        className="architecture-strip"
        aria-label={t("Path architecture map")}
      >
        <div>
          <strong>{t("Architecture context")}</strong>
          {alternatives.length > 1 && (
            <span>
              {t("{prefix} shared prefix steps · {suffix} shared suffix steps · {branches} branches", {
                prefix: commonPrefix,
                suffix: commonSuffix,
                branches: alternatives.length,
              })}
            </span>
          )}
        </div>
        {architecture.map((group) => (
          <button
            key={group.key}
            onClick={() => onSelect(group.first)}
          >
            <strong>{group.label}</strong>
            <span>{t("{count} steps", { count: group.count })}</span>
          </button>
        ))}
      </aside>

      {candidate.breakpoint && (
        <aside className="branch-drawer" aria-label={t("Path breakpoint")}>
          <strong>{t(candidate.breakpoint.reason)}</strong>
          <p>{t(candidate.breakpoint.message)}</p>
          {candidate.breakpoint.candidateNextSteps.map((symbol) => (
            <button
              key={symbol.canonicalKey}
              onClick={() => onBreakpointAction({
                action: "select-candidate",
                label: t("Continue from {name}", {
                  name: symbol.displayName,
                }),
                candidateCanonicalKey: symbol.canonicalKey,
              }, symbol)}
            >
              {t("Candidate next: {name}", { name: symbol.displayName })}
            </button>
          ))}
          {candidate.breakpoint.suggestions.map((suggestion) => (
            <button
              key={`${suggestion.action}-${suggestion.label}`}
              onClick={() => onBreakpointAction(
                suggestion,
                candidate.breakpoint?.candidateNextSteps.find(
                  (symbol) =>
                    symbol.canonicalKey === suggestion.candidateCanonicalKey,
                ),
              )}
            >
              {t(suggestion.label)}
            </button>
          ))}
        </aside>
      )}
    </section>
  );
}

function expandCandidate(candidate: PathCandidate): PathStep[] {
  return candidate.steps.flatMap((step) => [
    ...step.collapsedSteps.map((collapsed): PathStep => ({
      index: collapsed.originalIndex,
      symbol: collapsed.symbol,
      incomingEdge: collapsed.incomingEdge,
      role: collapsed.roleLabel,
      roleKind: collapsed.role,
      boundary: collapsed.boundary,
      collapsedNodeCount: 0,
      compressionReason: "None",
      collapsedSteps: [],
      evidence: collapsed.evidence,
    })),
    ({
      ...step,
      collapsedNodeCount: 0,
      compressionReason: "None",
      collapsedSteps: [],
    } satisfies PathStep),
  ]).sort((left, right) => Number(left.index) - Number(right.index));
}

function pathNodeId(step: PathStep, index: number) {
  return `${step.symbol.canonicalKey}::${index}`;
}

function toggleSet(values: Set<string>, key: string) {
  const next = new Set(values);
  if (next.has(key)) next.delete(key);
  else next.add(key);
  return next;
}

function architectureGroups(steps: PathStep[], t: Translate) {
  const groups = new Map<string, {
    key: string;
    label: string;
    count: number;
    first: PathStep;
  }>();
  for (const step of steps) {
    const process = protectedBoundary.has(step.boundary)
      ? step.boundary
      : t("In-process");
    const label = [
      step.symbol.project ?? step.symbol.scopeId,
      t(step.symbol.language),
      process,
    ].join(" · ");
    const key = label.toLowerCase();
    const existing = groups.get(key);
    if (existing) existing.count++;
    else groups.set(key, { key, label, count: 1, first: step });
  }
  return [...groups.values()];
}

function sharedPrefixLength(paths: PathCandidate[]) {
  if (paths.length < 2) return paths[0]?.steps.length ?? 0;
  const shortest = Math.min(...paths.map((path) => path.steps.length));
  let index = 0;
  while (index < shortest) {
    const key = paths[0].steps[index].symbol.canonicalKey;
    if (!paths.every(
      (path) => path.steps[index].symbol.canonicalKey === key,
    )) break;
    index++;
  }
  return index;
}

function sharedSuffixLength(paths: PathCandidate[]) {
  if (paths.length < 2) return paths[0]?.steps.length ?? 0;
  const shortest = Math.min(...paths.map((path) => path.steps.length));
  let offset = 1;
  while (offset <= shortest) {
    const key = paths[0].steps.at(-offset)?.symbol.canonicalKey;
    if (!paths.every(
      (path) => path.steps.at(-offset)?.symbol.canonicalKey === key,
    )) break;
    offset++;
  }
  return offset - 1;
}
