import { cleanup, fireEvent, render, screen, waitFor } from
  "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { ReactNode } from "react";
import type {
  PathCandidate,
  PathStep,
  Symbol,
} from "./api/contracts";
import { PathVisualization } from "./PathVisualization";

interface FlowNode {
  id: string;
  ariaLabel?: string;
  data: { label: ReactNode };
}

vi.mock("@xyflow/react", () => ({
  Background: () => null,
  Controls: () => null,
  MarkerType: { ArrowClosed: "arrowclosed" },
  ReactFlow: ({
    nodes,
    onNodeClick,
  }: {
    nodes: FlowNode[];
    onNodeClick?: (event: MouseEvent, node: FlowNode) => void;
  }) => (
    <div data-testid="flow">
      {nodes.map((node) => (
        <button
          key={node.id}
          aria-label={node.ariaLabel}
          onClick={(event) =>
            onNodeClick?.(event.nativeEvent, node)}
        >
          {node.data.label}
        </button>
      ))}
    </div>
  ),
}));

vi.mock("elkjs/lib/elk.bundled.js", () => ({
  default: class {
    async layout(graph: {
      children: Array<{ id: string }>;
    }) {
      return {
        ...graph,
        children: graph.children.map((node, index) => ({
          ...node,
          x: index * 220,
          y: 0,
        })),
      };
    }
  },
}));

afterEach(cleanup);

describe("PathVisualization", () => {
  it("expands compressed nodes and never hides protected boundaries", () => {
    const candidate = path([
      step(0, "Entry"),
      {
        ...step(2, "Endpoint"),
        collapsedNodeCount: 1,
        compressionReason: "LinearImplementationDetail",
        collapsedSteps: [{
          originalIndex: 1,
          symbol: symbol(1, "Generated wrapper"),
          incomingEdge: edge("symbol:0", "symbol:1"),
          role: "Application",
          roleLabel: "wrapper",
          boundary: "None",
          evidence: [],
        }],
      },
      {
        ...step(3, "Interface boundary"),
        boundary: "Interface",
      },
    ]);
    renderVisualization(candidate);

    expect(screen.queryByText("Generated wrapper")).not.toBeInTheDocument();
    expect(screen.getByText(/1 hidden/)).toBeInTheDocument();
    expect(screen.getByText(/LinearImplementationDetail/))
      .toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", {
      name: "Compressed path",
    }));
    expect(screen.getByText("Generated wrapper")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("checkbox", {
      name: "Hide allowed wrappers",
    }));
    expect(screen.getByText("Interface boundary")).toBeInTheDocument();
  });

  it("limits graph layout to 100 nodes and continues explicitly", async () => {
    const candidate = path(
      Array.from({ length: 150 }, (_, index) =>
        step(index, `Node ${index}`)),
    );
    renderVisualization(candidate);

    fireEvent.click(screen.getByRole("button", { name: "graph" }));
    expect(await screen.findByText(
      "Graph limited to 100 of 150 nodes.",
    )).toBeInTheDocument();
    await waitFor(() =>
      expect(screen.getByRole("status")).toHaveTextContent(
        "Showing 100 nodes",
      ));

    fireEvent.click(screen.getByRole("button", {
      name: "Continue with next 100",
    }));
    await waitFor(() =>
      expect(screen.getByRole("status")).toHaveTextContent(
        "Showing 150 nodes",
      ));
    expect(screen.queryByText(/Graph limited/)).not.toBeInTheDocument();
  });

  it("exposes structured breakpoint actions and candidate next steps", () => {
    const next = symbol(2, "Concrete implementation");
    const candidate = {
      ...path([step(0, "Entry")]),
      breakpoint: {
        reason: "DynamicDispatch",
        message: "Runtime evidence is required.",
        lastResolvedSymbol: symbol(0, "Entry"),
        candidateNextSteps: [next],
        suggestions: [{
          action: "select-candidate",
          label: "Use concrete implementation",
          candidateCanonicalKey: next.canonicalKey,
        }],
      },
    } satisfies PathCandidate;
    const onBreakpointAction = vi.fn();
    renderVisualization(candidate, { onBreakpointAction });

    expect(screen.getByRole("complementary", {
      name: "Path breakpoint",
    })).toHaveTextContent("DynamicDispatch");
    fireEvent.click(screen.getByRole("button", {
      name: "Candidate next: Concrete implementation",
    }));
    expect(onBreakpointAction).toHaveBeenCalledWith(
      expect.objectContaining({ action: "select-candidate" }),
      next,
    );
  });

  it("keeps textual graph labels and forwards graph selection", async () => {
    const candidate = path([
      { ...step(0, "Entry"), boundary: "Process" },
      step(1, "Endpoint"),
    ]);
    const onSelect = vi.fn();
    renderVisualization(candidate, { onSelect });
    fireEvent.click(screen.getByRole("button", { name: "graph" }));

    const node = await screen.findByRole("button", {
      name: "Entry, application step, Process boundary",
    });
    fireEvent.click(node);
    expect(onSelect).toHaveBeenCalledWith(candidate.steps[0]);
  });
});

function renderVisualization(
  candidate: PathCandidate,
  overrides: Partial<{
    onSelect(step: PathStep): void;
    onBreakpointAction: NonNullable<
      Parameters<typeof PathVisualization>[0]["onBreakpointAction"]
    >;
  }> = {},
) {
  return render(
    <PathVisualization
      candidate={candidate}
      alternatives={[candidate]}
      selectedKey={candidate.steps[0]?.symbol.canonicalKey}
      onSelect={overrides.onSelect ?? vi.fn()}
      onBreakpointAction={overrides.onBreakpointAction ?? vi.fn()}
    />,
  );
}

function path(steps: PathStep[]): PathCandidate {
  return {
    id: "candidate-1",
    rank: 1,
    score: { total: 1, factors: [] },
    steps,
    breakpoint: null,
  };
}

function step(index: number, name: string): PathStep {
  return {
    index,
    symbol: symbol(index, name),
    incomingEdge: index === 0
      ? null
      : edge(`symbol:${index - 1}`, `symbol:${index}`),
    role: "application step",
    roleKind: "Application",
    boundary: "None",
    collapsedNodeCount: 0,
    compressionReason: "None",
    collapsedSteps: [],
    evidence: [],
  };
}

function symbol(index: number, name: string): Symbol {
  return {
    canonicalKey: `symbol:${index}`,
    displayName: name,
    fullyQualifiedName: `Example.${name.replaceAll(" ", "")}`,
    kind: "method",
    language: "csharp",
    scopeId: "default",
    project: "Example",
    signature: `void ${name.replaceAll(" ", "")}()`,
    definition: {
      filePath: `Example/File${index}.cs`,
      startLine: index + 1,
      startColumn: 1,
      endLine: index + 1,
      endColumn: 20,
    },
  };
}

function edge(from: string, to: string) {
  return {
    fromCanonicalKey: from,
    toCanonicalKey: to,
    relation: "calls",
    confidence: "Exact" as const,
    boundary: "None" as const,
    manual: false,
    evidence: [],
  };
}
