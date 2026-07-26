interface Bootstrap {
  apiBase: string;
  token: string;
}

function readBootstrap(): Bootstrap {
  const values = new URLSearchParams(window.location.hash.slice(1));
  const token = values.get("session") ?? "";
  const apiBase = values.get("api") ?? window.location.origin;
  if (window.location.hash) {
    window.history.replaceState(
      null,
      "",
      `${window.location.pathname}${window.location.search}`,
    );
  }
  return { apiBase: apiBase.replace(/\/$/, ""), token };
}

const bootstrap = readBootstrap();

export function apiFetch(
  path: string,
  signal: AbortSignal,
  init?: RequestInit,
): Promise<Response> {
  return fetch(`${bootstrap.apiBase}${path}`, {
    ...init,
    signal,
    headers: {
      "Content-Type": "application/json",
      "X-SourceGraph-Session": bootstrap.token,
      ...init?.headers,
    },
  });
}

export async function apiRequest<T>(
  path: string,
  signal: AbortSignal,
  init?: RequestInit,
): Promise<T> {
  const response = await apiFetch(path, signal, init);
  if (!response.ok) {
    const problem = (await response.json()) as { detail?: string };
    throw new Error(problem.detail ?? `Request failed (${response.status}).`);
  }
  return (await response.json()) as T;
}
