import {
  act,
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { Symbol } from "./api/contracts";
import {
  App,
  type DesktopDataClient,
  type DesktopPathClient,
} from "./App";
import type { LocatorClient } from "./Locator";
import type { PathSessionClient } from "./api/pathSessions";

const client: DesktopDataClient = {
  async load() {
    return {
      meta: {
        apiVersion: "1.0",
        productVersion: "0.1.0",
        runtime: ".NET",
        operatingSystem: "Windows",
      },
      health: {
        state: "ready",
        serverName: "sourcegraph-mcp",
        serverVersion: "0.9.0",
        restartCount: 0,
        tools: ["trace_call_path"],
        diagnostics: [],
        lastFailure: null,
      },
      scopes: [
        {
          id: "default",
          name: "MedInteropChain",
          status: "Ok",
          statusMessage: null,
          isolated: false,
          lastIndexedAt: null,
          projectCount: 2,
          failedProjects: [],
          failedFiles: [],
          completeness: {
            status: "complete",
            partial: false,
            truncated: false,
            absenceAuthoritative: true,
            retainedLastGood: false,
            projections: [],
            failures: [],
          },
        },
      ],
      path: {
        queryId: "query-1",
        query: {
          scopeId: "default",
          from: { canonicalKey: "xaml:start", query: null },
          to: { canonicalKey: "cpp:end", query: null },
          strategy: "KeyBoundaries",
          maxDepth: 8,
          maxCandidates: 10,
          mustPass: [],
          excludedModules: [],
        },
        paths: [],
        ambiguity: null,
        completeness: {
          status: "complete",
          partial: false,
          truncated: false,
          absenceAuthoritative: true,
          retainedLastGood: false,
          projections: [],
          failures: [],
        },
      },
    };
  },
};

const symbol = (name: string): Symbol => ({
  canonicalKey: `csharp:M:App.${name}`,
  displayName: name,
  fullyQualifiedName: `App.${name}`,
  kind: "method",
  language: "csharp",
  scopeId: "default",
  project: "App",
  signature: `void ${name}()`,
  definition: {
    filePath: `App/${name}.cs`,
    startLine: 1,
    startColumn: 1,
    endLine: 2,
    endColumn: 2,
  },
});

afterEach(() => {
  cleanup();
  window.sessionStorage.clear();
  window.localStorage.clear();
});

describe("App", () => {
  it("renders real desktop metadata and completeness", async () => {
    render(<App client={client} />);

    expect(
      await screen.findByRole("heading", { name: "Execution path" }),
    ).toBeInTheDocument();
    expect(screen.getByText("MedInteropChain")).toBeInTheDocument();
    expect(screen.getByText(/MCP ready/)).toBeInTheDocument();
    expect(screen.getByText("Absence authoritative: true")).toBeInTheDocument();
  });

  it("switches to Chinese and persists the language preference", async () => {
    render(<App client={client} />);
    await screen.findByRole("heading", { name: "Execution path" });

    fireEvent.change(screen.getByRole("combobox", { name: "Language" }), {
      target: { value: "zh-CN" },
    });

    expect(
      screen.getByRole("heading", { name: "执行路径" }),
    ).toBeInTheDocument();
    expect(
      screen.getByRole("button", { name: /定位符号/ }),
    ).toBeInTheDocument();
    expect(document.documentElement.lang).toBe("zh-CN");
    expect(
      window.localStorage.getItem("code-graph-explorer.language"),
    ).toBe("zh-CN");

    cleanup();
    render(<App client={client} />);
    expect(
      await screen.findByRole("heading", { name: "执行路径" }),
    ).toBeInTheDocument();
  });

  it("runs a path from explicitly disambiguated start and target candidates", async () => {
    const locatorClient: LocatorClient = {
      async search(_scopeId, query) {
        const match = symbol(query);
        return {
          query,
          candidates: [match],
          groups: [{
            key: "default:App:method",
            label: "App · method",
            candidates: [match],
          }],
          ambiguity: null,
          completeness: {
            status: "complete",
            partial: false,
            truncated: false,
            absenceAuthoritative: true,
            retainedLastGood: false,
            projections: [],
            failures: [],
          },
          matchMode: "name",
          offset: 0,
          limit: 25,
          hasMore: false,
        };
      },
    };
    const start = vi.fn<PathSessionClient["start"]>(async () => ({
      queryId: "session-1",
      eventsUrl: "/api/v1/paths/session-1/events",
      startedAt: new Date().toISOString(),
    }));
    const sessionClient: PathSessionClient = {
      start,
      async events(_session, onEvent) {
        onEvent({
          sequence: 1,
          queryId: "session-1",
          kind: "Completed",
          occurredAt: new Date().toISOString(),
          message: "Completed",
          expandedNodes: 0,
          depthReached: 0,
          candidate: null,
          completeness: null,
        });
      },
      async cancel() {},
    };
    render(
      <App
        client={client}
        locatorClient={locatorClient}
        sessionClient={sessionClient}
      />,
    );
    await screen.findByRole("heading", { name: "Execution path" });

    fireEvent.click(screen.getByRole("button", { name: /Locate symbol/ }));
    fireEvent.change(screen.getByRole("textbox", { name: "Symbol search" }), {
      target: { value: "Start" },
    });
    await screen.findByText("void Start()");
    fireEvent.click(screen.getByRole("button", { name: "Set start" }));

    fireEvent.click(screen.getByRole("button", { name: /Locate symbol/ }));
    fireEvent.change(screen.getByRole("textbox", { name: "Symbol search" }), {
      target: { value: "Target" },
    });
    await screen.findByText("void Target()");
    fireEvent.click(screen.getByRole("button", { name: "Set target" }));

    fireEvent.click(screen.getByRole("button", { name: "Run selected path" }));
    await waitFor(() => expect(start).toHaveBeenCalledWith(
      expect.objectContaining({
        scopeId: "default",
        from: expect.objectContaining({
          canonicalKey: "csharp:M:App.Start",
        }),
        to: expect.objectContaining({
          canonicalKey: "csharp:M:App.Target",
        }),
      }),
      expect.any(AbortSignal),
    ));
  });

  it("refreshes an indexing scope until the completed status is visible", async () => {
    const initial = await client.load(new AbortController().signal);
    initial.scopes[0] = {
      ...initial.scopes[0],
      status: "Indexing",
      completeness: {
        ...initial.scopes[0].completeness,
        status: "indexing",
        partial: true,
        absenceAuthoritative: false,
      },
    };
    let completeRefresh:
      ((scopes: typeof initial.scopes) => void) | undefined;
    const refreshScopes = vi.fn<NonNullable<
      DesktopDataClient["refreshScopes"]
    >>(() => new Promise((resolve) => {
      completeRefresh = resolve;
    }));
    const indexingClient: DesktopDataClient = {
      async load() {
        return initial;
      },
      refreshScopes,
    };

    render(<App client={indexingClient} />);

    expect(await screen.findByText("Indexing")).toBeInTheDocument();
    expect(
      screen.getByText("Index is partial; results may be incomplete."),
    ).toBeInTheDocument();
    await waitFor(() => expect(refreshScopes).toHaveBeenCalled());

    await act(async () => completeRefresh?.([{
      ...initial.scopes[0],
      status: "Ok",
      completeness: {
        ...initial.scopes[0].completeness,
        status: "complete",
        partial: false,
        absenceAuthoritative: true,
      },
    }]));

    await waitFor(() => {
      expect(screen.getByText("Ok")).toBeInTheDocument();
      expect(
        screen.queryByText("Index is partial; results may be incomplete."),
      ).not.toBeInTheDocument();
    });
  });

  it("shows translated dynamic locator and indexing labels", async () => {
    window.localStorage.setItem(
      "code-graph-explorer.language",
      "zh-CN",
    );
    const initial = await client.load(new AbortController().signal);
    initial.scopes[0] = {
      ...initial.scopes[0],
      status: "Indexing",
      completeness: {
        ...initial.scopes[0].completeness,
        status: "indexing",
        partial: true,
        absenceAuthoritative: false,
      },
    };
    const locatorClient: LocatorClient = {
      async search(_scopeId, query) {
        const match = symbol(query);
        return {
          query,
          candidates: [match],
          groups: [{
            key: "default:Workspace:method",
            label: "WORKSPACE · METHOD",
            candidates: [match],
          }],
          ambiguity: null,
          completeness: initial.scopes[0].completeness,
          matchMode: "name",
          offset: 0,
          limit: 25,
          hasMore: false,
        };
      },
    };

    render(
      <App
        client={{ async load() { return initial; } }}
        locatorClient={locatorClient}
      />,
    );

    expect(await screen.findByText("索引中")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: /定位符号/ }));
    fireEvent.change(screen.getByRole("textbox", { name: "符号搜索" }), {
      target: { value: "StartCamera_Click" },
    });
    expect(await screen.findByText("工作区 · 方法")).toBeInTheDocument();
    expect(screen.getByText(/C# · 方法/)).toBeInTheDocument();
  });

  it("explains when terminal recommendation returns no candidate", async () => {
    const locatorClient: LocatorClient = {
      async search(_scopeId, query) {
        const match = symbol(query);
        return {
          query,
          candidates: [match],
          groups: [{
            key: "default:App:method",
            label: "App · method",
            candidates: [match],
          }],
          ambiguity: null,
          completeness: (await client.load(
            new AbortController().signal,
          )).scopes[0].completeness,
          matchMode: "name",
          offset: 0,
          limit: 25,
          hasMore: false,
        };
      },
    };
    const query = vi.fn<DesktopPathClient["query"]>(
      async (_scopeId, start) => ({
        queryId: "recommendation-empty",
        query: {
          scopeId: "default",
          from: { canonicalKey: start.canonicalKey, query: null },
          to: null,
          strategy: "KeyBoundaries",
          maxDepth: 8,
          maxCandidates: 10,
          mustPass: [],
          excludedModules: [],
        },
        paths: [],
        ambiguity: null,
        completeness: {
          status: "partial",
          partial: true,
          truncated: false,
          absenceAuthoritative: false,
          retainedLastGood: false,
          projections: [],
          failures: [],
        },
      }),
    );

    render(
      <App
        client={client}
        locatorClient={locatorClient}
        pathClient={{ query }}
      />,
    );
    await screen.findByRole("heading", { name: "Execution path" });
    fireEvent.click(screen.getByRole("button", { name: /Locate symbol/ }));
    fireEvent.change(screen.getByRole("textbox", { name: "Symbol search" }), {
      target: { value: "Start" },
    });
    await screen.findByText("void Start()");
    fireEvent.click(screen.getByRole("button", { name: "Set start" }));
    fireEvent.click(screen.getByRole("button", {
      name: "Recommend terminal",
    }));

    expect(
      await screen.findByText(
        "No terminal can be recommended until indexing completes.",
      ),
    ).toBeInTheDocument();
    expect(query).toHaveBeenCalledWith(
      "default",
      expect.objectContaining({ displayName: "Start" }),
      undefined,
      expect.any(AbortSignal),
    );
  });

  it("adjusts all three workspace columns and persists the proportions", async () => {
    render(<App client={client} />);
    await screen.findByRole("heading", { name: "Execution path" });
    const separators = screen.getAllByRole("separator");
    const workspace = separators[0].closest<HTMLElement>(".workspace");
    expect(workspace).not.toBeNull();
    expect(separators).toHaveLength(2);
    const bounds = vi.spyOn(workspace!, "getBoundingClientRect")
      .mockReturnValue({
        x: 0,
        y: 0,
        width: 1_600,
        height: 900,
        top: 0,
        right: 1_600,
        bottom: 900,
        left: 0,
        toJSON() {},
      });

    fireEvent.keyDown(separators[0], { key: "ArrowRight" });
    fireEvent.keyDown(separators[1], { key: "ArrowLeft" });

    await waitFor(() => {
      expect(
        workspace?.style.getPropertyValue("--workspace-left"),
      ).toBe("16fr");
      expect(
        workspace?.style.getPropertyValue("--workspace-right"),
      ).toBe("16fr");
    });
    const stored = JSON.parse(
      window.localStorage.getItem(
        "code-graph-explorer.workspace-columns",
      ) ?? "null",
    ) as { left: number; center: number; right: number };
    expect(stored).toEqual({ left: 16, center: 68, right: 16 });

    cleanup();
    render(<App client={client} />);
    await screen.findByRole("heading", { name: "Execution path" });
    const restoredWorkspace = screen.getAllByRole("separator")[0]
      .closest<HTMLElement>(".workspace");
    expect(
      restoredWorkspace?.style.getPropertyValue("--workspace-left"),
    ).toBe("16fr");
    expect(
      restoredWorkspace?.style.getPropertyValue("--workspace-center"),
    ).toBe("68fr");
    expect(
      restoredWorkspace?.style.getPropertyValue("--workspace-right"),
    ).toBe("16fr");
    bounds.mockRestore();
  });

  it("drags a workspace divider while keeping the other panels visible", async () => {
    render(<App client={client} />);
    await screen.findByRole("heading", { name: "Execution path" });
    const separator = screen.getAllByRole("separator")[0];
    const workspace = separator.closest<HTMLElement>(".workspace")!;
    vi.spyOn(workspace, "getBoundingClientRect").mockReturnValue({
      x: 0,
      y: 0,
      width: 1_600,
      height: 900,
      top: 0,
      right: 1_600,
      bottom: 900,
      left: 0,
      toJSON() {},
    });
    Object.assign(separator, {
      setPointerCapture: vi.fn(),
      hasPointerCapture: vi.fn(() => true),
      releasePointerCapture: vi.fn(),
    });

    fireEvent.pointerDown(separator, { pointerId: 1, clientX: 240 });
    fireEvent.pointerMove(separator, { pointerId: 1, clientX: 400 });
    fireEvent.pointerUp(separator, { pointerId: 1, clientX: 400 });

    await waitFor(() => {
      const left = Number.parseFloat(
        workspace.style.getPropertyValue("--workspace-left"),
      );
      expect(left).toBeGreaterThan(25);
      expect(left).toBeLessThan(26);
      const columns = JSON.parse(
        window.localStorage.getItem(
          "code-graph-explorer.workspace-columns",
        ) ?? "null",
      ) as { left: number; center: number; right: number };
      expect(columns.center).toBeGreaterThan(59);
      expect(columns.right).toBe(15);
    });
  });
});
