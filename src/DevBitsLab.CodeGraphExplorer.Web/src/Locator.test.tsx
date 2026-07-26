import {
  act,
  cleanup,
  fireEvent,
  render,
  screen,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type {
  ScopeStatus,
  Symbol,
  SymbolSearchResult,
} from "./api/contracts";
import { Locator, type LocatorClient } from "./Locator";

const completeness = {
  status: "partial",
  partial: true,
  truncated: false,
  absenceAuthoritative: false,
  retainedLastGood: false,
  projections: [],
  failures: ["XAML indexing"],
};

const scopes: ScopeStatus[] = [{
  id: "default",
  name: "Workspace",
  status: "Partial",
  statusMessage: "Indexing",
  isolated: false,
  lastIndexedAt: null,
  projectCount: 1,
  failedProjects: [],
  failedFiles: [],
  completeness,
}];

function candidate(name: string): Symbol {
  return {
    canonicalKey: `csharp:M:App.Service.${name}`,
    displayName: name,
    fullyQualifiedName: `App.Service.${name}`,
    kind: "method",
    language: "csharp",
    scopeId: "default",
    project: "App",
    signature: `void ${name}()`,
    definition: {
      filePath: "App/Service.cs",
      startLine: 10,
      startColumn: 3,
      endLine: 12,
      endColumn: 4,
    },
  };
}

function searchResult(query: string, symbols: Symbol[]): SymbolSearchResult {
  return {
    query,
    candidates: symbols,
    groups: [{
      key: "default:App:method",
      label: "App · method",
      candidates: symbols,
    }],
    ambiguity: symbols.length > 1
      ? { role: "symbol", query, candidates: symbols }
      : null,
    completeness,
    matchMode: "name",
    offset: 0,
    limit: 25,
    hasMore: false,
  };
}

afterEach(() => {
  cleanup();
  vi.useRealTimers();
  window.sessionStorage.clear();
});

describe("Locator", () => {
  it("ignores stale responses and supports keyboard target selection", async () => {
    vi.useFakeTimers();
    const pending = new Map<
      string,
      (result: SymbolSearchResult) => void
    >();
    const client: LocatorClient = {
      search(_scopeId, query) {
        return new Promise((resolve) => pending.set(query, resolve));
      },
    };
    const onChoose = vi.fn();
    render(
      <Locator scopes={scopes} client={client} onChoose={onChoose} />,
    );

    fireEvent.keyDown(window, { key: "k", ctrlKey: true });
    const input = screen.getByRole("textbox", { name: "Symbol search" });
    expect(screen.getByText(/Partial scope/)).toBeInTheDocument();

    fireEvent.change(input, { target: { value: "Run" } });
    await act(() => vi.advanceTimersByTimeAsync(250));
    fireEvent.change(input, { target: { value: "Stop" } });
    await act(() => vi.advanceTimersByTimeAsync(250));

    await act(async () => {
      pending.get("Stop")?.(searchResult("Stop", [candidate("Stop")]));
    });
    expect(screen.getByText("void Stop()")).toBeInTheDocument();

    await act(async () => {
      pending.get("Run")?.(searchResult("Run", [candidate("Run")]));
    });
    expect(screen.queryByText("void Run()")).not.toBeInTheDocument();

    fireEvent.keyDown(input, { key: "Enter" });
    expect(onChoose).toHaveBeenCalledWith(
      "start",
      expect.objectContaining({ displayName: "Stop" }),
    );
  });
});
