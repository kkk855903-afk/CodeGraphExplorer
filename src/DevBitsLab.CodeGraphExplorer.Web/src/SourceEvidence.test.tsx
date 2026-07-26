import {
  cleanup,
  fireEvent,
  render,
  screen,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { PathStep } from "./api/contracts";
import {
  SourceEvidence,
  type SourceClient,
} from "./SourceEvidence";

vi.mock(
  "../node_modules/monaco-editor/esm/vs/editor/editor.api.js",
  () => ({
    Range: class {},
    editor: {
      OverviewRulerLane: { Full: 1 },
      create: () => ({
        createDecorationsCollection: () => {},
        revealLineInCenter: () => {},
        dispose: () => {},
      }),
    },
  }),
);

const range = {
  filePath: "src/Service.cs",
  startLine: 10,
  startColumn: 3,
  endLine: 12,
  endColumn: 4,
};

const incomingEvidenceRange = {
  filePath: "src/Caller.cs",
  startLine: 62,
  startColumn: 5,
  endLine: 62,
  endColumn: 16,
};

const step: PathStep = {
  index: 1,
  symbol: {
    canonicalKey: "csharp:M:App.Service.Run",
    displayName: "Run",
    fullyQualifiedName: "App.Service.Run",
    kind: "method",
    language: "csharp",
    scopeId: "default",
    project: "App",
    signature: "void Run()",
    definition: range,
  },
  incomingEdge: null,
  role: "Service",
  roleKind: "Service",
  boundary: "None",
  collapsedNodeCount: 0,
  compressionReason: "None",
  collapsedSteps: [],
  evidence: [{
    range: incomingEvidenceRange,
    confidence: "Exact",
    producer: "roslyn",
    condition: null,
    metadata: null,
  }],
};

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
  delete window.chrome;
});

describe("SourceEvidence", () => {
  it("shows stale evidence and sends only the allowlisted bridge request", async () => {
    const client: SourceClient = {
      async read() {
        return {
          scopeId: "default",
          filePath: "src/Service.cs",
          startLine: 6,
          endLine: 16,
          content: "void Run() {}",
          sha256: "a".repeat(64),
          lastModifiedAt: new Date().toISOString(),
          lastIndexedAt: new Date(0).toISOString(),
          mayBeNewerThanIndex: true,
          truncated: true,
        };
      },
    };
    const postMessage = vi.fn();
    window.chrome = {
      webview: {
        postMessage,
        addEventListener: vi.fn(),
        removeEventListener: vi.fn(),
      },
    };

    render(<SourceEvidence step={step} client={client} />);

    expect(await screen.findByText(/newer than the index/))
      .toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Definition" }))
      .toHaveAttribute("aria-pressed", "true");
    expect(screen.getByRole("button", { name: "Evidence 1" }))
      .toHaveAttribute("aria-pressed", "false");
    fireEvent.click(screen.getByRole("button", { name: "Open at line" }));

    const request = JSON.parse(postMessage.mock.calls[0][0]) as {
      command: string;
      filePath: string;
      line: number;
    };
    expect(request).toEqual(expect.objectContaining({
      command: "ide.open",
      filePath: "src/Service.cs",
      line: 10,
    }));
  });
});
