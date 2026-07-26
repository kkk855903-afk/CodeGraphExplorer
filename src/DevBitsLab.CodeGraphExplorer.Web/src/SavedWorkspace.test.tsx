import {
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { PathResult, SavedPath } from "./api/contracts";
import type { PersistenceClient } from "./api/persistence";
import { SavedWorkspace } from "./SavedWorkspace";

afterEach(cleanup);

describe("SavedWorkspace", () => {
  it("saves, revalidates, exports, and controls local history", async () => {
    const path = result();
    const detail: SavedPath = {
      summary: {
        id: "saved-1",
        name: "Golden flow",
        favorite: false,
        scopeId: "default",
        indexVersion: "index-1",
        gitRevision: null,
        validationStatus: "Unverified",
        createdAt: "2026-07-26T00:00:00Z",
        updatedAt: "2026-07-26T00:00:00Z",
      },
      path,
      notes: null,
      layout: null,
      manualRelations: [],
    };
    const save = vi.fn(async () => detail);
    const revalidate = vi.fn(async () => ({
      status: "Valid" as const,
      missingCanonicalKeys: [],
      addedCanonicalKeys: [],
      snapshotUpdated: false,
      currentPath: path,
    }));
    const setPrivacy = vi.fn(async (historyEnabled: boolean) => ({
      historyEnabled,
    }));
    const client: PersistenceClient = {
      listSaved: async () => [detail.summary],
      getSaved: async () => detail,
      save,
      update: async () => detail,
      copy: async () => detail,
      delete: async () => undefined,
      revalidate,
      exportMarkdown: async () => ({
        fileName: "golden.md",
        content: "# Golden flow\n\n[redacted]/File.cs",
      }),
      listHistory: async () => [{
        id: "history-1",
        createdAt: "2026-07-26T00:00:00Z",
        query: path.query,
        outcome: "streaming",
      }],
      clearHistory: async () => undefined,
      getPrivacy: async () => ({ historyEnabled: true }),
      setPrivacy,
    };
    render(
      <SavedWorkspace
        currentPath={path}
        indexVersion="index-1"
        onOpen={vi.fn()}
        client={client}
      />,
    );

    expect(await screen.findByText("Golden flow")).toBeInTheDocument();
    fireEvent.change(screen.getByRole("textbox", { name: "Name" }), {
      target: { value: "Current investigation" },
    });
    fireEvent.click(screen.getByRole("button", {
      name: "Save current path",
    }));
    await waitFor(() => expect(save).toHaveBeenCalledWith(
      expect.objectContaining({
        name: "Current investigation",
        indexVersion: "index-1",
      }),
      expect.any(AbortSignal),
    ));

    fireEvent.click(screen.getByRole("button", { name: "Revalidate" }));
    expect(await screen.findByText("Valid: 0 missing, 0 added"))
      .toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Export" }));
    const markdown = await screen.findByRole("textbox", {
      name: "Markdown export",
    });
    expect((markdown as HTMLTextAreaElement).value)
      .toContain("[redacted]/File.cs");

    fireEvent.click(screen.getByRole("checkbox", {
      name: "Keep local query history",
    }));
    await waitFor(() =>
      expect(setPrivacy).toHaveBeenCalledWith(
        false,
        expect.any(AbortSignal),
      ));
  });
});

function result(): PathResult {
  return {
    queryId: "query",
    query: {
      scopeId: "default",
      from: { canonicalKey: "a", query: null },
      to: { canonicalKey: "b", query: null },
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
  };
}
