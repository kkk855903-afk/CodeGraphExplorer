import type { components } from "./generated";

export type AppInfo = components["schemas"]["AppInfoDto"];
export type McpHealth = components["schemas"]["McpHealthDto"];
export type ScopeStatus = components["schemas"]["ScopeStatusDto"];
export type Symbol = components["schemas"]["SymbolDto"];
export type SymbolSearchResult =
  components["schemas"]["SymbolSearchResultDto"];
export type PathQuery = components["schemas"]["PathQueryDto"];
export type PathResult = components["schemas"]["PathResultDto"];
export type PathCandidate = components["schemas"]["PathCandidateDto"];
export type PathStep = components["schemas"]["PathStepDto"];
export type BreakpointSuggestion =
  components["schemas"]["BreakpointSuggestionDto"];
export type PathProgressEvent =
  components["schemas"]["PathProgressEventDto"];
export type PathSession = components["schemas"]["PathSessionDto"];
export type SourceSegment = components["schemas"]["SourceSegmentDto"];
export type SavePathRequest = components["schemas"]["SavePathRequestDto"];
export type UpdateSavedPathRequest =
  components["schemas"]["UpdateSavedPathRequestDto"];
export type SavedPathSummary =
  components["schemas"]["SavedPathSummaryDto"];
export type SavedPath = components["schemas"]["SavedPathDto"];
export type SavedPathRevalidation =
  components["schemas"]["SavedPathRevalidationDto"];
export type MarkdownExport = components["schemas"]["MarkdownExportDto"];
export type QueryHistoryEntry =
  components["schemas"]["QueryHistoryEntryDto"];
export type PrivacySettings =
  components["schemas"]["DesktopPrivacySettingsDto"];
export type ProblemDetails = components["schemas"]["ProblemDetailsDto"];
