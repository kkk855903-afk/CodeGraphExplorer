using DevBitsLab.CodeGraphExplorer.Contracts;

namespace DevBitsLab.CodeGraphExplorer.Application.Paths;

public sealed class BreakpointExplainer(
    CompletenessEvaluator completenessEvaluator)
{
    public PathCandidateDto ExplainNoPath(
        PathResultDto source,
        ConstraintResult constraints)
    {
        if (source.Ambiguity is { } ambiguity)
        {
            return Breakpoint(
                PathBreakpointReasonDto.AmbiguousSymbol,
                $"The {ambiguity.Role} selector matched multiple symbols.",
                null,
                ambiguity.Candidates,
                new BreakpointSuggestionDto(
                    "select-candidate",
                    "Select one exact canonical symbol.",
                    ambiguity.Candidates.FirstOrDefault()?.CanonicalKey));
        }

        if (constraints.RejectionReason is { } rejection)
        {
            var rejected = constraints.Rejected.First();
            var blocked = rejection == PathBreakpointReasonDto.ExcludedModule
                ? rejected.Steps.FirstOrDefault(step =>
                    Matches(step.Symbol, constraints.RejectedValue))
                : null;
            return Breakpoint(
                rejection,
                rejection == PathBreakpointReasonDto.ExcludedModule
                    ? $"All candidates cross excluded module `{constraints.RejectedValue}`."
                    : $"No candidate contains required waypoint `{constraints.RejectedValue}`.",
                rejected.Steps.LastOrDefault()?.Symbol,
                blocked is null ? [] : [blocked.Symbol],
                rejection == PathBreakpointReasonDto.ExcludedModule
                    ? new BreakpointSuggestionDto(
                        "remove-exclusion",
                        "Allow the excluded module or choose another target.",
                        blocked?.Symbol.CanonicalKey)
                    : new BreakpointSuggestionDto(
                        "change-waypoint",
                        "Select a reachable required waypoint.",
                        null));
        }

        var existing = source.Paths
            .Select(path => path.Breakpoint)
            .FirstOrDefault(value => value is not null);
        if (existing is not null)
        {
            return new PathCandidateDto(
                "breakpoint",
                1,
                new PathScoreDto(0, []),
                [],
                existing);
        }

        if (!completenessEvaluator.CanAssertNoPath(source.Completeness))
        {
            return Breakpoint(
                completenessEvaluator.IncompleteReason(source.Completeness),
                "No complete path was returned, but the index or query was incomplete; absence is not authoritative.",
                null,
                [],
                new BreakpointSuggestionDto(
                    "inspect-completeness",
                    "Review failed projections or increase query limits.",
                    null));
        }

        return Breakpoint(
            PathBreakpointReasonDto.NoEvidence,
            "No evidence-backed path exists in the complete indexed universe.",
            null,
            [],
            new BreakpointSuggestionDto(
                "change-endpoint",
                "Choose another endpoint or inspect dynamic dispatch.",
                null));
    }

    private static PathCandidateDto Breakpoint(
        PathBreakpointReasonDto reason,
        string message,
        SymbolDto? last,
        IReadOnlyList<SymbolDto> next,
        BreakpointSuggestionDto suggestion) =>
        new(
            "breakpoint",
            1,
            new PathScoreDto(0, []),
            [],
            new PathBreakpointDto(
                reason,
                message,
                last,
                next,
                [suggestion]));

    private static bool Matches(SymbolDto symbol, string? value) =>
        value is not null
        && (symbol.CanonicalKey.Equals(value, StringComparison.Ordinal)
            || symbol.FullyQualifiedName.Equals(
                value,
                StringComparison.OrdinalIgnoreCase)
            || symbol.Project?.Equals(
                value,
                StringComparison.OrdinalIgnoreCase) == true);
}
