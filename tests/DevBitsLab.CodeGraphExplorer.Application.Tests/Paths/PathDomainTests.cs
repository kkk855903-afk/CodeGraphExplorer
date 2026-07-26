using DevBitsLab.CodeGraphExplorer.Application.Paths;
using DevBitsLab.CodeGraphExplorer.Application.Services;
using DevBitsLab.CodeGraphExplorer.Contracts;
using FluentAssertions;

namespace DevBitsLab.CodeGraphExplorer.Application.Tests.Paths;

public sealed class PathDomainTests
{
    [Fact]
    public void GoldenEightHopPath_isReadableAndCompressionIsReversible()
    {
        var candidate = GoldenCandidate();
        var normalized = RelationNormalizer.Normalize(candidate);
        var compressor = new PathCompressor();

        var compressed = compressor.Compress(normalized);
        var expanded = compressor.Expand(compressed);

        expanded.Select(step => step.Symbol.CanonicalKey)
            .Should().Equal(candidate.Steps.Select(step =>
                step.Symbol.CanonicalKey));
        expanded.Select(step => step.IncomingEdge?.Relation)
            .Should().Equal(candidate.Steps.Select(step =>
                step.IncomingEdge?.Relation));
        compressed.Steps.Sum(step => step.CollapsedNodeCount)
            .Should().BeGreaterThan(0);
        compressed.Steps.Select(step => step.Boundary)
            .Should().Contain(BoundaryKindDto.Grpc)
            .And.Contain(BoundaryKindDto.PInvoke);
        compressed.Steps.SelectMany(step => step.CollapsedSteps)
            .Should().OnlyContain(step =>
                step.Boundary != BoundaryKindDto.Interface
                && step.Boundary != BoundaryKindDto.Conditional
                && step.Boundary != BoundaryKindDto.Async
                && step.Boundary != BoundaryKindDto.Process
                && step.Boundary != BoundaryKindDto.Grpc
                && step.Boundary != BoundaryKindDto.PInvoke
                && step.Boundary != BoundaryKindDto.StateChange
                && step.Boundary != BoundaryKindDto.InputOutput
                && step.Boundary != BoundaryKindDto.Exception,
            "protected cross-domain boundaries must remain visible");
        expanded.Should().AllSatisfy(step =>
            step.Role.Should().NotBeNullOrWhiteSpace());
    }

    [Fact]
    public void ThreeStrategies_haveDeterministicExplainableWinners()
    {
        var shortest = Candidate(
            "short",
            [("calls", EvidenceConfidenceDto.Inferred,
                BoundaryKindDto.None)]);
        var confident = Candidate(
            "confidence",
            [
                ("calls", EvidenceConfidenceDto.Exact,
                    BoundaryKindDto.None),
                ("calls", EvidenceConfidenceDto.Exact,
                    BoundaryKindDto.None),
                ("calls", EvidenceConfidenceDto.Exact,
                    BoundaryKindDto.None),
            ]);
        var boundaries = Candidate(
            "boundaries",
            [
                ("grpc-calls", EvidenceConfidenceDto.Semantic,
                    BoundaryKindDto.Grpc),
                ("rpc-dispatches-to", EvidenceConfidenceDto.Semantic,
                    BoundaryKindDto.Grpc),
                ("pinvoke-maps-to", EvidenceConfidenceDto.Semantic,
                    BoundaryKindDto.PInvoke),
                ("throws", EvidenceConfidenceDto.Semantic,
                    BoundaryKindDto.Exception),
            ]);
        var all = new[]
        {
            RelationNormalizer.Normalize(confident),
            RelationNormalizer.Normalize(boundaries),
            RelationNormalizer.Normalize(shortest),
        };
        var ranker = new PathRanker();

        ranker.Rank(
                PathQuery.FromDto(Query(PathStrategyDto.Shortest)),
                all,
                Complete)
            .First().Id.Should().Be("short");
        ranker.Rank(
                PathQuery.FromDto(Query(
                    PathStrategyDto.HighestConfidence)),
                all,
                Complete)
            .First().Id.Should().Be("confidence");
        ranker.Rank(
                PathQuery.FromDto(Query(PathStrategyDto.KeyBoundaries)),
                all,
                Complete)
            .First().Id.Should().Be("boundaries");

        foreach (var strategy in Enum.GetValues<PathStrategyDto>())
        {
            var first = ranker.Rank(
                PathQuery.FromDto(Query(strategy)),
                all,
                Complete);
            var second = ranker.Rank(
                PathQuery.FromDto(Query(strategy)),
                all.Reverse().ToArray(),
                Complete);
            first.Select(path => path.Id).Should()
                .Equal(second.Select(path => path.Id));
            first.Should().AllSatisfy(path =>
            {
                path.Score.Factors.Should().NotBeEmpty();
                path.Score.Total.Should().BeApproximately(
                    path.Score.Factors.Sum(factor => factor.Value),
                    0.000001);
                path.Score.Factors.Should().OnlyContain(factor =>
                    !string.IsNullOrWhiteSpace(factor.Explanation));
            });
        }
    }

    [Fact]
    public async Task ConstraintsReturnStructuredBreakpointInsteadOfGuessing()
    {
        var candidate = Candidate(
            "candidate",
            [
                ("calls", EvidenceConfidenceDto.Exact,
                    BoundaryKindDto.None),
                ("calls", EvidenceConfidenceDto.Exact,
                    BoundaryKindDto.None),
            ],
            projects: ["App", "Forbidden", "Target"]);
        var query = Query(
            PathStrategyDto.Shortest,
            mustPass: ["Required.Service"],
            excluded: ["Forbidden"]);
        var service = Service(Result(query, [candidate], Complete));

        var result = await service.QueryAsync(query, default);

        var candidateResult = result.Paths.Should().ContainSingle().Which;
        candidateResult.Breakpoint.Should().NotBeNull();
        var breakpoint = candidateResult.Breakpoint!;
        breakpoint.Reason.Should().Be(
            PathBreakpointReasonDto.ExcludedModule);
        breakpoint.LastResolvedSymbol.Should().NotBeNull();
        breakpoint.CandidateNextSteps.Should().ContainSingle()
            .Which.Project.Should().Be("Forbidden");
        breakpoint.Suggestions.Should().ContainSingle()
            .Which.Action.Should().Be("remove-exclusion");
    }

    [Theory]
    [InlineData(false, true, PathBreakpointReasonDto.IndexIncomplete)]
    [InlineData(true, false, PathBreakpointReasonDto.Truncated)]
    public async Task IncompleteEmptyResult_isNeverAuthoritativeAbsence(
        bool truncated,
        bool partial,
        PathBreakpointReasonDto expected)
    {
        var query = Query(PathStrategyDto.Shortest);
        var completeness = Complete with
        {
            Status = truncated ? "truncated" : "partial",
            Truncated = truncated,
            Partial = partial,
            AbsenceAuthoritative = false,
            Failures = ["projection incomplete"],
        };
        var service = Service(Result(query, [], completeness));

        var result = await service.QueryAsync(query, default);

        var breakpoint = result.Paths.Single().Breakpoint!;
        breakpoint.Reason.Should().Be(expected);
        breakpoint.Message.Should().Contain(
            "absence is not authoritative");
        result.Completeness.AbsenceAuthoritative.Should().BeFalse();
    }

    [Fact]
    public async Task CompleteEmptyResult_hasExplicitEvidenceAbsenceBreakpoint()
    {
        var query = Query(PathStrategyDto.Shortest);
        var service = Service(Result(query, [], Complete));

        var result = await service.QueryAsync(query, default);

        result.Paths.Single().Breakpoint!.Reason.Should().Be(
            PathBreakpointReasonDto.NoEvidence);
        result.Paths.Single().Breakpoint!.Message.Should().Contain(
            "complete indexed universe");
    }

    [Fact]
    public async Task AmbiguityReturnsCandidatesAndSelectionSuggestion()
    {
        var query = Query(PathStrategyDto.Shortest);
        var first = Symbol(
            "csharp:M:App.One.Run",
            "App.One.Run",
            "App",
            "csharp",
            1);
        var second = Symbol(
            "csharp:M:App.Two.Run",
            "App.Two.Run",
            "App",
            "csharp",
            2);
        var source = Result(query, [], Complete) with
        {
            Ambiguity = new AmbiguityDto(
                "destination",
                "Run",
                [first, second]),
        };
        var service = Service(source);

        var result = await service.QueryAsync(query, default);

        var breakpoint = result.Paths.Single().Breakpoint!;
        breakpoint.Reason.Should().Be(
            PathBreakpointReasonDto.AmbiguousSymbol);
        breakpoint.CandidateNextSteps.Should().Equal(first, second);
        breakpoint.Suggestions.Should().ContainSingle()
            .Which.Action.Should().Be("select-candidate");
    }

    [Theory]
    [InlineData(BoundaryKindDto.Interface)]
    [InlineData(BoundaryKindDto.Conditional)]
    [InlineData(BoundaryKindDto.Async)]
    [InlineData(BoundaryKindDto.Event)]
    [InlineData(BoundaryKindDto.Process)]
    [InlineData(BoundaryKindDto.Grpc)]
    [InlineData(BoundaryKindDto.PInvoke)]
    [InlineData(BoundaryKindDto.Native)]
    [InlineData(BoundaryKindDto.StateChange)]
    [InlineData(BoundaryKindDto.InputOutput)]
    [InlineData(BoundaryKindDto.Exception)]
    public void CompressorNeverHidesProtectedBoundary(
        BoundaryKindDto boundary)
    {
        var candidate = RelationNormalizer.Normalize(Candidate(
            boundary.ToString(),
            [
                ("calls", EvidenceConfidenceDto.Exact,
                    BoundaryKindDto.None),
                ("custom-boundary", EvidenceConfidenceDto.Exact,
                    boundary),
                ("calls", EvidenceConfidenceDto.Exact,
                    BoundaryKindDto.None),
            ]));

        var compressed = new PathCompressor().Compress(candidate);

        compressed.Steps.Should().Contain(step =>
            step.Boundary == boundary);
        compressed.Steps.SelectMany(step => step.CollapsedSteps)
            .Should().NotContain(step => step.Boundary == boundary);
    }

    [Fact]
    public async Task ProgressEmitsFirstPathThenCandidatesAndCancellation()
    {
        var query = Query(PathStrategyDto.HighestConfidence);
        var service = Service(Result(
            query,
            [
                Candidate("one",
                [
                    ("calls", EvidenceConfidenceDto.Exact,
                        BoundaryKindDto.None),
                ]),
                Candidate("two",
                [
                    ("calls", EvidenceConfidenceDto.Semantic,
                        BoundaryKindDto.None),
                ]),
            ],
            Complete));
        using var cancellation = new CancellationTokenSource();
        await using var events = service.QueryProgressAsync(
                query,
                cancellation.Token)
            .GetAsyncEnumerator();
        var observed = new List<PathProgressEventDto>();
        while (await events.MoveNextAsync())
        {
            observed.Add(events.Current);
            if (events.Current.Kind == PathProgressKindDto.FirstPath)
            {
                cancellation.Cancel();
            }
        }

        observed.Select(item => item.Sequence)
            .Should().BeInAscendingOrder()
            .And.OnlyHaveUniqueItems();
        observed.Select(item => item.Kind).Should().ContainInOrder(
            PathProgressKindDto.Started,
            PathProgressKindDto.Searching,
            PathProgressKindDto.FirstPath,
            PathProgressKindDto.Cancelled);
        observed.Should().NotContain(item =>
            item.Kind == PathProgressKindDto.Completed);
    }

    private static ExecutionPathService Service(PathResultDto result) =>
        new(
            new FixedSource(result),
            new PathRanker(),
            new PathCompressor(),
            new BreakpointExplainer(new CompletenessEvaluator()));

    private static PathQueryDto Query(
        PathStrategyDto strategy,
        IReadOnlyList<string>? mustPass = null,
        IReadOnlyList<string>? excluded = null) =>
        new(
            "default",
            new SymbolSelectorDto("node:0", null),
            new SymbolSelectorDto("node:last", null),
            strategy,
            12,
            25,
            mustPass ?? [],
            excluded ?? []);

    private static PathResultDto Result(
        PathQueryDto query,
        IReadOnlyList<PathCandidateDto> candidates,
        CompletenessDto completeness) =>
        new("source-query", query, candidates, null, completeness);

    private static PathCandidateDto GoldenCandidate() =>
        Candidate(
            "golden",
            [
                ("binds-path", EvidenceConfidenceDto.Semantic,
                    BoundaryKindDto.None),
                ("command-executes", EvidenceConfidenceDto.Semantic,
                    BoundaryKindDto.None),
                ("calls", EvidenceConfidenceDto.Semantic,
                    BoundaryKindDto.None),
                ("grpc-calls", EvidenceConfidenceDto.Exact,
                    BoundaryKindDto.Grpc),
                ("rpc-dispatches-to", EvidenceConfidenceDto.Exact,
                    BoundaryKindDto.Grpc),
                ("calls", EvidenceConfidenceDto.Semantic,
                    BoundaryKindDto.None),
                ("pinvoke-maps-to", EvidenceConfidenceDto.Exact,
                    BoundaryKindDto.PInvoke),
                ("calls", EvidenceConfidenceDto.Exact,
                    BoundaryKindDto.None),
            ],
            languages:
            [
                "xaml", "csharp", "csharp", "csharp", "proto",
                "csharp", "csharp", "c", "cpp",
            ],
            names:
            [
                "RunButton", "RunCommand", "RunAsync", "App.Client",
                "Api.Calculate", "RequestHandler", "NativeMethods.Calculate",
                "medalgo_calculate", "Algorithm.Calculate",
            ]);

    private static PathCandidateDto Candidate(
        string id,
        IReadOnlyList<(
            string Relation,
            EvidenceConfidenceDto Confidence,
            BoundaryKindDto Boundary)> edges,
        IReadOnlyList<string>? projects = null,
        IReadOnlyList<string>? languages = null,
        IReadOnlyList<string>? names = null)
    {
        var steps = new List<PathStepDto>();
        var symbols = Enumerable.Range(0, edges.Count + 1)
            .Select(index => Symbol(
                $"{id}:{index}",
                names?.ElementAt(index) ?? $"{id}.Node{index}",
                projects?.ElementAt(index) ?? "App",
                languages?.ElementAt(index) ?? "csharp",
                index))
            .ToArray();
        steps.Add(Step(0, symbols[0], null));
        for (var index = 0; index < edges.Count; index++)
        {
            var value = edges[index];
            var evidence = new EvidenceDto(
                symbols[index].Definition,
                value.Confidence,
                Producer(value.Relation),
                null,
                new Dictionary<string, string>());
            var edge = new EdgeDto(
                symbols[index].CanonicalKey,
                symbols[index + 1].CanonicalKey,
                value.Relation,
                value.Confidence,
                value.Boundary,
                Manual: false,
                [evidence]);
            steps.Add(Step(index + 1, symbols[index + 1], edge));
        }
        return new PathCandidateDto(
            id,
            0,
            new PathScoreDto(0, []),
            steps,
            null);
    }

    private static PathStepDto Step(
        int index,
        SymbolDto symbol,
        EdgeDto? edge) =>
        new(
            index,
            symbol,
            edge,
            "code",
            index == 0
                ? PathNodeRoleDto.Entry
                : PathNodeRoleDto.Application,
            edge?.Boundary ?? BoundaryKindDto.None,
            0,
            PathCompressionReasonDto.None,
            [],
            edge?.Evidence ?? []);

    private static SymbolDto Symbol(
        string key,
        string name,
        string project,
        string language,
        int line) =>
        new(
            key,
            name.Split('.').Last(),
            name,
            "method",
            language,
            "default",
            project,
            null,
            new SourceRangeDto(
                $"{project}/{name}.cs",
                line + 1,
                1,
                line + 1,
                2));

    private static string Producer(string relation) =>
        relation switch
        {
            "grpc-calls" or "rpc-dispatches-to" =>
                "grpc-contract-linker",
            "pinvoke-maps-to" => "native-interop",
            "binds-path" => "xaml-indexer",
            _ => "roslyn-indexer",
        };

    private static readonly CompletenessDto Complete = new(
        "complete",
        Partial: false,
        Truncated: false,
        AbsenceAuthoritative: true,
        RetainedLastGood: false,
        [
            new ProjectionStatusDto(
                "scope",
                "ok",
                Applicable: true,
                Authoritative: true,
                RetainedLastGood: false,
                FailureCount: 0),
        ],
        []);

    private sealed class FixedSource(
        PathResultDto result) : IExecutionPathCandidateSource
    {
        public Task<PathResultDto> QueryCandidatesAsync(
            PathQueryDto query,
            CancellationToken cancellationToken) =>
            Task.FromResult(result with { Query = query });
    }
}
