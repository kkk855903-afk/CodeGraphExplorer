using System.Text.Json.Serialization;

namespace DevBitsLab.CodeGraphExplorer.Contracts;

public static class ApiVersions
{
    public const string V1 = "1.0";
    public const string RoutePrefix = "/api/v1";
}

public sealed record AppInfoDto(
    string ApiVersion,
    string ProductVersion,
    string Runtime,
    string OperatingSystem);

public sealed record McpHealthDto(
    string State,
    string? ServerName,
    string? ServerVersion,
    int RestartCount,
    IReadOnlyList<string> Tools,
    IReadOnlyList<string> Diagnostics,
    string? LastFailure);

public sealed record SourceRangeDto(
    string FilePath,
    int StartLine,
    int StartColumn,
    int EndLine,
    int EndColumn);

[JsonConverter(typeof(JsonStringEnumConverter<EvidenceConfidenceDto>))]
public enum EvidenceConfidenceDto
{
    Unknown,
    Exact,
    Semantic,
    Inferred,
    Runtime,
    Manual,
}

public sealed record EvidenceDto(
    SourceRangeDto Range,
    EvidenceConfidenceDto Confidence,
    string Producer,
    string? Condition,
    IReadOnlyDictionary<string, string>? Metadata);

public sealed record SymbolDto(
    string CanonicalKey,
    string DisplayName,
    string FullyQualifiedName,
    string Kind,
    string Language,
    string ScopeId,
    string? Project,
    string? Signature,
    SourceRangeDto Definition);

public sealed record AmbiguityDto(
    string Role,
    string Query,
    IReadOnlyList<SymbolDto> Candidates);

[JsonConverter(typeof(JsonStringEnumConverter<BoundaryKindDto>))]
public enum BoundaryKindDto
{
    None,
    Interface,
    Conditional,
    Async,
    Event,
    Process,
    Grpc,
    PInvoke,
    Native,
    StateChange,
    InputOutput,
    Exception,
}

public sealed record EdgeDto(
    string FromCanonicalKey,
    string ToCanonicalKey,
    string Relation,
    EvidenceConfidenceDto Confidence,
    BoundaryKindDto Boundary,
    bool Manual,
    IReadOnlyList<EvidenceDto> Evidence);

[JsonConverter(typeof(JsonStringEnumConverter<IndexStatusDto>))]
public enum IndexStatusDto
{
    Unknown,
    Indexing,
    Ok,
    Partial,
    Degraded,
}

public sealed record ProjectionStatusDto(
    string Name,
    string Status,
    bool Applicable,
    bool Authoritative,
    bool RetainedLastGood,
    int FailureCount);

public sealed record CompletenessDto(
    string Status,
    bool Partial,
    bool Truncated,
    bool AbsenceAuthoritative,
    bool RetainedLastGood,
    IReadOnlyList<ProjectionStatusDto> Projections,
    IReadOnlyList<string> Failures);

public sealed record IndexFailureDto(string Subject, string Reason);

public sealed record ScopeStatusDto(
    string Id,
    string Name,
    IndexStatusDto Status,
    string? StatusMessage,
    bool Isolated,
    DateTimeOffset? LastIndexedAt,
    int ProjectCount,
    IReadOnlyList<IndexFailureDto> FailedProjects,
    IReadOnlyList<IndexFailureDto> FailedFiles,
    CompletenessDto Completeness);

public sealed record SymbolSearchResultDto(
    string Query,
    IReadOnlyList<SymbolDto> Candidates,
    IReadOnlyList<SymbolCandidateGroupDto> Groups,
    AmbiguityDto? Ambiguity,
    CompletenessDto Completeness,
    string MatchMode,
    int Offset,
    int Limit,
    bool HasMore);

public sealed record SymbolCandidateGroupDto(
    string Key,
    string Label,
    IReadOnlyList<SymbolDto> Candidates);

[JsonConverter(typeof(JsonStringEnumConverter<PathStrategyDto>))]
public enum PathStrategyDto
{
    Shortest,
    HighestConfidence,
    KeyBoundaries,
}

public sealed record SymbolSelectorDto(
    string? CanonicalKey,
    string? Query);

public sealed record PathQueryDto(
    string ScopeId,
    SymbolSelectorDto From,
    SymbolSelectorDto? To,
    PathStrategyDto Strategy,
    int MaxDepth,
    int MaxCandidates,
    IReadOnlyList<string> MustPass,
    IReadOnlyList<string> ExcludedModules);

public sealed record ScoreFactorDto(
    string Name,
    double Value,
    string Explanation);

public sealed record PathScoreDto(
    double Total,
    IReadOnlyList<ScoreFactorDto> Factors);

[JsonConverter(typeof(JsonStringEnumConverter<PathNodeRoleDto>))]
public enum PathNodeRoleDto
{
    Unknown,
    Entry,
    UserInterface,
    Command,
    Application,
    Service,
    Contract,
    Handler,
    Interop,
    NativeExport,
    Algorithm,
    DataAccess,
}

[JsonConverter(typeof(JsonStringEnumConverter<PathCompressionReasonDto>))]
public enum PathCompressionReasonDto
{
    None,
    LinearImplementationDetail,
    GeneratedGlue,
}

public sealed record CollapsedPathStepDto(
    int OriginalIndex,
    SymbolDto Symbol,
    EdgeDto IncomingEdge,
    PathNodeRoleDto Role,
    string RoleLabel,
    BoundaryKindDto Boundary,
    IReadOnlyList<EvidenceDto> Evidence);

public sealed record PathStepDto(
    int Index,
    SymbolDto Symbol,
    EdgeDto? IncomingEdge,
    string Role,
    PathNodeRoleDto RoleKind,
    BoundaryKindDto Boundary,
    int CollapsedNodeCount,
    PathCompressionReasonDto CompressionReason,
    IReadOnlyList<CollapsedPathStepDto> CollapsedSteps,
    IReadOnlyList<EvidenceDto> Evidence);

[JsonConverter(typeof(JsonStringEnumConverter<PathBreakpointReasonDto>))]
public enum PathBreakpointReasonDto
{
    Unknown,
    AmbiguousSymbol,
    Reflection,
    DynamicDispatch,
    MissingProjection,
    ScopePartial,
    SearchLimit,
    Timeout,
    Cancelled,
    NoEvidence,
    RequiredWaypointMissing,
    ExcludedModule,
    IndexIncomplete,
    Truncated,
}

public sealed record BreakpointSuggestionDto(
    string Action,
    string Label,
    string? CandidateCanonicalKey);

public sealed record PathBreakpointDto(
    PathBreakpointReasonDto Reason,
    string Message,
    SymbolDto? LastResolvedSymbol,
    IReadOnlyList<SymbolDto> CandidateNextSteps,
    IReadOnlyList<BreakpointSuggestionDto> Suggestions);

public sealed record PathCandidateDto(
    string Id,
    int Rank,
    PathScoreDto Score,
    IReadOnlyList<PathStepDto> Steps,
    PathBreakpointDto? Breakpoint);

public sealed record PathResultDto(
    string QueryId,
    PathQueryDto Query,
    IReadOnlyList<PathCandidateDto> Paths,
    AmbiguityDto? Ambiguity,
    CompletenessDto Completeness);

[JsonConverter(typeof(JsonStringEnumConverter<PathProgressKindDto>))]
public enum PathProgressKindDto
{
    Started,
    Searching,
    FirstPath,
    Candidate,
    LimitReached,
    Completed,
    Cancelled,
    Failed,
}

public sealed record PathProgressEventDto(
    long Sequence,
    string QueryId,
    PathProgressKindDto Kind,
    DateTimeOffset OccurredAt,
    string Message,
    int ExpandedNodes,
    int DepthReached,
    PathCandidateDto? Candidate,
    CompletenessDto? Completeness);

public sealed record PathSessionDto(
    string QueryId,
    string EventsUrl,
    DateTimeOffset StartedAt);

public sealed record SourceSegmentDto(
    string ScopeId,
    string FilePath,
    int StartLine,
    int EndLine,
    string Content,
    string Sha256,
    DateTimeOffset LastModifiedAt,
    DateTimeOffset? LastIndexedAt,
    bool MayBeNewerThanIndex,
    bool Truncated);

public sealed record SourceSegmentRequestDto(
    string ScopeId,
    string FilePath,
    int StartLine,
    int EndLine);

[JsonConverter(typeof(JsonStringEnumConverter<SavedPathValidationStatusDto>))]
public enum SavedPathValidationStatusDto
{
    Unverified,
    Valid,
    Changed,
    PartiallyInvalid,
    Unverifiable,
}

public sealed record ManualRelationDto(
    string FromCanonicalKey,
    string ToCanonicalKey,
    string Label);

public sealed record SavePathRequestDto(
    string Name,
    PathResultDto Path,
    string? IndexVersion,
    string? GitRevision,
    string? Notes,
    string? Layout,
    bool Favorite,
    IReadOnlyList<ManualRelationDto> ManualRelations);

public sealed record UpdateSavedPathRequestDto(
    string? Name,
    string? Notes,
    string? Layout,
    bool? Favorite,
    IReadOnlyList<ManualRelationDto>? ManualRelations);

public sealed record SavedPathSummaryDto(
    string Id,
    string Name,
    bool Favorite,
    string ScopeId,
    string? IndexVersion,
    string? GitRevision,
    SavedPathValidationStatusDto ValidationStatus,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record SavedPathDto(
    SavedPathSummaryDto Summary,
    PathResultDto Path,
    string? Notes,
    string? Layout,
    IReadOnlyList<ManualRelationDto> ManualRelations);

public sealed record RevalidateSavedPathRequestDto(bool ConfirmUpdate);

public sealed record SavedPathRevalidationDto(
    SavedPathValidationStatusDto Status,
    IReadOnlyList<string> MissingCanonicalKeys,
    IReadOnlyList<string> AddedCanonicalKeys,
    bool SnapshotUpdated,
    PathResultDto? CurrentPath);

public sealed record ExportSavedPathRequestDto(
    bool IncludeEvidence,
    bool IncludeSensitivePaths);

public sealed record MarkdownExportDto(
    string FileName,
    string Content);

public sealed record QueryHistoryEntryDto(
    string Id,
    DateTimeOffset CreatedAt,
    PathQueryDto Query,
    string Outcome);

public sealed record DesktopPrivacySettingsDto(bool HistoryEnabled);

public sealed record DesktopMetricsDto(
    long PathQueries,
    long McpCalls,
    long McpFailures,
    double LastMcpDurationMilliseconds,
    double LastPathDurationMilliseconds,
    double LastFirstPathMilliseconds,
    long LastNodeCount,
    long LastEdgeCount,
    long CacheHits,
    long TruncatedQueries,
    long Breakpoints);

public sealed record ProblemDetailsDto(
    string Type,
    string Title,
    int Status,
    string? Detail,
    string? Instance,
    string Code,
    string TraceId,
    IReadOnlyDictionary<string, string[]>? Errors,
    CompletenessDto? Completeness);
