import { afterEach, describe, expect, it, vi } from "vitest";
import type { PathProgressEvent, PathSession } from "./contracts";
import { pathSessionClient } from "./pathSessions";

function progress(
  sequence: number,
  kind: PathProgressEvent["kind"],
): PathProgressEvent {
  return {
    sequence,
    queryId: "session-1",
    kind,
    occurredAt: new Date().toISOString(),
    message: kind,
    expandedNodes: 0,
    depthReached: 0,
    candidate: null,
    completeness: null,
  };
}

function response(...events: PathProgressEvent[]) {
  const encoder = new TextEncoder();
  const body = new ReadableStream<Uint8Array>({
    start(controller) {
      for (const event of events) {
        controller.enqueue(encoder.encode(
          `id: ${event.sequence}\r\nevent: ${event.kind.toLowerCase()}\r\ndata: ${JSON.stringify(event)}\r\n\r\n`,
        ));
      }
      controller.close();
    },
  });
  return new Response(body, {
    status: 200,
    headers: { "Content-Type": "text/event-stream" },
  });
}

afterEach(() => vi.unstubAllGlobals());

describe("pathSessionClient", () => {
  it("reconnects from the last sequence and ignores replay duplicates", async () => {
    const fetch = vi.fn()
      .mockResolvedValueOnce(response(progress(1, "Started")))
      .mockResolvedValueOnce(response(
        progress(1, "Started"),
        progress(2, "Completed"),
      ));
    vi.stubGlobal("fetch", fetch);
    const session: PathSession = {
      queryId: "session-1",
      eventsUrl: "/api/v1/paths/session-1/events",
      startedAt: new Date().toISOString(),
    };
    const received: number[] = [];

    await pathSessionClient.events(
      session,
      (event) => received.push(Number(event.sequence)),
      new AbortController().signal,
    );

    expect(received).toEqual([1, 2]);
    expect(fetch).toHaveBeenNthCalledWith(
      2,
      expect.stringContaining("after=1"),
      expect.anything(),
    );
  });
});
