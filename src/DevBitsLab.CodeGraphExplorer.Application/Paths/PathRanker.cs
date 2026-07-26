using DevBitsLab.CodeGraphExplorer.Contracts;

namespace DevBitsLab.CodeGraphExplorer.Application.Paths;

public sealed class PathRanker
{
    public IReadOnlyList<PathCandidateDto> Rank(
        PathQuery query,
        IReadOnlyList<PathCandidateDto> candidates,
        CompletenessDto completeness)
    {
        return candidates
            .Select(candidate => Score(
                query.Strategy,
                candidate,
                completeness))
            .OrderByDescending(candidate => candidate.Score.Total)
            .ThenBy(candidate => candidate.Steps.Count)
            .ThenBy(Signature, StringComparer.Ordinal)
            .Select((candidate, index) => candidate with
            {
                Rank = index + 1,
            })
            .Take(query.MaxCandidates)
            .ToArray();
    }

    private static PathCandidateDto Score(
        PathStrategyDto strategy,
        PathCandidateDto candidate,
        CompletenessDto completeness)
    {
        var edges = candidate.Steps
            .Select(step => step.IncomingEdge)
            .Where(edge => edge is not null)
            .Cast<EdgeDto>()
            .ToArray();
        var confidence = edges.Length == 0
            ? 0
            : edges.Min(edge =>
                RelationNormalizer.Confidence(edge.Confidence));
        var producer = edges.SelectMany(edge => edge.Evidence)
            .Select(evidence =>
                RelationNormalizer.Producer(evidence.Producer))
            .DefaultIfEmpty(0.25)
            .Average();
        var evidence = edges.Length == 0
            ? 0
            : edges.Count(edge => edge.Evidence.Count > 0)
                / (double)edges.Length;
        var depth = 1d / Math.Max(1, edges.Length);
        var boundaries = Math.Min(
            1,
            edges.Count(edge => edge.Boundary != BoundaryKindDto.None)
                / 4d);
        var penalty = completeness.Partial ? -0.08 : 0;
        penalty += completeness.Truncated ? -0.12 : 0;

        List<ScoreFactorDto> factors = strategy switch
        {
            PathStrategyDto.Shortest =>
            [
                Factor("depth", depth * 0.65,
                    $"{edges.Length} hops; fewer hops rank first."),
                Factor("weakest-confidence", confidence * 0.25,
                    "Uses the weakest hop so one weak edge remains visible."),
                Factor("evidence-coverage", evidence * 0.10,
                    $"{edges.Count(edge => edge.Evidence.Count > 0)}/{edges.Length} hops carry evidence."),
            ],
            PathStrategyDto.HighestConfidence =>
            [
                Factor("weakest-confidence", confidence * 0.55,
                    "The path cannot be stronger than its weakest hop."),
                Factor("producer-reliability", producer * 0.25,
                    "Normalized from evidence producer provenance."),
                Factor("evidence-coverage", evidence * 0.15,
                    $"{edges.Count(edge => edge.Evidence.Count > 0)}/{edges.Length} hops carry evidence."),
                Factor("depth-tiebreak", depth * 0.05,
                    "Shorter paths break otherwise similar evidence."),
            ],
            PathStrategyDto.KeyBoundaries =>
            [
                Factor("key-boundaries", boundaries * 0.55,
                    "Rewards explicit conditional, async, process, gRPC, P/Invoke, state, I/O, exception, and interface boundaries."),
                Factor("weakest-confidence", confidence * 0.25,
                    "Boundary coverage never hides a weak hop."),
                Factor("producer-reliability", producer * 0.10,
                    "Normalized from evidence producer provenance."),
                Factor("evidence-coverage", evidence * 0.10,
                    $"{edges.Count(edge => edge.Evidence.Count > 0)}/{edges.Length} hops carry evidence."),
            ],
            _ => throw new ArgumentOutOfRangeException(
                nameof(strategy),
                strategy,
                "Unknown path strategy."),
        };
        if (penalty != 0)
        {
            factors.Add(Factor(
                "completeness-penalty",
                penalty,
                "Partial or truncated source results reduce the score without discarding evidence-backed paths."));
        }

        return candidate with
        {
            Score = new PathScoreDto(
                Math.Round(factors.Sum(factor => factor.Value), 6),
                factors),
        };
    }

    private static ScoreFactorDto Factor(
        string name,
        double value,
        string explanation) =>
        new(name, Math.Round(value, 6), explanation);

    private static string Signature(PathCandidateDto candidate) =>
        string.Join(
            "\u001f",
            candidate.Steps.Select(step => step.Symbol.CanonicalKey));
}
