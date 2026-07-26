import type {
  MarkdownExport,
  PathResult,
  PrivacySettings,
  QueryHistoryEntry,
  SavedPath,
  SavedPathRevalidation,
  SavedPathSummary,
  SavePathRequest,
  UpdateSavedPathRequest,
} from "./contracts";
import { apiRequest } from "./http";

export interface PersistenceClient {
  listSaved(signal: AbortSignal): Promise<SavedPathSummary[]>;
  getSaved(id: string, signal: AbortSignal): Promise<SavedPath>;
  save(request: SavePathRequest, signal: AbortSignal): Promise<SavedPath>;
  update(
    id: string,
    request: UpdateSavedPathRequest,
    signal: AbortSignal,
  ): Promise<SavedPath>;
  copy(id: string, signal: AbortSignal): Promise<SavedPath>;
  delete(id: string, signal: AbortSignal): Promise<void>;
  revalidate(
    id: string,
    confirmUpdate: boolean,
    signal: AbortSignal,
  ): Promise<SavedPathRevalidation>;
  exportMarkdown(
    id: string,
    includeEvidence: boolean,
    includeSensitivePaths: boolean,
    signal: AbortSignal,
  ): Promise<MarkdownExport>;
  listHistory(signal: AbortSignal): Promise<QueryHistoryEntry[]>;
  clearHistory(signal: AbortSignal): Promise<void>;
  getPrivacy(signal: AbortSignal): Promise<PrivacySettings>;
  setPrivacy(
    historyEnabled: boolean,
    signal: AbortSignal,
  ): Promise<PrivacySettings>;
}

async function noContent(
  path: string,
  signal: AbortSignal,
  init: RequestInit,
) {
  await apiRequest<unknown>(path, signal, init).catch((error) => {
    if (error instanceof SyntaxError) return;
    throw error;
  });
}

export const persistenceClient: PersistenceClient = {
  listSaved: (signal) =>
    apiRequest<SavedPathSummary[]>("/api/v1/saved-paths", signal),
  getSaved: (id, signal) =>
    apiRequest<SavedPath>(`/api/v1/saved-paths/${id}`, signal),
  save: (body, signal) =>
    apiRequest<SavedPath>("/api/v1/saved-paths", signal, {
      method: "POST",
      body: JSON.stringify(body),
    }),
  update: (id, body, signal) =>
    apiRequest<SavedPath>(`/api/v1/saved-paths/${id}`, signal, {
      method: "PATCH",
      body: JSON.stringify(body),
    }),
  copy: (id, signal) =>
    apiRequest<SavedPath>(`/api/v1/saved-paths/${id}/copy`, signal, {
      method: "POST",
    }),
  delete: (id, signal) =>
    noContent(`/api/v1/saved-paths/${id}`, signal, { method: "DELETE" }),
  revalidate: (id, confirmUpdate, signal) =>
    apiRequest<SavedPathRevalidation>(
      `/api/v1/saved-paths/${id}/revalidate`,
      signal,
      {
        method: "POST",
        body: JSON.stringify({ confirmUpdate }),
      },
    ),
  exportMarkdown: (
    id,
    includeEvidence,
    includeSensitivePaths,
    signal,
  ) =>
    apiRequest<MarkdownExport>(
      `/api/v1/saved-paths/${id}/export`,
      signal,
      {
        method: "POST",
        body: JSON.stringify({ includeEvidence, includeSensitivePaths }),
      },
    ),
  listHistory: (signal) =>
    apiRequest<QueryHistoryEntry[]>("/api/v1/history", signal),
  clearHistory: (signal) =>
    noContent("/api/v1/history", signal, { method: "DELETE" }),
  getPrivacy: (signal) =>
    apiRequest<PrivacySettings>("/api/v1/privacy", signal),
  setPrivacy: (historyEnabled, signal) =>
    apiRequest<PrivacySettings>("/api/v1/privacy", signal, {
      method: "PUT",
      body: JSON.stringify({ historyEnabled }),
    }),
};

export function savedPathResult(path: SavedPath): PathResult {
  return path.path;
}
