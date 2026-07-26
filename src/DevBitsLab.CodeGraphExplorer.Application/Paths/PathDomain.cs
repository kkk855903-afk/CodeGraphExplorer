using DevBitsLab.CodeGraphExplorer.Application.Mcp;
using DevBitsLab.CodeGraphExplorer.Contracts;

namespace DevBitsLab.CodeGraphExplorer.Application.Paths;

public sealed record PathQuery(
    string ScopeId,
    string From,
    string? To,
    PathStrategyDto Strategy,
    int MaxDepth,
    int MaxCandidates,
    IReadOnlyList<string> MustPass,
    IReadOnlyList<string> ExcludedModules)
{
    public static PathQuery FromDto(PathQueryDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);
        if (string.IsNullOrWhiteSpace(dto.ScopeId)
            || dto.ScopeId is "*"
            || dto.ScopeId.Contains(',', StringComparison.Ordinal))
        {
            throw Invalid("A single explicit scope id is required.");
        }
        if (dto.MaxDepth is < 1 or > 12)
        {
            throw Invalid("Path maxDepth must be between 1 and 12.");
        }
        if (dto.MaxCandidates is < 1 or > 25)
        {
            throw Invalid("Path maxCandidates must be between 1 and 25.");
        }

        return new PathQuery(
            dto.ScopeId,
            Selector(dto.From, "from"),
            dto.To is null ? null : Selector(dto.To, "to"),
            dto.Strategy,
            dto.MaxDepth,
            dto.MaxCandidates,
            Clean(dto.MustPass),
            Clean(dto.ExcludedModules));
    }

    private static string Selector(SymbolSelectorDto selector, string role) =>
        !string.IsNullOrWhiteSpace(selector.CanonicalKey)
            ? selector.CanonicalKey.Trim()
            : !string.IsNullOrWhiteSpace(selector.Query)
                ? selector.Query.Trim()
                : throw Invalid($"Path {role} selector is empty.");

    private static IReadOnlyList<string> Clean(
        IReadOnlyList<string> values) =>
        values.Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private static McpCallException Invalid(string message) =>
        new(McpFailureKind.InvalidInput, message);
}

public sealed record ConstraintResult(
    IReadOnlyList<PathCandidateDto> Accepted,
    IReadOnlyList<PathCandidateDto> Rejected,
    PathBreakpointReasonDto? RejectionReason,
    string? RejectedValue);

public static class PathConstraintFilter
{
    public static ConstraintResult Apply(
        PathQuery query,
        IReadOnlyList<PathCandidateDto> candidates)
    {
        var accepted = new List<PathCandidateDto>();
        var rejected = new List<PathCandidateDto>();
        PathBreakpointReasonDto? reason = null;
        string? rejectedValue = null;

        foreach (var candidate in candidates.Where(path =>
                     path.Steps.Count > 0))
        {
            var excluded = query.ExcludedModules.FirstOrDefault(module =>
                candidate.Steps.Any(step => Matches(step.Symbol, module)));
            if (excluded is not null)
            {
                reason ??= PathBreakpointReasonDto.ExcludedModule;
                rejectedValue ??= excluded;
                rejected.Add(candidate);
                continue;
            }

            var missing = query.MustPass.FirstOrDefault(required =>
                !candidate.Steps.Any(step => Matches(
                    step.Symbol,
                    required)));
            if (missing is not null)
            {
                reason ??= PathBreakpointReasonDto.RequiredWaypointMissing;
                rejectedValue ??= missing;
                rejected.Add(candidate);
                continue;
            }
            accepted.Add(candidate);
        }

        return new ConstraintResult(
            accepted,
            rejected,
            reason,
            rejectedValue);
    }

    private static bool Matches(SymbolDto symbol, string value) =>
        symbol.CanonicalKey.Equals(value, StringComparison.Ordinal)
        || symbol.FullyQualifiedName.Equals(
            value,
            StringComparison.OrdinalIgnoreCase)
        || symbol.Project?.Equals(
            value,
            StringComparison.OrdinalIgnoreCase) == true
        || symbol.Definition.FilePath.Replace('\\', '/')
            .StartsWith(
                value.Replace('\\', '/').TrimEnd('/') + "/",
                StringComparison.OrdinalIgnoreCase);
}
