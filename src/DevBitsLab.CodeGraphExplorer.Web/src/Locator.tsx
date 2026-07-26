import {
  useEffect,
  useMemo,
  useRef,
  useState,
  type KeyboardEvent,
} from "react";
import type {
  ScopeStatus,
  Symbol,
  SymbolSearchResult,
} from "./api/contracts";
import { useI18n } from "./i18n-context";

export type LocatorRole = "start" | "target";

export interface LocatorClient {
  search(
    scopeId: string,
    query: string,
    offset: number,
    signal: AbortSignal,
  ): Promise<SymbolSearchResult>;
}

interface LocatorProps {
  scopes: ScopeStatus[];
  client: LocatorClient;
  onChoose(role: LocatorRole, symbol: Symbol): void;
}

function readRecentQueries(): string[] {
  try {
    return JSON.parse(
      window.sessionStorage.getItem("locator.recent") ?? "[]",
    ) as string[];
  } catch {
    return [];
  }
}

export function Locator({ scopes, client, onChoose }: LocatorProps) {
  const { t } = useI18n();
  const [open, setOpen] = useState(false);
  const [role, setRole] = useState<LocatorRole>("start");
  const [scopeId, setScopeId] = useState(scopes[0]?.id ?? "default");
  const [query, setQuery] = useState("");
  const [result, setResult] = useState<SymbolSearchResult>();
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string>();
  const [activeIndex, setActiveIndex] = useState(0);
  const [recent, setRecent] = useState(readRecentQueries);
  const requestSequence = useRef(0);
  const input = useRef<HTMLInputElement>(null);

  const candidates = useMemo(
    () => result?.groups.flatMap((group) => group.candidates) ?? [],
    [result],
  );
  const selected = candidates[activeIndex];
  const scope = scopes.find((item) => item.id === scopeId);

  useEffect(() => {
    const onShortcut = (event: globalThis.KeyboardEvent) => {
      if (event.ctrlKey && event.key.toLowerCase() === "k") {
        event.preventDefault();
        setOpen(true);
      }
      if (event.altKey && event.key.toLowerCase() === "s") {
        event.preventDefault();
        setRole("start");
        setOpen(true);
      }
      if (event.altKey && event.key.toLowerCase() === "t") {
        event.preventDefault();
        setRole("target");
        setOpen(true);
      }
    };
    window.addEventListener("keydown", onShortcut);
    return () => window.removeEventListener("keydown", onShortcut);
  }, []);

  useEffect(() => {
    if (open) {
      window.setTimeout(() => input.current?.focus(), 0);
    }
  }, [open]);

  useEffect(() => {
    const normalized = query.trim();
    if (!open || normalized.length < 2) {
      return;
    }
    const sequence = ++requestSequence.current;
    const cancellation = new AbortController();
    const timer = window.setTimeout(() => {
      setLoading(true);
      setError(undefined);
      client
        .search(scopeId, normalized, 0, cancellation.signal)
        .then((next) => {
          if (sequence === requestSequence.current) {
            setResult(next);
            setActiveIndex(0);
          }
        })
        .catch((reason: unknown) => {
          if (!cancellation.signal.aborted
              && sequence === requestSequence.current) {
            setError(
              reason instanceof Error ? reason.message : "Search failed.",
            );
          }
        })
        .finally(() => {
          if (sequence === requestSequence.current) {
            setLoading(false);
          }
        });
    }, 250);
    return () => {
      window.clearTimeout(timer);
      cancellation.abort();
    };
  }, [client, open, query, scopeId]);

  function remember(value: string) {
    const next = [value, ...recent.filter((item) => item !== value)].slice(0, 5);
    setRecent(next);
    window.sessionStorage.setItem("locator.recent", JSON.stringify(next));
  }

  function choose(candidate: Symbol, selectedRole = role) {
    remember(query.trim());
    onChoose(selectedRole, candidate);
    setOpen(false);
  }

  async function loadMore() {
    if (!result?.hasMore || loading) return;
    const sequence = ++requestSequence.current;
    const cancellation = new AbortController();
    setLoading(true);
    try {
      const next = await client.search(
        scopeId,
        query.trim(),
        candidates.length,
        cancellation.signal,
      );
      if (sequence === requestSequence.current) {
        setResult({
          ...next,
          candidates: [...result.candidates, ...next.candidates],
          groups: [...result.groups, ...next.groups],
          offset: 0,
        });
      }
    } catch (reason) {
      if (sequence === requestSequence.current) {
        setError(reason instanceof Error ? reason.message : "Search failed.");
      }
    } finally {
      if (sequence === requestSequence.current) setLoading(false);
    }
  }

  function onInputKeyDown(event: KeyboardEvent<HTMLInputElement>) {
    if (event.key === "ArrowDown" && candidates.length) {
      event.preventDefault();
      setActiveIndex((index) => (index + 1) % candidates.length);
    } else if (event.key === "ArrowUp" && candidates.length) {
      event.preventDefault();
      setActiveIndex(
        (index) => (index - 1 + candidates.length) % candidates.length,
      );
    } else if (event.key === "Enter" && selected) {
      event.preventDefault();
      choose(selected);
    } else if (event.key === "Escape") {
      event.preventDefault();
      setOpen(false);
    }
  }

  return (
    <>
      <button className="locator-trigger" onClick={() => setOpen(true)}>
        {t("Locate symbol")} <kbd>Ctrl K</kbd>
      </button>
      {open && (
        <div className="locator-backdrop" role="presentation">
          <section
            className="locator-dialog"
            role="dialog"
            aria-modal="true"
            aria-label={t("Locate a symbol")}
          >
            <div className="locator-toolbar">
              <label>
                <span className="sr-only">{t("Scope")}</span>
                <select
                  value={scopeId}
                  onChange={(event) => setScopeId(event.target.value)}
                >
                  {scopes.map((item) => (
                    <option key={item.id} value={item.id}>
                      {item.name}
                    </option>
                  ))}
                </select>
              </label>
              <div className="role-switch" aria-label={t("Selection role")}>
                <button
                  aria-pressed={role === "start"}
                  onClick={() => setRole("start")}
                >
                  {t("Start")}
                </button>
                <button
                  aria-pressed={role === "target"}
                  onClick={() => setRole("target")}
                >
                  {t("Target")}
                </button>
              </div>
              <button
                className="icon-button"
                aria-label={t("Close locator")}
                onClick={() => setOpen(false)}
              >
                ×
              </button>
            </div>
            {scope?.completeness.partial && (
              <div className="persistent-warning" role="status">
                {t("Partial scope — candidates may be missing; no empty result is authoritative.")}
              </div>
            )}
            <input
              ref={input}
              className="locator-input"
              value={query}
              onChange={(event) => {
                const value = event.target.value;
                setQuery(value);
                if (value.trim().length < 2) {
                  requestSequence.current++;
                  setResult(undefined);
                  setLoading(false);
                  setError(undefined);
                }
              }}
              onKeyDown={onInputKeyDown}
              placeholder={t("Name, qualified name, signature, or file:Service.cs")}
              aria-label={t("Symbol search")}
              aria-controls="locator-results"
              aria-activedescendant={
                selected ? `locator-candidate-${activeIndex}` : undefined
              }
            />
            {recent.length > 0 && query.length === 0 && (
              <div className="recent-queries" aria-label={t("Recent queries")}>
                {recent.map((item) => (
                  <button key={item} onClick={() => setQuery(item)}>
                    {item}
                  </button>
                ))}
              </div>
            )}
            <div className="locator-state" aria-live="polite">
              {loading && t("Searching indexed symbols…")}
              {error && <span className="error-text">{t(error)}</span>}
              {!loading && !error && result && candidates.length === 0
                && (result.completeness.absenceAuthoritative
                  ? t("No indexed symbol matched.")
                  : t("No candidate yet; this index is incomplete."))
              }
              {candidates.length > 1
                && t("{count} candidates — choose the exact declaration.", {
                  count: candidates.length,
                })
              }
            </div>
            <div
              id="locator-results"
              className="locator-results"
              role="listbox"
              aria-label={t("Symbol candidates")}
            >
              {result?.groups.map((group) => (
                <section key={`${group.key}-${group.candidates[0]?.canonicalKey}`}>
                  <h3>{group.label
                    .split(" · ")
                    .map((part) => t(part))
                    .join(" · ")}</h3>
                  {group.candidates.map((candidate) => {
                    const index = candidates.findIndex(
                      (item) => item.canonicalKey === candidate.canonicalKey,
                    );
                    return (
                      <div
                        id={`locator-candidate-${index}`}
                        key={candidate.canonicalKey}
                        className={
                          index === activeIndex
                            ? "locator-candidate selected"
                            : "locator-candidate"
                        }
                        role="option"
                        aria-selected={index === activeIndex}
                        onMouseEnter={() => setActiveIndex(index)}
                      >
                        <button
                          className="candidate-main"
                          onClick={() => choose(candidate)}
                        >
                          <strong>{candidate.displayName}</strong>
                          <span>{candidate.signature
                            ?? candidate.fullyQualifiedName}</span>
                          <small>
                            {t(candidate.language)} · {t(candidate.kind)} ·{" "}
                            {candidate.project ?? candidate.scopeId} ·{" "}
                            {candidate.definition.filePath}:
                            {candidate.definition.startLine}
                          </small>
                        </button>
                        <div className="candidate-actions">
                          <button onClick={() => choose(candidate, "start")}>
                            {t("Set start")}
                          </button>
                          <button onClick={() => choose(candidate, "target")}>
                            {t("Set target")}
                          </button>
                        </div>
                        <details>
                          <summary>{t("Advanced identity")}</summary>
                          <code>{candidate.canonicalKey}</code>
                        </details>
                      </div>
                    );
                  })}
                </section>
              ))}
              {result?.hasMore && (
                <button className="load-more" onClick={loadMore}>
                  {t("Load more")}
                </button>
              )}
            </div>
            <footer className="locator-help">
              <span>{t("↑↓ navigate · Enter select · Esc close")}</span>
              <span>
                <kbd>Alt S</kbd> {t("start")} · <kbd>Alt T</kbd> {t("target")}
              </span>
            </footer>
          </section>
        </div>
      )}
    </>
  );
}
