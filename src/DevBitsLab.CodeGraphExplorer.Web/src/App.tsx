import {
  useEffect,
  useRef,
  useState,
  type CSSProperties,
  type KeyboardEvent as ReactKeyboardEvent,
  type PointerEvent as ReactPointerEvent,
} from "react";
import type {
  AppInfo,
  BreakpointSuggestion,
  McpHealth,
  PathCandidate,
  PathQuery,
  PathResult,
  PathStep,
  ScopeStatus,
  Symbol,
  SymbolSearchResult,
} from "./api/contracts";
import {
  Locator,
  type LocatorClient,
  type LocatorRole,
} from "./Locator";
import { apiRequest as request } from "./api/http";
import {
  pathSessionClient,
  type PathSessionClient,
} from "./api/pathSessions";
import { SourceEvidence } from "./SourceEvidence";
import { PathVisualization } from "./PathVisualization";
import { SavedWorkspace } from "./SavedWorkspace";
import { LanguageProvider } from "./i18n";
import { useI18n } from "./i18n-context";
import "./styles.css";

export interface DesktopSnapshot {
  meta: AppInfo;
  health: McpHealth;
  scopes: ScopeStatus[];
  path: PathResult;
}

export interface DesktopDataClient {
  load(signal: AbortSignal): Promise<DesktopSnapshot>;
  refreshScopes?(
    signal: AbortSignal,
  ): Promise<ScopeStatus[]>;
}

export interface DesktopPathClient {
  query(
    scopeId: string,
    start: Symbol,
    target: Symbol | undefined,
    signal: AbortSignal,
  ): Promise<PathResult>;
}

const defaultQuery: PathQuery = {
  scopeId: "default",
  from: {
    canonicalKey: null,
    query: null,
  },
  to: null,
  strategy: "KeyBoundaries",
  maxDepth: 8,
  maxCandidates: 10,
  mustPass: [],
  excludedModules: [],
};

const workspaceColumnsStorageKey = "code-graph-explorer.workspace-columns";
const workspaceHandleWidth = 28;
const workspaceMinimums = {
  left: 190,
  center: 420,
  right: 220,
};

interface WorkspaceColumns {
  left: number;
  center: number;
  right: number;
}

const desktopDataClient: DesktopDataClient = {
  async load(signal) {
    const [meta, health, scopes] = await Promise.all([
      request<AppInfo>("/api/v1/meta", signal),
      request<McpHealth>("/api/v1/health/mcp", signal),
      request<ScopeStatus[]>("/api/v1/scopes", signal),
    ]);
    const activeScope = scopes.find((scope) => scope.id === "default")
      ?? scopes[0];
    const path = initialPath(activeScope);
    return { meta, health, scopes, path };
  },
  refreshScopes(signal) {
    return request<ScopeStatus[]>("/api/v1/scopes", signal);
  },
};

const desktopLocatorClient: LocatorClient = {
  search(scopeId, value, offset, signal) {
    const params = new URLSearchParams({
      scopeId,
      offset: String(offset),
      limit: "25",
    });
    if (value.toLowerCase().startsWith("file:")) {
      params.set("fileHint", value.slice(5).trim());
    } else {
      params.set("query", value);
    }
    return request<SymbolSearchResult>(
      `/api/v1/symbols/search?${params}`,
      signal,
    );
  },
};

const desktopPathClient: DesktopPathClient = {
  query(scopeId, start, target, signal) {
    return request<PathResult>("/api/v1/paths", signal, {
      method: "POST",
      body: JSON.stringify({
        ...defaultQuery,
        scopeId,
        from: { canonicalKey: start.canonicalKey, query: null },
        to: target
          ? { canonicalKey: target.canonicalKey, query: null }
          : null,
      }),
    });
  },
};

function readRecentTargets(): Symbol[] {
  try {
    return JSON.parse(
      window.sessionStorage.getItem("locator.recent-targets") ?? "[]",
    ) as Symbol[];
  } catch {
    return [];
  }
}

interface AppProps {
  client?: DesktopDataClient;
  locatorClient?: LocatorClient;
  pathClient?: DesktopPathClient;
  sessionClient?: PathSessionClient;
}

export function App(props: AppProps) {
  return (
    <LanguageProvider>
      <AppContent {...props} />
    </LanguageProvider>
  );
}

function AppContent({
  client = desktopDataClient,
  locatorClient = desktopLocatorClient,
  pathClient = desktopPathClient,
  sessionClient = pathSessionClient,
}: AppProps) {
  const { language, setLanguage, t } = useI18n();
  const [snapshot, setSnapshot] = useState<DesktopSnapshot>();
  const [error, setError] = useState<string>();
  const [start, setStart] = useState<Symbol>();
  const [target, setTarget] = useState<Symbol>();
  const [activePath, setActivePath] = useState<PathResult>();
  const [pathBusy, setPathBusy] = useState(false);
  const [recommendBusy, setRecommendBusy] = useState(false);
  const [pathError, setPathError] = useState<string>();
  const [terminalCandidates, setTerminalCandidates] = useState<Symbol[]>([]);
  const [recentTargets, setRecentTargets] = useState(readRecentTargets);
  const [strategy, setStrategy] =
    useState<PathQuery["strategy"]>("KeyBoundaries");
  const [maxDepth, setMaxDepth] = useState(8);
  const [maxCandidates, setMaxCandidates] = useState(10);
  const [mustPass, setMustPass] = useState("");
  const [excludedModules, setExcludedModules] = useState("");
  const [selectedCandidate, setSelectedCandidate] = useState(0);
  const [selectedVisualStep, setSelectedVisualStep] =
    useState<PathStep>();
  const [pathStatus, setPathStatus] = useState("Ready");
  const [sessionId, setSessionId] = useState<string>();
  const [view, setView] = useState<"path" | "saved">("path");
  const [workspaceColumns, setWorkspaceColumns] = useState(
    readWorkspaceColumns,
  );
  const [resizingWorkspace, setResizingWorkspace] = useState(false);
  const runGeneration = useRef(0);
  const streamCancellation = useRef<AbortController | undefined>(undefined);
  const strategyInput = useRef<HTMLSelectElement>(null);
  const workspace = useRef<HTMLElement>(null);

  useEffect(() => {
    const cancellation = new AbortController();
    client
      .load(cancellation.signal)
      .then((value) => {
        setSnapshot(value);
        setActivePath(value.path);
      })
      .catch((reason: unknown) => {
        if (!cancellation.signal.aborted) {
          setError(
            reason instanceof Error ? reason.message : "Desktop load failed.",
          );
        }
      });
    window.chrome?.webview?.postMessage("desktop.handshake");
    return () => cancellation.abort();
  }, [client]);

  const scopeIndexing = snapshot?.scopes.some(
    (scope) => scope.status === "Indexing",
  ) ?? false;
  useEffect(() => {
    if (!scopeIndexing || !client.refreshScopes) return;
    const cancellation = new AbortController();
    let refreshing = false;
    const refresh = async () => {
      if (refreshing) return;
      refreshing = true;
      try {
        const scopes = await client.refreshScopes!(
          cancellation.signal,
        );
        if (cancellation.signal.aborted) return;
        setSnapshot((current) => current
          ? { ...current, scopes }
          : current);
        const activeScope = scopes.find((scope) => scope.id === "default")
          ?? scopes[0];
        setActivePath((current) => current?.queryId === "initial"
          ? initialPath(activeScope)
          : current);
      } catch {
        // The next polling tick retries transient status refresh failures.
      } finally {
        refreshing = false;
      }
    };
    void refresh();
    const timer = window.setInterval(refresh, 1_000);
    return () => {
      cancellation.abort();
      window.clearInterval(timer);
    };
  }, [client, scopeIndexing]);

  useEffect(() => {
    const focusStrategy = (event: KeyboardEvent) => {
      if (event.altKey && event.key.toLowerCase() === "p") {
        event.preventDefault();
        strategyInput.current?.focus();
      }
    };
    window.addEventListener("keydown", focusStrategy);
    return () => {
      window.removeEventListener("keydown", focusStrategy);
      streamCancellation.current?.abort();
    };
  }, []);

  useEffect(() => {
    window.localStorage.setItem(
      workspaceColumnsStorageKey,
      JSON.stringify(workspaceColumns),
    );
  }, [workspaceColumns]);

  if (error) {
    return (
      <main className="center-state">
        <p className="eyebrow">{t("Startup failed")}</p>
        <h1>{t("Code Graph Explorer could not load")}</h1>
        <p>{t(error)}</p>
      </main>
    );
  }
  if (!snapshot) {
    return (
      <main className="center-state" aria-busy="true">
        <p className="eyebrow">Code Graph Explorer</p>
        <h1>{t("Connecting to the local evidence graph…")}</h1>
      </main>
    );
  }

  const scope = snapshot.scopes[0];
  const currentPath = activePath ?? snapshot.path;
  const candidate = currentPath.paths[selectedCandidate]
    ?? currentPath.paths[0];
  const selectedStep = selectedVisualStep ?? candidate?.steps[0];
  const completeness = currentPath.completeness;
  function choose(role: LocatorRole, symbol: Symbol) {
    if (role === "start") setStart(symbol);
    else {
      setTarget(symbol);
      const next = [
        symbol,
        ...recentTargets.filter(
          (item) => item.canonicalKey !== symbol.canonicalKey,
        ),
      ].slice(0, 4);
      setRecentTargets(next);
      window.sessionStorage.setItem(
        "locator.recent-targets",
        JSON.stringify(next),
      );
    }
  }

  async function executePath(recommendTerminal: boolean) {
    if (!start) return;
    const cancellation = new AbortController();
    setPathBusy(true);
    setRecommendBusy(recommendTerminal);
    setPathError(undefined);
    setTerminalCandidates([]);
    if (recommendTerminal) {
      setPathStatus(t("Finding recommended terminals…"));
    }
    try {
      const next = await pathClient.query(
        scope?.id ?? start.scopeId,
        start,
        recommendTerminal ? undefined : target,
        cancellation.signal,
      );
      if (recommendTerminal) {
        const recommendations = next.paths
          .map((path) => path.steps.at(-1)?.symbol)
          .filter((symbol): symbol is Symbol => Boolean(symbol))
          .filter((symbol, index, all) => all.findIndex(
            (item) => item.canonicalKey === symbol.canonicalKey,
          ) === index);
        setTerminalCandidates(recommendations);
        if (recommendations.length === 0) {
          setActivePath(next);
          setSelectedCandidate(0);
          setSelectedVisualStep(undefined);
          setPathError(t(
            next.completeness.partial
              ? "No terminal can be recommended until indexing completes."
              : "No evidence-backed terminal was found from this start.",
          ));
        }
      } else {
        setActivePath(next);
      }
    } catch (reason) {
      setPathError(
        reason instanceof Error ? reason.message : t("Path query failed."),
      );
    } finally {
      setRecommendBusy(false);
      setPathBusy(false);
    }
  }

  function applyBreakpointAction(
    suggestion: BreakpointSuggestion,
    next?: Symbol,
  ) {
    switch (suggestion.action) {
      case "select-candidate":
        if (next) setTarget(next);
        break;
      case "remove-exclusion":
        setExcludedModules("");
        break;
      case "change-waypoint":
        setMustPass("");
        break;
      case "change-endpoint":
        setTarget(undefined);
        break;
      case "inspect-completeness":
        setPathError(
          t("Review the scope completeness warning before widening query limits."),
        );
        break;
      default:
        setPathError(t("Suggested action: {label}", {
          label: suggestion.label,
        }));
    }
  }

  function selectedQuery(): PathQuery {
    return {
      scopeId: scope?.id ?? start?.scopeId ?? "default",
      from: {
        canonicalKey: start?.canonicalKey ?? null,
        query: null,
      },
      to: target
        ? { canonicalKey: target.canonicalKey, query: null }
        : null,
      strategy,
      maxDepth,
      maxCandidates,
      mustPass: mustPass.split(",").map((item) => item.trim()).filter(Boolean),
      excludedModules: excludedModules
        .split(",")
        .map((item) => item.trim())
        .filter(Boolean),
    };
  }

  async function executeSelectedPath() {
    if (!start || !target) return;
    streamCancellation.current?.abort();
    const cancellation = new AbortController();
    streamCancellation.current = cancellation;
    const generation = ++runGeneration.current;
    const query = selectedQuery();
    const candidates: PathCandidate[] = [];
    setPathBusy(true);
    setPathError(undefined);
    setPathStatus(t("Starting"));
    setSelectedCandidate(0);
    setSelectedVisualStep(undefined);
    try {
      const session = await sessionClient.start(query, cancellation.signal);
      if (generation !== runGeneration.current) return;
      setSessionId(session.queryId);
      await sessionClient.events(
        session,
        (event) => {
          if (generation !== runGeneration.current) return;
          setPathStatus(event.message);
          if (event.candidate) {
            const existing = candidates.findIndex(
              (item) => item.id === event.candidate?.id,
            );
            if (existing >= 0) candidates[existing] = event.candidate;
            else candidates.push(event.candidate);
          }
          if (event.candidate || event.completeness) {
            setActivePath((previous) => ({
              queryId: session.queryId,
              query,
              paths: [...candidates],
              ambiguity: null,
              completeness: event.completeness
                ?? previous?.completeness
                ?? currentPath.completeness,
            }));
          }
          if (event.kind === "Cancelled") {
            setPathError(t("Path query cancelled."));
          } else if (event.kind === "Failed") {
            setPathError(t(event.message));
          }
        },
        cancellation.signal,
      );
    } catch (reason) {
      if (!cancellation.signal.aborted
          && generation === runGeneration.current) {
        setPathError(
          reason instanceof Error ? reason.message : t("Path query failed."),
        );
      }
    } finally {
      if (generation === runGeneration.current) {
        setPathBusy(false);
        setSessionId(undefined);
      }
    }
  }

  async function cancelSelectedPath() {
    const activeSession = sessionId;
    if (!activeSession) return;
    ++runGeneration.current;
    const cancellation = new AbortController();
    try {
      await sessionClient.cancel(activeSession, cancellation.signal);
    } finally {
      streamCancellation.current?.abort();
      setPathBusy(false);
      setSessionId(undefined);
      setPathStatus(t("Cancelled"));
      setPathError(t("Path query cancelled."));
    }
  }

  function resizeWorkspace(
    boundary: "left" | "right",
    clientX: number,
  ) {
    const bounds = workspace.current?.getBoundingClientRect();
    if (!bounds) return;
    const usableWidth = Math.max(1, bounds.width - workspaceHandleWidth);
    if (boundary === "left") {
      updateWorkspaceBoundary(
        "left",
        ((clientX - bounds.left) / usableWidth) * 100,
        usableWidth,
      );
    } else {
      updateWorkspaceBoundary(
        "right",
        ((bounds.right - clientX) / usableWidth) * 100,
        usableWidth,
      );
    }
  }

  function updateWorkspaceBoundary(
    boundary: "left" | "right",
    value: number,
    width = workspaceWidth(
      workspace.current?.getBoundingClientRect().width ?? 0,
    ),
  ) {
    setWorkspaceColumns((current) => constrainWorkspaceColumns(
      boundary,
      value,
      current,
      width,
    ));
  }

  function resizeWithKeyboard(
    boundary: "left" | "right",
    event: ReactKeyboardEvent<HTMLDivElement>,
  ) {
    if (event.key !== "ArrowLeft" && event.key !== "ArrowRight") return;
    event.preventDefault();
    const step = event.shiftKey ? 5 : 1;
    const direction = event.key === "ArrowRight" ? 1 : -1;
    const current = boundary === "left"
      ? workspaceColumns.left
      : workspaceColumns.right;
    updateWorkspaceBoundary(
      boundary,
      current + (boundary === "left" ? direction : -direction) * step,
    );
  }

  function beginResize(
    event: ReactPointerEvent<HTMLDivElement>,
  ) {
    event.currentTarget.setPointerCapture(event.pointerId);
    setResizingWorkspace(true);
  }

  function finishResize(
    event: ReactPointerEvent<HTMLDivElement>,
  ) {
    if (event.currentTarget.hasPointerCapture(event.pointerId)) {
      event.currentTarget.releasePointerCapture(event.pointerId);
    }
    setResizingWorkspace(false);
  }

  const workspaceStyle = {
    "--workspace-left": `${workspaceColumns.left}fr`,
    "--workspace-center": `${workspaceColumns.center}fr`,
    "--workspace-right": `${workspaceColumns.right}fr`,
  } as CSSProperties;

  return (
    <main className="app-shell">
      <header>
        <div>
          <p className="eyebrow">Code Graph Explorer</p>
          <h1>{view === "path"
            ? t("Execution path")
            : t("Saved investigations")}</h1>
        </div>
        <div className="status-cluster">
          <Locator
            scopes={snapshot.scopes}
            client={locatorClient}
            onChoose={choose}
          />
          <span className="status-dot" />
          MCP {t(snapshot.health.state)}
          <span className="version">v{snapshot.meta.productVersion}</span>
          <label className="language-switcher">
            <span>{t("Language")}</span>
            <select
              aria-label={t("Language")}
              value={language}
              onChange={(event) => setLanguage(
                event.target.value as "en" | "zh-CN",
              )}
            >
              <option value="en">{t("English")}</option>
              <option value="zh-CN">{t("Chinese")}</option>
            </select>
          </label>
        </div>
      </header>

      <nav aria-label={t("Primary")}>
        <button
          className={view === "path" ? "active" : ""}
          onClick={() => setView("path")}
        >
          {t("Path")}
        </button>
        <span>{t("Evidence")}</span>
        <button
          className={view === "saved" ? "active" : ""}
          onClick={() => setView("saved")}
        >
          {t("Saved")}
        </button>
      </nav>

      {view === "saved" ? (
        <SavedWorkspace
          currentPath={currentPath}
          indexVersion={scope?.lastIndexedAt ?? undefined}
          onOpen={(path) => {
            setActivePath(path);
            setSelectedCandidate(0);
            setSelectedVisualStep(undefined);
            setView("path");
          }}
        />
      ) : (
        <section
          ref={workspace}
          className={resizingWorkspace
            ? "workspace is-resizing"
            : "workspace"}
          style={workspaceStyle}
        >
        <aside className="panel context-panel">
          <p className="panel-label">{t("Scope")}</p>
          <h2>{scope?.name ?? t("No scope")}</h2>
          <dl>
            <div>
              <dt>{t("Index")}</dt>
              <dd>{t(scope?.status ?? "Unknown")}</dd>
            </div>
            <div>
              <dt>{t("Projects")}</dt>
              <dd>{scope?.projectCount ?? 0}</dd>
            </div>
            <div>
              <dt>API</dt>
              <dd>{snapshot.meta.apiVersion}</dd>
            </div>
          </dl>
          {scope?.completeness.partial && (
            <p className="warning">
              {t("Index is partial; results may be incomplete.")}
            </p>
          )}
          <p className="panel-label selection-title">{t("Start")}</p>
          <p className="selection-value">
            {start?.displayName ?? t("Choose with Ctrl+K")}
          </p>
          <p className="panel-label selection-title">{t("Target")}</p>
          <p className="selection-value">
            {target?.displayName ?? t("Choose or recommend a terminal")}
          </p>
          {recentTargets.length > 0 && (
            <div className="recent-targets">
              <span>{t("Recent")}</span>
              {recentTargets.map((item) => (
                <button
                  key={item.canonicalKey}
                  onClick={() => setTarget(item)}
                >
                  {item.displayName}
                </button>
              ))}
            </div>
          )}
          <div className="selection-actions">
            <button
              disabled={!start || pathBusy}
              onClick={() => executePath(true)}
            >
              {t(recommendBusy
                ? "Finding recommended terminals…"
                : "Recommend terminal")}
            </button>
            <button
              disabled={!start || !target || pathBusy}
              onClick={executeSelectedPath}
            >
              {t("Run selected path")}
            </button>
            {pathBusy && sessionId && (
              <button className="cancel-button" onClick={cancelSelectedPath}>
                {t("Cancel query")}
              </button>
            )}
          </div>
          <div className="path-options">
            <label>
              {t("Strategy")}
              <select
                ref={strategyInput}
                value={strategy}
                onChange={(event) => setStrategy(
                  event.target.value as PathQuery["strategy"],
                )}
              >
                <option value="Shortest">{t("Shortest")}</option>
                <option value="HighestConfidence">
                  {t("Highest confidence")}
                </option>
                <option value="KeyBoundaries">{t("Key boundaries")}</option>
              </select>
            </label>
            <div className="numeric-options">
              <label>
                {t("Depth")}
                <input
                  type="number"
                  min="1"
                  max="12"
                  value={maxDepth}
                  onChange={(event) => setMaxDepth(event.target.valueAsNumber)}
                />
              </label>
              <label>
                {t("Candidates")}
                <input
                  type="number"
                  min="1"
                  max="25"
                  value={maxCandidates}
                  onChange={(event) =>
                    setMaxCandidates(event.target.valueAsNumber)}
                />
              </label>
            </div>
            <label>
              {t("Must pass")}
              <input
                value={mustPass}
                onChange={(event) => setMustPass(event.target.value)}
                placeholder={t("module or canonical key")}
              />
            </label>
            <label>
              {t("Exclude modules")}
              <input
                value={excludedModules}
                onChange={(event) => setExcludedModules(event.target.value)}
                placeholder="Generated, Legacy"
              />
            </label>
          </div>
          {pathBusy && (
            <p className="muted" role="status">
              {t(pathStatus)}
            </p>
          )}
          {pathError && <p className="warning">{pathError}</p>}
          {terminalCandidates.length > 0 && (
            <div className="terminal-candidates">
              <p className="panel-label">{t("Recommended terminals")}</p>
              {terminalCandidates.map((terminal) => (
                <button
                  key={terminal.canonicalKey}
                  onClick={() => setTarget(terminal)}
                >
                  {terminal.displayName}
                </button>
              ))}
            </div>
          )}
        </aside>

        <div
          className="workspace-resizer"
          role="separator"
          aria-label={t("Resize scope and path panels")}
          aria-orientation="vertical"
          aria-valuemin={0}
          aria-valuemax={100}
          aria-valuenow={Math.round(workspaceColumns.left)}
          tabIndex={0}
          onPointerDown={beginResize}
          onPointerMove={(event) => {
            if (event.currentTarget.hasPointerCapture(event.pointerId)) {
              resizeWorkspace("left", event.clientX);
            }
          }}
          onPointerUp={finishResize}
          onPointerCancel={finishResize}
          onKeyDown={(event) => resizeWithKeyboard("left", event)}
        />

        <section className="panel path-panel" aria-label={t("Golden path")}>
          <div className="panel-heading">
            <div>
              <p className="panel-label">{t("Preset golden query")}</p>
              <h2>{candidate
                ? t("{count} visible steps", {
                    count: candidate.steps.length,
                  })
                : t("Breakpoint")}</h2>
            </div>
            <span className="strategy">{t(currentPath.query.strategy)}</span>
          </div>
          {currentPath.paths.length > 1 && (
            <div className="candidate-tabs" aria-label={t("Path candidates")}>
              {currentPath.paths.map((path, index) => (
                <button
                  key={path.id}
                  aria-pressed={index === selectedCandidate}
                  onClick={() => {
                    setSelectedCandidate(index);
                    setSelectedVisualStep(undefined);
                  }}
                >
                  #{path.rank} · {Number(path.score.total).toFixed(2)}
                </button>
              ))}
            </div>
          )}
          {candidate && (
            <PathVisualization
              candidate={candidate}
              alternatives={currentPath.paths}
              selectedKey={selectedStep?.symbol.canonicalKey}
              onSelect={setSelectedVisualStep}
              onBreakpointAction={applyBreakpointAction}
            />
          )}
          {!candidate && !pathBusy && !start && (
            <div className="empty-path">
              {t("Select a start and target to run a path query.")}
            </div>
          )}
          {!candidate && !pathBusy && start && (
            <div className="empty-path">
              {completeness.absenceAuthoritative
                ? t("No evidence-backed path exists within the selected constraints.")
                : t("No path is proven yet; the partial or truncated index cannot make an authoritative absence claim.")}
            </div>
          )}
        </section>

        <div
          className="workspace-resizer"
          role="separator"
          aria-label={t("Resize path and evidence panels")}
          aria-orientation="vertical"
          aria-valuemin={0}
          aria-valuemax={100}
          aria-valuenow={Math.round(100 - workspaceColumns.right)}
          tabIndex={0}
          onPointerDown={beginResize}
          onPointerMove={(event) => {
            if (event.currentTarget.hasPointerCapture(event.pointerId)) {
              resizeWorkspace("right", event.clientX);
            }
          }}
          onPointerUp={finishResize}
          onPointerCancel={finishResize}
          onKeyDown={(event) => resizeWithKeyboard("right", event)}
        />

        <aside className="panel evidence-panel">
          <p className="panel-label">{t("Selected step")}</p>
          <h2>{selectedStep?.symbol.displayName ?? t("No step selected")}</h2>
          {selectedStep && (
            <dl className="step-summary">
              <div>
                <dt>{t("Role")}</dt>
                <dd>{t(selectedStep.role)}</dd>
              </div>
              <div>
                <dt>{t("Boundary")}</dt>
                <dd>{t(selectedStep.boundary)}</dd>
              </div>
              <div>
                <dt>{t("Relation")}</dt>
                <dd>{t(selectedStep.incomingEdge?.relation ?? "Entry")}</dd>
              </div>
              <div>
                <dt>{t("Confidence")}</dt>
                <dd>{t(selectedStep.incomingEdge?.confidence ?? "Exact")}</dd>
              </div>
              <div>
                <dt>{t("Location")}</dt>
                <dd>
                  {selectedStep.symbol.definition.filePath}:
                  {selectedStep.symbol.definition.startLine}
                </dd>
              </div>
            </dl>
          )}
          <SourceEvidence step={selectedStep} />
          <p className="panel-label">{t("Completeness")}</p>
          <h2>{t(completeness.status)}</h2>
          <div className="meter">
            <span
              style={{
                width: completeness.partial || completeness.truncated
                  ? "62%"
                  : "100%",
              }}
            />
          </div>
          <ul>
            <li>{t("Partial")}: {t(String(completeness.partial))}</li>
            <li>{t("Truncated")}: {t(String(completeness.truncated))}</li>
            <li>
              {t("Absence authoritative")}:{" "}
              {t(String(completeness.absenceAuthoritative))}
            </li>
          </ul>
          <p className="panel-label evidence-title">
            {t("First-step evidence")}
          </p>
          <p className="muted">
            {selectedStep?.evidence[0]?.producer ??
              t("No occurrence evidence returned.")}
          </p>
          {candidate && (
            <>
              <p className="panel-label evidence-title">{t("Why this rank")}</p>
              <ul className="score-factors">
                {candidate.score.factors.map((factor) => (
                  <li key={factor.name}>
                    <strong>{t(factor.name)}</strong>:{" "}
                    {Number(factor.value).toFixed(2)}
                    <span>{t(factor.explanation)}</span>
                  </li>
                ))}
              </ul>
            </>
          )}
        </aside>
        </section>
      )}
    </main>
  );
}

function initialPath(scope: ScopeStatus | undefined): PathResult {
  const completeness = scope?.completeness ?? {
    status: "unknown",
    partial: true,
    truncated: false,
    absenceAuthoritative: false,
    retainedLastGood: false,
    projections: [],
    failures: [],
  };
  return {
    queryId: "initial",
    query: {
      ...defaultQuery,
      scopeId: scope?.id ?? "default",
    },
    paths: [],
    ambiguity: null,
    completeness,
  };
}

function readWorkspaceColumns(): WorkspaceColumns {
  try {
    const stored = JSON.parse(
      window.localStorage.getItem(workspaceColumnsStorageKey) ?? "null",
    ) as Partial<WorkspaceColumns> | null;
    if (stored
      && Number.isFinite(stored.left)
      && Number.isFinite(stored.center)
      && Number.isFinite(stored.right)
      && Number(stored.left) > 0
      && Number(stored.center) > 0
      && Number(stored.right) > 0) {
      const total = Number(stored.left)
        + Number(stored.center)
        + Number(stored.right);
      return {
        left: Number(stored.left) / total * 100,
        center: Number(stored.center) / total * 100,
        right: Number(stored.right) / total * 100,
      };
    }
  } catch {
    // Ignore malformed local preferences and use the balanced default.
  }
  return { left: 15, center: 70, right: 15 };
}

function constrainWorkspaceColumns(
  boundary: "left" | "right",
  value: number,
  current: WorkspaceColumns,
  usableWidth: number,
): WorkspaceColumns {
  const minimumLeft = workspaceMinimums.left / usableWidth * 100;
  const minimumCenter = workspaceMinimums.center / usableWidth * 100;
  const minimumRight = workspaceMinimums.right / usableWidth * 100;
  if (boundary === "left") {
    const left = clamp(
      value,
      minimumLeft,
      100 - current.right - minimumCenter,
    );
    return {
      left,
      center: 100 - left - current.right,
      right: current.right,
    };
  }
  const right = clamp(
    value,
    minimumRight,
    100 - current.left - minimumCenter,
  );
  return {
    left: current.left,
    center: 100 - current.left - right,
    right,
  };
}

function clamp(value: number, minimum: number, maximum: number) {
  return Math.min(Math.max(value, minimum), maximum);
}

function workspaceWidth(measuredWidth: number) {
  return Math.max(
    1,
    (measuredWidth > workspaceHandleWidth
      ? measuredWidth
      : window.innerWidth) - workspaceHandleWidth,
  );
}
