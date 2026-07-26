import { useCallback, useEffect, useState } from "react";
import type {
  PathResult,
  QueryHistoryEntry,
  SavedPathRevalidation,
  SavedPathSummary,
} from "./api/contracts";
import {
  persistenceClient,
  type PersistenceClient,
} from "./api/persistence";
import { useI18n } from "./i18n-context";

interface SavedWorkspaceProps {
  currentPath: PathResult;
  indexVersion?: string;
  onOpen(path: PathResult): void;
  client?: PersistenceClient;
}

export function SavedWorkspace({
  currentPath,
  indexVersion,
  onOpen,
  client = persistenceClient,
}: SavedWorkspaceProps) {
  const { t } = useI18n();
  const [saved, setSaved] = useState<SavedPathSummary[]>([]);
  const [history, setHistory] = useState<QueryHistoryEntry[]>([]);
  const [historyEnabled, setHistoryEnabled] = useState(true);
  const [name, setName] = useState(() => t("Execution path"));
  const [notes, setNotes] = useState("");
  const [gitRevision, setGitRevision] = useState("");
  const [manualFrom, setManualFrom] = useState("");
  const [manualTo, setManualTo] = useState("");
  const [manualLabel, setManualLabel] = useState("");
  const [rename, setRename] = useState<Record<string, string>>({});
  const [includeEvidence, setIncludeEvidence] = useState(false);
  const [includeSensitivePaths, setIncludeSensitivePaths] = useState(false);
  const [exported, setExported] = useState("");
  const [validation, setValidation] =
    useState<Record<string, SavedPathRevalidation>>({});
  const [status, setStatus] = useState("Ready");

  const reload = useCallback(async (signal: AbortSignal) => {
    const [paths, queries, privacy] = await Promise.all([
      client.listSaved(signal),
      client.listHistory(signal),
      client.getPrivacy(signal),
    ]);
    setSaved(paths);
    setHistory(queries);
    setHistoryEnabled(privacy.historyEnabled);
  }, [client]);

  useEffect(() => {
    const cancellation = new AbortController();
    const timer = window.setTimeout(() => {
      reload(cancellation.signal).catch((reason) => {
        if (!cancellation.signal.aborted) {
          setStatus(reason instanceof Error ? reason.message : "Load failed");
        }
      });
    });
    return () => {
      window.clearTimeout(timer);
      cancellation.abort();
    };
  }, [reload]);

  async function act(
    action: (signal: AbortSignal) => Promise<void>,
    message: string,
  ) {
    const cancellation = new AbortController();
    try {
      setStatus("Working…");
      await action(cancellation.signal);
      await reload(cancellation.signal);
      setStatus(message);
    } catch (reason) {
      setStatus(reason instanceof Error ? reason.message : "Action failed");
    }
  }

  return (
    <section
      className="saved-workspace"
      aria-label={t("Saved paths and history")}
    >
      <div className="panel save-current">
        <p className="panel-label">{t("Current result")}</p>
        <h2>{t("Save this path")}</h2>
        <label>
          {t("Name")}
          <input value={name} onChange={(event) => setName(event.target.value)} />
        </label>
        <label>
          {t("Notes")}
          <textarea
            value={notes}
            onChange={(event) => setNotes(event.target.value)}
            placeholder={t("Optional investigation notes")}
          />
        </label>
        <label>
          {t("Git revision")}
          <input
            value={gitRevision}
            onChange={(event) => setGitRevision(event.target.value)}
            placeholder={t("Optional commit SHA")}
          />
        </label>
        <fieldset className="manual-relation-fields">
          <legend>{t("Optional manual metadata")}</legend>
          <input
            aria-label={t("Manual relation from")}
            value={manualFrom}
            onChange={(event) => setManualFrom(event.target.value)}
            placeholder={t("From canonical key")}
          />
          <input
            aria-label={t("Manual relation to")}
            value={manualTo}
            onChange={(event) => setManualTo(event.target.value)}
            placeholder={t("To canonical key")}
          />
          <input
            aria-label={t("Manual relation label")}
            value={manualLabel}
            onChange={(event) => setManualLabel(event.target.value)}
            placeholder={t("User-authored label")}
          />
        </fieldset>
        <button onClick={() => act(async (signal) => {
          await client.save({
            name,
            path: currentPath,
            indexVersion: indexVersion ?? null,
            gitRevision: gitRevision || null,
            notes: notes || null,
            layout: JSON.stringify({ view: "steps" }),
            favorite: false,
            manualRelations: manualFrom && manualTo && manualLabel
              ? [{
                  fromCanonicalKey: manualFrom,
                  toCanonicalKey: manualTo,
                  label: manualLabel,
                }]
              : [],
          }, signal);
        }, t("Path saved."))}>
          {t("Save current path")}
        </button>
        <p role="status">{t(status)}</p>
      </div>

      <div className="panel saved-paths-panel">
        <p className="panel-label">{t("Reusable investigations")}</p>
        <h2>{t("Saved paths")}</h2>
        {saved.length === 0 && (
          <p className="muted">{t("No saved paths yet.")}</p>
        )}
        <ul className="saved-path-list">
          {saved.map((item) => (
            <li key={item.id}>
              <div>
                <strong>{item.favorite ? "★ " : ""}{item.name}</strong>
                <span>
                  {item.validationStatus} · {item.scopeId}
                </span>
              </div>
              <label>
                <span className="sr-only">
                  {t("Rename {name}", { name: item.name })}
                </span>
                <input
                  value={rename[item.id] ?? item.name}
                  onChange={(event) => setRename({
                    ...rename,
                    [item.id]: event.target.value,
                  })}
                />
              </label>
              <div className="saved-actions">
                <button onClick={() => act(async (signal) => {
                  const detail = await client.getSaved(item.id, signal);
                  onOpen(detail.path);
                }, t("Saved path opened."))}>{t("Open")}</button>
                <button onClick={() => act(async (signal) => {
                  await client.update(item.id, {
                    name: rename[item.id] ?? item.name,
                    notes: null,
                    layout: null,
                    favorite: null,
                    manualRelations: null,
                  }, signal);
                }, t("Path renamed."))}>{t("Rename")}</button>
                <button onClick={() => act(async (signal) => {
                  await client.update(item.id, {
                    name: null,
                    notes: null,
                    layout: null,
                    favorite: !item.favorite,
                    manualRelations: null,
                  }, signal);
                }, t("Favorite updated."))}>
                  {item.favorite ? t("Unfavorite") : t("Favorite")}
                </button>
                <button onClick={() => act(async (signal) => {
                  await client.copy(item.id, signal);
                }, t("Path copied."))}>{t("Copy")}</button>
                <button onClick={() => act(async (signal) => {
                  const result = await client.revalidate(
                    item.id,
                    false,
                    signal,
                  );
                  setValidation({ ...validation, [item.id]: result });
                }, t("Revalidation complete."))}>{t("Revalidate")}</button>
                {validation[item.id]?.currentPath && (
                  <button onClick={() => act(async (signal) => {
                    await client.revalidate(item.id, true, signal);
                  }, t("Current path accepted."))}>
                    {t("Accept update")}
                  </button>
                )}
                <button onClick={() => act(async (signal) => {
                  const result = await client.exportMarkdown(
                    item.id,
                    includeEvidence,
                    includeSensitivePaths,
                    signal,
                  );
                  setExported(result.content);
                }, t("Markdown generated."))}>{t("Export")}</button>
                <button
                  className="danger-action"
                  onClick={() => act(async (signal) => {
                    await client.delete(item.id, signal);
                  }, t("Path deleted."))}
                >
                  {t("Delete")}
                </button>
              </div>
              {validation[item.id] && (
                <p className="validation-result">
                  {t("{status}: {missing} missing, {added} added", {
                    status: validation[item.id].status,
                    missing:
                      validation[item.id].missingCanonicalKeys.length,
                    added: validation[item.id].addedCanonicalKeys.length,
                  })}
                </p>
              )}
            </li>
          ))}
        </ul>
        <div className="export-options">
          <label>
            <input
              type="checkbox"
              checked={includeEvidence}
              onChange={(event) => setIncludeEvidence(event.target.checked)}
            />
            {t("Include short evidence metadata")}
          </label>
          <label>
            <input
              type="checkbox"
              checked={includeSensitivePaths}
              onChange={(event) =>
                setIncludeSensitivePaths(event.target.checked)}
            />
            {t("Include relative paths")}
          </label>
        </div>
        {exported && (
          <textarea
            aria-label={t("Markdown export")}
            className="markdown-export"
            readOnly
            value={exported}
          />
        )}
      </div>

      <aside className="panel history-panel">
        <p className="panel-label">{t("Local privacy")}</p>
        <h2>{t("Query history")}</h2>
        <label>
          <input
            type="checkbox"
            checked={historyEnabled}
            onChange={(event) => act(async (signal) => {
              await client.setPrivacy(event.target.checked, signal);
            }, event.target.checked
              ? t("History enabled.")
              : t("History disabled."))}
          />
          {t("Keep local query history")}
        </label>
        <button onClick={() => act(async (signal) => {
          await client.clearHistory(signal);
        }, t("History cleared."))}>{t("Clear history")}</button>
        <ol>
          {history.map((item) => (
            <li key={item.id}>
              <strong>{item.outcome}</strong>
              <span>{item.query.strategy} · {item.query.scopeId}</span>
            </li>
          ))}
        </ol>
      </aside>
    </section>
  );
}
