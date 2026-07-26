import type {
  PathProgressEvent,
  PathQuery,
  PathSession,
} from "./contracts";
import { apiFetch, apiRequest } from "./http";

export interface PathSessionClient {
  start(query: PathQuery, signal: AbortSignal): Promise<PathSession>;
  events(
    session: PathSession,
    onEvent: (event: PathProgressEvent) => void,
    signal: AbortSignal,
  ): Promise<void>;
  cancel(queryId: string, signal: AbortSignal): Promise<void>;
}

export const pathSessionClient: PathSessionClient = {
  start(query, signal) {
    return apiRequest<PathSession>("/api/v1/path-sessions", signal, {
      method: "POST",
      body: JSON.stringify(query),
    });
  },

  async events(session, onEvent, signal) {
    let after = 0;
    let terminal = false;
    for (let attempt = 0; attempt < 3 && !terminal; attempt++) {
      const separator = session.eventsUrl.includes("?") ? "&" : "?";
      const response = await apiFetch(
        `${session.eventsUrl}${separator}after=${after}`,
        signal,
        { headers: { Accept: "text/event-stream" } },
      );
      if (!response.ok || !response.body) {
        throw new Error(`Path event stream failed (${response.status}).`);
      }
      const decoder = new TextDecoder();
      const reader = response.body.getReader();
      let buffer = "";
      while (true) {
        const chunk = await reader.read();
        if (chunk.done) break;
        buffer += decoder.decode(chunk.value, { stream: true })
          .replaceAll("\r\n", "\n");
        let boundary = buffer.indexOf("\n\n");
        while (boundary >= 0) {
          const block = buffer.slice(0, boundary);
          buffer = buffer.slice(boundary + 2);
          const data = block
            .split("\n")
            .filter((line) => line.startsWith("data:"))
            .map((line) => line.slice(5).trimStart())
            .join("\n");
          if (data) {
            const event = JSON.parse(data) as PathProgressEvent;
            if (Number(event.sequence) > after) {
              after = Number(event.sequence);
              onEvent(event);
              terminal = event.kind === "Completed"
                || event.kind === "Cancelled"
                || event.kind === "Failed";
            }
          }
          boundary = buffer.indexOf("\n\n");
        }
      }
      if (!terminal && !signal.aborted) {
        await new Promise<void>((resolve, reject) => {
          const timer = window.setTimeout(resolve, 100 * (attempt + 1));
          signal.addEventListener("abort", () => {
            window.clearTimeout(timer);
            reject(signal.reason);
          }, { once: true });
        });
      }
    }
    if (!terminal && !signal.aborted) {
      throw new Error("Path event stream ended before a terminal event.");
    }
  },

  async cancel(queryId, signal) {
    const response = await apiFetch(
      `/api/v1/paths/${encodeURIComponent(queryId)}`,
      signal,
      { method: "DELETE" },
    );
    if (!response.ok && response.status !== 404) {
      throw new Error(`Path cancellation failed (${response.status}).`);
    }
  },
};
