import {
  useEffect,
  useMemo,
  useRef,
  useState,
} from "react";
import "../node_modules/monaco-editor/min/vs/editor/editor.main.css";
import type {
  PathStep,
  SourceSegment,
} from "./api/contracts";
import { apiRequest } from "./api/http";
import { useI18n } from "./i18n-context";

export interface SourceClient {
  read(
    scopeId: string,
    filePath: string,
    startLine: number,
    endLine: number,
    signal: AbortSignal,
  ): Promise<SourceSegment>;
}

const sourceClient: SourceClient = {
  read(scopeId, filePath, startLine, endLine, signal) {
    return apiRequest<SourceSegment>(
      "/api/v1/source",
      signal,
      {
        method: "POST",
        body: JSON.stringify({
          scopeId,
          filePath,
          startLine,
          endLine,
        }),
      },
    );
  },
};

interface SourceEvidenceProps {
  step: PathStep | undefined;
  client?: SourceClient;
}

interface BridgeResponse {
  type: "ide.open.result";
  requestId: string;
  success: boolean;
  code: string;
  message: string;
}

export function SourceEvidence({
  step,
  client = sourceClient,
}: SourceEvidenceProps) {
  const { t } = useI18n();
  const occurrences = useMemo(
    () => {
      if (!step) return [];
      const ranges = [step.symbol.definition];
      const seen = new Set(ranges.map(rangeKey));
      for (const evidence of step.evidence) {
        const key = rangeKey(evidence.range);
        if (seen.has(key)) continue;
        seen.add(key);
        ranges.push(evidence.range);
      }
      return ranges;
    },
    [step],
  );
  const stepKey = step?.symbol.canonicalKey;
  const [occurrenceSelection, setOccurrenceSelection] = useState({
    stepKey,
    index: 0,
  });
  const occurrenceIndex = occurrenceSelection.stepKey === stepKey
    ? occurrenceSelection.index
    : 0;
  const occurrence = occurrences[occurrenceIndex] ?? occurrences[0];
  const requestKey = step && occurrence
    ? `${step.symbol.canonicalKey}:${occurrence.filePath}:${occurrence.startLine}:${occurrence.endLine}`
    : "";
  const [segment, setSegment] = useState<SourceSegment>();
  const [loadedKey, setLoadedKey] = useState("");
  const [error, setError] = useState<string>();
  const [loading, setLoading] = useState(false);
  const [editor, setEditor] = useState("vscode");
  const [bridgeStatus, setBridgeStatus] = useState<string>();
  const monacoHost = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!step || !occurrence) return;
    const cancellation = new AbortController();
    const startLine = Math.max(1, Number(occurrence.startLine) - 4);
    const endLine = Math.min(
      startLine + 399,
      Number(occurrence.endLine) + 4,
    );
    Promise.resolve().then(() => {
      setLoading(true);
      setError(undefined);
    });
    client.read(
      step.symbol.scopeId,
      occurrence.filePath,
      startLine,
      endLine,
      cancellation.signal,
    ).then((value) => {
      if (!cancellation.signal.aborted) {
        setSegment(value);
        setLoadedKey(requestKey);
      }
    }).catch((reason: unknown) => {
      if (!cancellation.signal.aborted) {
        setError(
          reason instanceof Error
            ? reason.message
            : "Source preview failed.",
        );
      }
    }).finally(() => {
      if (!cancellation.signal.aborted) setLoading(false);
    });
    return () => cancellation.abort();
  }, [client, occurrence, requestKey, step]);

  const visibleSegment = loadedKey === requestKey ? segment : undefined;
  useEffect(() => {
    if (!visibleSegment || !monacoHost.current || !occurrence) return;
    let disposed = false;
    let disposeEditor: (() => void) | undefined;
    import(
      "../node_modules/monaco-editor/esm/vs/editor/editor.api.js"
    ).then((monaco) => {
      if (disposed || !monacoHost.current) return;
      const instance = monaco.editor.create(monacoHost.current, {
        value: visibleSegment.content,
        language: languageFor(step?.symbol.language),
        readOnly: true,
        domReadOnly: true,
        automaticLayout: true,
        minimap: { enabled: false },
        scrollBeyondLastLine: false,
        lineNumbers: (line: number) =>
          String(Number(visibleSegment.startLine) + line - 1),
        ariaLabel: t("Read-only source evidence"),
        theme: "vs-dark",
      });
      const firstLine = Math.max(
        1,
        Number(occurrence.startLine) - Number(visibleSegment.startLine) + 1,
      );
      const lastLine = Math.max(
        firstLine,
        Number(occurrence.endLine) - Number(visibleSegment.startLine) + 1,
      );
      instance.createDecorationsCollection([{
        range: new monaco.Range(firstLine, 1, lastLine, 1),
        options: {
          isWholeLine: true,
          className: "evidence-highlight",
          overviewRuler: {
            color: "#42d3ff",
            position: monaco.editor.OverviewRulerLane.Full,
          },
        },
      }]);
      instance.revealLineInCenter(firstLine);
      disposeEditor = () => instance.dispose();
    });
    return () => {
      disposed = true;
      disposeEditor?.();
    };
  }, [occurrence, step?.symbol.language, t, visibleSegment]);

  useEffect(() => {
    const webview = window.chrome?.webview;
    if (!webview) return;
    const receive = (event: { data: unknown }) => {
      if (isBridgeResponse(event.data)) {
        setBridgeStatus(event.data.message);
      }
    };
    webview.addEventListener("message", receive);
    return () => webview.removeEventListener("message", receive);
  }, []);

  function openInIde() {
    if (!step || !occurrence) return;
    const webview = window.chrome?.webview;
    if (!webview) {
      setBridgeStatus(t("IDE opening is available only in the desktop app."));
      return;
    }
    setBridgeStatus(t("Opening in IDE…"));
    webview.postMessage(JSON.stringify({
      command: "ide.open",
      requestId: crypto.randomUUID(),
      editor,
      scopeId: step.symbol.scopeId,
      filePath: occurrence.filePath,
      line: occurrence.startLine,
      column: occurrence.startColumn,
    }));
  }

  if (!step) {
    return (
      <p className="muted">
        {t("Select a path step to view source evidence.")}
      </p>
    );
  }

  return (
    <section className="source-evidence" aria-label={t("Source evidence")}>
      {occurrences.length > 1 && (
        <div
          className="occurrence-tabs"
          aria-label={t("Evidence occurrences")}
        >
          {occurrences.map((item, index) => (
            <button
              key={`${item.filePath}:${item.startLine}:${item.startColumn}`}
              aria-pressed={index === occurrenceIndex}
              onClick={() => setOccurrenceSelection({
                stepKey,
                index,
              })}
            >
              {index === 0
                ? t("Definition")
                : `${t("Evidence")} ${index}`}
            </button>
          ))}
        </div>
      )}
      {loading && (
        <p className="muted" role="status">{t("Loading source…")}</p>
      )}
      {error && <p className="warning">{t(error)}</p>}
      {visibleSegment && (
        <>
          {visibleSegment.mayBeNewerThanIndex && (
            <p className="persistent-warning">
              {t("This file is newer than the index; the highlighted range may be stale.")}
            </p>
          )}
          <div ref={monacoHost} className="monaco-evidence" />
          <dl className="source-version">
            <div>
              <dt>{t("File")}</dt>
              <dd>{visibleSegment.filePath}</dd>
            </div>
            <div>
              <dt>{t("Version")}</dt>
              <dd>{visibleSegment.sha256.slice(0, 12)}</dd>
            </div>
          </dl>
          <div className="ide-actions">
            <select
              aria-label="IDE"
              value={editor}
              onChange={(event) => setEditor(event.target.value)}
            >
              <option value="vscode">VS Code</option>
              <option value="visual-studio">Visual Studio</option>
              <option value="rider">Rider</option>
            </select>
            <button onClick={openInIde}>{t("Open at line")}</button>
          </div>
          {bridgeStatus && (
            <p className="muted" role="status">{t(bridgeStatus)}</p>
          )}
        </>
      )}
    </section>
  );
}

function languageFor(language: string | undefined) {
  return language === "csharp"
    ? "csharp"
    : language === "cpp" || language === "c"
      ? "cpp"
      : language === "xaml"
        ? "xml"
        : "plaintext";
}

function rangeKey(range: PathStep["symbol"]["definition"]) {
  return [
    range.filePath,
    range.startLine,
    range.startColumn,
    range.endLine,
    range.endColumn,
  ].join(":");
}

function isBridgeResponse(value: unknown): value is BridgeResponse {
  return Boolean(
    value
      && typeof value === "object"
      && "type" in value
      && value.type === "ide.open.result"
      && "message" in value
      && typeof value.message === "string",
  );
}
