using System.Globalization;
using System.Text.Json;
using System.Diagnostics;
using DevBitsLab.CodeGraphExplorer.Application.Diagnostics;
using DevBitsLab.CodeGraphExplorer.Application.Mcp;
using DevBitsLab.CodeGraphExplorer.Contracts;

namespace DevBitsLab.CodeGraphExplorer.Application.Services;

public sealed class StructuredMcpQueryServices(
    IMcpClientManager manager) :
    IMcpHealthService,
    IScopeQueryService,
    IScopeAccessService,
    ISymbolSearchService,
    IExecutionPathCandidateSource
{
    public async Task<McpHealthDto> GetAsync(
        CancellationToken cancellationToken)
    {
        await manager.StartAsync(cancellationToken).ConfigureAwait(false);
        var snapshot = manager.Snapshot;
        return new McpHealthDto(
            snapshot.State.ToString().ToLowerInvariant(),
            snapshot.ServerName,
            snapshot.ServerVersion,
            snapshot.RestartCount,
            snapshot.Tools,
            snapshot.StandardError,
            snapshot.LastFailure);
    }

    public async Task<IReadOnlyList<ScopeStatusDto>> ListAsync(
        CancellationToken cancellationToken)
    {
        var root = await CallAsync(
            "list_scopes",
            new Dictionary<string, object?>(),
            cancellationToken).ConfigureAwait(false);
        return RequiredArray(root, "scopes")
            .EnumerateArray()
            .Select(MapScope)
            .ToArray();
    }

    public async Task<ScopeAccessDescriptor> GetAsync(
        string scopeId,
        CancellationToken cancellationToken)
    {
        ValidateSingleScope(scopeId);
        var root = await CallAsync(
            "list_scopes",
            new Dictionary<string, object?>(),
            cancellationToken).ConfigureAwait(false);
        var scope = RequiredArray(root, "scopes")
            .EnumerateArray()
            .SingleOrDefault(item =>
                RequiredString(item, "id") == scopeId);
        if (scope.ValueKind == JsonValueKind.Undefined)
        {
            throw new McpCallException(
                McpFailureKind.Unavailable,
                $"Scope `{scopeId}` is not registered.");
        }
        return new ScopeAccessDescriptor(
            scopeId,
            RequiredString(scope, "root"),
            OptionalArray(scope, "exclude")
                .Select(item => item.GetString()
                    ?? throw Protocol(
                        "Scope exclude entries must be strings."))
                .ToArray(),
            ParseDate(OptionalString(scope, "last_indexed_at")));
    }

    public async Task<SymbolSearchResultDto> SearchAsync(
        string scopeId,
        string? query,
        string? fileHint,
        string? kind,
        int offset,
        int limit,
        CancellationToken cancellationToken)
    {
        ValidateSingleScope(scopeId);
        var normalizedQuery = query?.Trim();
        var normalizedFileHint = fileHint?.Trim();
        if (string.IsNullOrWhiteSpace(normalizedQuery)
            && string.IsNullOrWhiteSpace(normalizedFileHint))
        {
            throw new McpCallException(
                McpFailureKind.InvalidInput,
                "A symbol query or file hint is required.");
        }
        if (limit is < 1 or > 100)
        {
            throw new McpCallException(
                McpFailureKind.InvalidInput,
                "Symbol search limit must be between 1 and 100.");
        }
        if (offset is < 0 or > 500)
        {
            throw new McpCallException(
                McpFailureKind.InvalidInput,
                "Symbol search offset must be between 0 and 500.");
        }

        var scopeStatus = (await ListAsync(cancellationToken)
                .ConfigureAwait(false))
            .SingleOrDefault(scope => scope.Id == scopeId)
            ?? throw new McpCallException(
                McpFailureKind.Unavailable,
                $"Scope `{scopeId}` is not registered.");
        SymbolDto[] matches;
        string matchMode;
        if (string.IsNullOrWhiteSpace(normalizedQuery))
        {
            var root = await CallAsync(
                "list_symbols_in_file",
                new Dictionary<string, object?>
                {
                    ["path"] = normalizedFileHint,
                    ["scope"] = scopeId,
                },
                cancellationToken).ConfigureAwait(false);
            var filePath = RequiredString(root, "file_path");
            matches = RequiredArray(root, "symbols")
                .EnumerateArray()
                .Select(hit => MapFileSymbol(hit, filePath, scopeId))
                .Where(candidate => string.IsNullOrWhiteSpace(kind)
                    || candidate.Kind.Equals(
                        kind.Trim(),
                        StringComparison.OrdinalIgnoreCase))
                .ToArray();
            matchMode = "file";
        }
        else
        {
            var fetchLimit = string.IsNullOrWhiteSpace(normalizedFileHint)
                ? Math.Min(200, offset + limit + 1)
                : 200;
            var arguments = new Dictionary<string, object?>
            {
                ["query"] = normalizedQuery,
                ["topK"] = fetchLimit,
                ["scope"] = scopeId,
            };
            if (!string.IsNullOrWhiteSpace(kind))
            {
                arguments["kind"] = kind.Trim();
            }

            var root = await CallAsync(
                "find_symbol",
                arguments,
                cancellationToken).ConfigureAwait(false);
            matches = RequiredArray(root, "hits")
                .EnumerateArray()
                .Select(hit => MapSearchSymbol(hit, scopeId))
                .Where(candidate =>
                    string.IsNullOrWhiteSpace(normalizedFileHint)
                    || candidate.Definition.FilePath.Contains(
                        normalizedFileHint,
                        StringComparison.OrdinalIgnoreCase))
                .ToArray();
            matchMode = normalizedQuery.Contains('(')
                ? "signature"
                : normalizedQuery.Contains('.')
                    || normalizedQuery.Contains(':')
                    ? "qualified-name"
                    : "name";
        }

        var candidates = matches
            .Skip(offset)
            .Take(limit)
            .ToArray();
        var ambiguity = candidates.Length > 1
            ? new AmbiguityDto(
                "symbol",
                normalizedQuery ?? normalizedFileHint!,
                candidates)
            : null;
        var groups = candidates
            .GroupBy(candidate => string.Join(
                ":",
                candidate.ScopeId,
                candidate.Project ?? "(workspace)",
                candidate.Kind))
            .Select(group => new SymbolCandidateGroupDto(
                group.Key,
                $"{group.First().Project ?? "Workspace"} · {group.First().Kind}",
                group.ToArray()))
            .ToArray();
        return new SymbolSearchResultDto(
            normalizedQuery ?? normalizedFileHint!,
            candidates,
            groups,
            ambiguity,
            scopeStatus.Completeness,
            matchMode,
            offset,
            limit,
            matches.Length > offset + candidates.Length);
    }

    public async Task<PathResultDto> QueryCandidatesAsync(
        PathQueryDto query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        ValidateSingleScope(query.ScopeId);
        if (query.MaxDepth is < 1 or > 12)
        {
            throw Invalid("Path maxDepth must be between 1 and 12.");
        }
        if (query.MaxCandidates is < 1 or > 25)
        {
            throw Invalid("Path maxCandidates must be between 1 and 25.");
        }
        var from = SelectorValue(query.From, "from");
        var to = query.To is null
            ? null
            : SelectorValue(query.To, "to");
        var arguments = new Dictionary<string, object?>
        {
            ["from"] = from,
            ["profile"] = "execution",
            ["maxDepth"] = query.MaxDepth,
            ["maxPaths"] = query.MaxCandidates,
            ["maxNodes"] = 1000,
            ["scope"] = query.ScopeId,
            ["detail"] = "detail",
        };
        if (to is not null)
        {
            arguments["to"] = to;
        }

        var root = await CallAsync(
            "trace_call_path",
            arguments,
            cancellationToken).ConfigureAwait(false);
        var scopes = RequiredArray(root, "scopes");
        var scope = scopes.GetArrayLength() == 1
            ? scopes[0]
            : throw Protocol("Execution path must return exactly one scope.");
        var completeness = MapCompleteness(scope);
        var paths = RequiredArray(scope, "paths")
            .EnumerateArray()
            .Select((path, index) => MapPath(
                path,
                query.ScopeId,
                index + 1))
            .ToArray();
        var ambiguity = MapPathAmbiguity(scope, query.ScopeId);
        var breakpoint = paths.Length == 0
            ? MapBreakpoint(scope, completeness, query.ScopeId)
            : null;
        if (breakpoint is not null)
        {
            paths =
            [
                new PathCandidateDto(
                    "breakpoint",
                    1,
                    new PathScoreDto(0, []),
                    [],
                    breakpoint),
            ];
        }

        return new PathResultDto(
            Guid.NewGuid().ToString("N"),
            query,
            paths,
            ambiguity,
            completeness);
    }

    private async Task<JsonElement> CallAsync(
        string name,
        IReadOnlyDictionary<string, object?> arguments,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            var result = await manager.CallToolAsync(
                name,
                arguments,
                cancellationToken).ConfigureAwait(false);
            DesktopTelemetry.RecordMcp(
                stopwatch.Elapsed.TotalMilliseconds,
                failed: false);
            return result.StructuredContent!.Value;
        }
        catch (McpCallException ex)
            when (ex.Kind == McpFailureKind.ToolError
                && ex.StructuredError is { } error)
        {
            DesktopTelemetry.RecordMcp(
                stopwatch.Elapsed.TotalMilliseconds,
                failed: true);
            throw ClassifyToolError(error, ex);
        }
        catch
        {
            DesktopTelemetry.RecordMcp(
                stopwatch.Elapsed.TotalMilliseconds,
                failed: true);
            throw;
        }
    }

    private static ScopeStatusDto MapScope(JsonElement scope)
    {
        var statusText = RequiredString(scope, "status");
        var failures = OptionalArray(scope, "failed_projects")
            .Concat(OptionalArray(scope, "failed_files"))
            .Select(failure => new IndexFailureDto(
                OptionalString(failure, "name")
                    ?? OptionalString(failure, "path")
                    ?? "unknown",
                RequiredString(failure, "reason")))
            .ToArray();
        var status = statusText switch
        {
            "ok" => IndexStatusDto.Ok,
            "partial" => IndexStatusDto.Partial,
            "degraded" => IndexStatusDto.Degraded,
            "indexing" => IndexStatusDto.Indexing,
            _ => IndexStatusDto.Unknown,
        };
        var partial = status != IndexStatusDto.Ok;
        return new ScopeStatusDto(
            RequiredString(scope, "id"),
            RequiredString(scope, "name"),
            status,
            OptionalString(scope, "status_message"),
            RequiredBoolean(scope, "isolated"),
            ParseDate(OptionalString(scope, "last_indexed_at")),
            RequiredInt32(scope, "project_count"),
            OptionalArray(scope, "failed_projects")
                .Select(item => new IndexFailureDto(
                    RequiredString(item, "name"),
                    RequiredString(item, "reason")))
                .ToArray(),
            OptionalArray(scope, "failed_files")
                .Select(item => new IndexFailureDto(
                    RequiredString(item, "path"),
                    RequiredString(item, "reason")))
                .ToArray(),
            new CompletenessDto(
                statusText,
                partial,
                Truncated: false,
                AbsenceAuthoritative: status == IndexStatusDto.Ok,
                RetainedLastGood: false,
                [],
                failures.Select(failure =>
                    $"{failure.Subject}: {failure.Reason}").ToArray()));
    }

    private static SymbolDto MapSearchSymbol(
        JsonElement hit,
        string scopeId) =>
        new(
            RequiredString(hit, "canonical_key"),
            DisplayName(RequiredString(hit, "fqn")),
            RequiredString(hit, "fqn"),
            RequiredString(hit, "kind"),
            Language(RequiredString(hit, "canonical_key")),
            scopeId,
            Project(RequiredString(hit, "file_path")),
            OptionalString(hit, "signature"),
            new SourceRangeDto(
                RequiredString(hit, "file_path"),
                RequiredInt32(hit, "start_line"),
                RequiredInt32(hit, "start_column"),
                RequiredInt32(hit, "end_line"),
                RequiredInt32(hit, "end_column")));

    private static SymbolDto MapFileSymbol(
        JsonElement hit,
        string filePath,
        string scopeId)
    {
        var canonicalKey = RequiredString(hit, "canonical_key");
        var fqn = RequiredString(hit, "fqn");
        return new SymbolDto(
            canonicalKey,
            RequiredString(hit, "name"),
            fqn,
            RequiredString(hit, "kind"),
            Language(canonicalKey),
            scopeId,
            Project(filePath),
            OptionalString(hit, "signature"),
            new SourceRangeDto(
                filePath,
                RequiredInt32(hit, "line"),
                RequiredInt32(hit, "column"),
                RequiredInt32(hit, "end_line"),
                RequiredInt32(hit, "end_column")));
    }

    private static PathCandidateDto MapPath(
        JsonElement path,
        string scopeId,
        int rank)
    {
        var hops = RequiredArray(path, "hops").EnumerateArray().ToArray();
        var steps = new List<PathStepDto>();
        if (hops.Length > 0)
        {
            steps.Add(MapStep(
                RequiredObject(hops[0], "from"),
                incoming: null,
                scopeId,
                index: 0));
        }
        for (var index = 0; index < hops.Length; index++)
        {
            var edge = MapEdge(hops[index]);
            steps.Add(MapStep(
                RequiredObject(hops[index], "to"),
                edge,
                scopeId,
                index + 1));
        }
        var confidence = RequiredString(path, "confidence");
        return new PathCandidateDto(
            $"mcp-{rank}",
            rank,
            new PathScoreDto(
                ConfidenceScore(confidence),
                [new ScoreFactorDto(
                    "mcp-order",
                    ConfidenceScore(confidence),
                    "Candidate order and weakest-hop confidence returned by trace_call_path.")]),
            steps,
            null);
    }

    private static PathStepDto MapStep(
        JsonElement symbolElement,
        EdgeDto? incoming,
        string scopeId,
        int index)
    {
        var symbol = MapPathSymbol(symbolElement, scopeId);
        return new PathStepDto(
            index,
            symbol,
            incoming,
            Role(symbol, incoming),
            RoleKind(symbol, incoming, index),
            incoming?.Boundary ?? BoundaryKindDto.None,
            0,
            PathCompressionReasonDto.None,
            [],
            incoming?.Evidence ?? []);
    }

    private static SymbolDto MapPathSymbol(
        JsonElement symbol,
        string scopeId)
    {
        var canonicalKey = RequiredString(symbol, "canonical_key");
        var fqn = RequiredString(symbol, "fqn");
        var file = RequiredString(symbol, "file_path");
        return new SymbolDto(
            canonicalKey,
            DisplayName(fqn),
            fqn,
            RequiredString(symbol, "kind"),
            Language(canonicalKey),
            scopeId,
            Project(file),
            null,
            new SourceRangeDto(
                file,
                RequiredInt32(symbol, "line"),
                RequiredInt32(symbol, "column"),
                RequiredInt32(symbol, "end_line"),
                RequiredInt32(symbol, "end_column")));
    }

    private static EdgeDto MapEdge(JsonElement hop)
    {
        var from = RequiredObject(hop, "from");
        var to = RequiredObject(hop, "to");
        var relation = RequiredString(hop, "relation");
        var evidence = RequiredArray(hop, "evidence")
            .EnumerateArray()
            .Select(MapEvidence)
            .ToArray();
        return new EdgeDto(
            RequiredString(from, "canonical_key"),
            RequiredString(to, "canonical_key"),
            relation,
            Confidence(RequiredString(hop, "confidence")),
            Boundary(relation, from, to),
            Manual: false,
            evidence);
    }

    private static EvidenceDto MapEvidence(JsonElement evidence) =>
        new(
            new SourceRangeDto(
                RequiredString(evidence, "file_path"),
                RequiredInt32(evidence, "start_line"),
                RequiredInt32(evidence, "start_column"),
                RequiredInt32(evidence, "end_line"),
                RequiredInt32(evidence, "end_column")),
            Confidence(RequiredString(evidence, "confidence")),
            RequiredString(evidence, "producer"),
            Metadata(evidence).TryGetValue("condition", out var condition)
                ? condition
                : null,
            Metadata(evidence));

    private static CompletenessDto MapCompleteness(JsonElement scope)
    {
        var truncated = RequiredBoolean(scope, "truncated");
        if (!scope.TryGetProperty("execution_state", out var state)
            || state.ValueKind == JsonValueKind.Null)
        {
            return new CompletenessDto(
                "unknown",
                Partial: true,
                truncated,
                AbsenceAuthoritative: false,
                RetainedLastGood: false,
                [],
                ["execution_state missing"]);
        }
        return new CompletenessDto(
            RequiredString(state, "status"),
            RequiredBoolean(state, "partial"),
            truncated,
            RequiredBoolean(state, "absence_authoritative"),
            RequiredBoolean(state, "retained_last_good"),
            RequiredArray(state, "projections").EnumerateArray()
                .Select(projection => new ProjectionStatusDto(
                    RequiredString(projection, "name"),
                    RequiredString(projection, "status"),
                    RequiredBoolean(projection, "applicable"),
                    RequiredBoolean(projection, "authoritative"),
                    RequiredBoolean(
                        projection,
                        "retained_last_good"),
                    RequiredInt32(projection, "failure_count")))
                .ToArray(),
            RequiredArray(state, "failures").EnumerateArray()
                .Select(item => item.GetString()
                    ?? throw Protocol("Failure must be a string."))
                .ToArray());
    }

    private static AmbiguityDto? MapPathAmbiguity(
        JsonElement scope,
        string scopeId)
    {
        var role = OptionalString(scope, "ambiguous_role");
        if (role is null)
        {
            return null;
        }
        var candidates = OptionalArray(scope, "candidates")
            .Select(candidate => MapPathSymbol(candidate, scopeId))
            .ToArray();
        return new AmbiguityDto(role, role, candidates);
    }

    private static PathBreakpointDto? MapBreakpoint(
        JsonElement scope,
        CompletenessDto completeness,
        string scopeId)
    {
        var note = OptionalString(scope, "note") ?? "No path returned.";
        var nextSteps = OptionalArray(scope, "candidate_next_steps")
            .Select(candidate => MapPathSymbol(candidate, scopeId))
            .ToArray();
        var candidates = nextSteps.Length > 0
            ? nextSteps
            : OptionalArray(scope, "candidates")
                .Select(candidate => MapPathSymbol(candidate, scopeId))
                .ToArray();
        var lastResolved = OptionalObject(scope, "last_resolved") is { } last
            ? MapPathSymbol(last, scopeId)
            : null;
        var reason = OptionalString(scope, "ambiguous_role") is not null
            ? PathBreakpointReasonDto.AmbiguousSymbol
            : RequiredBoolean(scope, "truncated")
                ? PathBreakpointReasonDto.Truncated
                : completeness.Partial
                    ? PathBreakpointReasonDto.IndexIncomplete
                    : PathBreakpointReasonDto.NoEvidence;
        return new PathBreakpointDto(
            reason,
            note,
            lastResolved,
            candidates,
            candidates.Select(candidate => new BreakpointSuggestionDto(
                "select-candidate",
                $"Continue from {candidate.DisplayName}",
                candidate.CanonicalKey))
                .DefaultIfEmpty(new BreakpointSuggestionDto(
                    completeness.Partial
                        ? "inspect-completeness"
                        : "change-endpoint",
                    completeness.Partial
                        ? "Review incomplete projections before concluding no path."
                        : "Choose another endpoint or inspect dynamic dispatch.",
                    null))
                .ToArray());
    }

    private static BoundaryKindDto Boundary(
        string relation,
        JsonElement from,
        JsonElement to) =>
        relation switch
        {
            "grpc-calls" or "rpc-dispatches-to" =>
                BoundaryKindDto.Grpc,
            "pinvoke-maps-to" => BoundaryKindDto.PInvoke,
            "interface-dispatches-to" => BoundaryKindDto.Interface,
            "handles-event" or "raises-event"
                or "event-dispatches-to" or "subscribes-handler" =>
                BoundaryKindDto.Event,
            "schedules" or "dispatches" => BoundaryKindDto.Async,
            _ when Language(RequiredString(from, "canonical_key"))
                != Language(RequiredString(to, "canonical_key")) =>
                BoundaryKindDto.Native,
            _ => BoundaryKindDto.None,
        };

    private static string Role(SymbolDto symbol, EdgeDto? incoming) =>
        incoming?.Boundary switch
        {
            BoundaryKindDto.Grpc => "gRPC boundary",
            BoundaryKindDto.PInvoke => "P/Invoke boundary",
            BoundaryKindDto.Interface => "implementation choice",
            _ when symbol.Language == "xaml" => "UI entry",
            _ when symbol.Language is "c" or "cpp" => "native code",
            _ => "code",
        };

    private static PathNodeRoleDto RoleKind(
        SymbolDto symbol,
        EdgeDto? incoming,
        int index) =>
        index == 0 ? PathNodeRoleDto.Entry
        : incoming?.Boundary == BoundaryKindDto.Grpc
            ? PathNodeRoleDto.Contract
        : incoming?.Boundary == BoundaryKindDto.PInvoke
            ? PathNodeRoleDto.Interop
        : symbol.Language == "xaml"
            ? PathNodeRoleDto.UserInterface
        : symbol.Language is "c" or "cpp"
            ? PathNodeRoleDto.Algorithm
        : PathNodeRoleDto.Application;

    private static EvidenceConfidenceDto Confidence(string value) =>
        value.ToLowerInvariant() switch
        {
            "exact" => EvidenceConfidenceDto.Exact,
            "semantic" => EvidenceConfidenceDto.Semantic,
            "inferred" => EvidenceConfidenceDto.Inferred,
            "runtime" => EvidenceConfidenceDto.Runtime,
            "manual" => EvidenceConfidenceDto.Manual,
            _ => EvidenceConfidenceDto.Unknown,
        };

    private static double ConfidenceScore(string value) =>
        Confidence(value) switch
        {
            EvidenceConfidenceDto.Exact => 1,
            EvidenceConfidenceDto.Semantic => 0.8,
            EvidenceConfidenceDto.Inferred => 0.5,
            _ => 0.25,
        };

    private static IReadOnlyDictionary<string, string> Metadata(
        JsonElement element)
    {
        if (!element.TryGetProperty("metadata", out var metadata)
            || metadata.ValueKind is JsonValueKind.Null
                or JsonValueKind.Undefined)
        {
            return new Dictionary<string, string>();
        }
        if (metadata.ValueKind != JsonValueKind.Object)
        {
            throw Protocol("metadata must be an object.");
        }
        return metadata.EnumerateObject().ToDictionary(
            property => property.Name,
            property => property.Value.ValueKind == JsonValueKind.String
                ? property.Value.GetString() ?? string.Empty
                : property.Value.GetRawText(),
            StringComparer.Ordinal);
    }

    private static string SelectorValue(
        SymbolSelectorDto selector,
        string role)
    {
        if (!string.IsNullOrWhiteSpace(selector.CanonicalKey))
        {
            return selector.CanonicalKey.Trim();
        }
        if (!string.IsNullOrWhiteSpace(selector.Query))
        {
            return selector.Query.Trim();
        }
        throw Invalid($"Path {role} selector is empty.");
    }

    private static void ValidateSingleScope(string scopeId)
    {
        if (string.IsNullOrWhiteSpace(scopeId)
            || scopeId.Contains(',', StringComparison.Ordinal)
            || scopeId == "*")
        {
            throw Invalid("A single explicit scope id is required.");
        }
    }

    private static McpCallException ClassifyToolError(
        JsonElement error,
        McpCallException original)
    {
        var code = OptionalString(error, "error") ?? "tool_error";
        var kind = code switch
        {
            "bad_argument" or "invalid_input" =>
                McpFailureKind.InvalidInput,
            "ambiguous" => McpFailureKind.Ambiguous,
            "scope_partial" => McpFailureKind.ScopePartial,
            "timeout" => McpFailureKind.Timeout,
            "truncated" => McpFailureKind.Truncated,
            _ => McpFailureKind.ToolError,
        };
        return new McpCallException(
            kind,
            $"MCP tool failed with structured code `{code}`.",
            original,
            error);
    }

    private static JsonElement RequiredObject(
        JsonElement element,
        string name)
    {
        var value = Required(element, name);
        return value.ValueKind == JsonValueKind.Object
            ? value
            : throw Protocol($"`{name}` must be an object.");
    }

    private static JsonElement RequiredArray(
        JsonElement element,
        string name)
    {
        var value = Required(element, name);
        return value.ValueKind == JsonValueKind.Array
            ? value
            : throw Protocol($"`{name}` must be an array.");
    }

    private static IEnumerable<JsonElement> OptionalArray(
        JsonElement element,
        string name)
    {
        if (!element.TryGetProperty(name, out var value)
            || value.ValueKind == JsonValueKind.Null)
        {
            return [];
        }
        return value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().ToArray()
            : throw Protocol($"`{name}` must be an array.");
    }

    private static JsonElement? OptionalObject(
        JsonElement element,
        string name)
    {
        if (!element.TryGetProperty(name, out var value)
            || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }
        return value.ValueKind == JsonValueKind.Object
            ? value
            : throw Protocol($"`{name}` must be an object.");
    }

    private static JsonElement Required(
        JsonElement element,
        string name) =>
        element.TryGetProperty(name, out var value)
            ? value
            : throw Protocol($"Required MCP field `{name}` is missing.");

    private static string RequiredString(
        JsonElement element,
        string name) =>
        Required(element, name).ValueKind == JsonValueKind.String
            ? Required(element, name).GetString()
                ?? throw Protocol($"`{name}` must not be null.")
            : throw Protocol($"`{name}` must be a string.");

    private static string? OptionalString(
        JsonElement element,
        string name) =>
        !element.TryGetProperty(name, out var value)
            || value.ValueKind is JsonValueKind.Null
                or JsonValueKind.Undefined
            ? null
            : value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : throw Protocol($"`{name}` must be a string or null.");

    private static bool RequiredBoolean(
        JsonElement element,
        string name) =>
        Required(element, name).ValueKind is JsonValueKind.True
            or JsonValueKind.False
            ? Required(element, name).GetBoolean()
            : throw Protocol($"`{name}` must be a boolean.");

    private static int RequiredInt32(
        JsonElement element,
        string name) =>
        Required(element, name).TryGetInt32(out var value)
            ? value
            : throw Protocol($"`{name}` must be an integer.");

    private static DateTimeOffset? ParseDate(string? value) =>
        value is null
            ? null
            : DateTimeOffset.TryParse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var parsed)
                ? parsed
                : throw Protocol("last_indexed_at must be ISO-8601.");

    private static string Language(string canonicalKey)
    {
        var separator = canonicalKey.IndexOf(':');
        return separator > 0
            ? canonicalKey[..separator].ToLowerInvariant()
            : "unknown";
    }

    private static string DisplayName(string fqn)
    {
        var parameterStart = fqn.IndexOf('(');
        var nameEnd = parameterStart >= 0 ? parameterStart : fqn.Length;
        var lastDot = nameEnd > 0
            ? fqn.LastIndexOf('.', nameEnd - 1)
            : -1;
        return fqn[(lastDot + 1)..nameEnd];
    }

    private static string? Project(string path)
    {
        if (Path.IsPathRooted(path))
        {
            return null;
        }
        var normalized = path.Replace('\\', '/').Trim('/');
        var separator = normalized.IndexOf('/');
        return separator > 0 ? normalized[..separator] : null;
    }

    private static McpCallException Invalid(string message) =>
        new(McpFailureKind.InvalidInput, message);

    private static McpCallException Protocol(string message) =>
        new(McpFailureKind.Protocol, message);
}
