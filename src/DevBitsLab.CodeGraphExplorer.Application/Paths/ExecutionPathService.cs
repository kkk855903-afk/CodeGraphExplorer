using System.Runtime.CompilerServices;
using System.Diagnostics;
using DevBitsLab.CodeGraphExplorer.Application.Diagnostics;
using DevBitsLab.CodeGraphExplorer.Application.Mcp;
using DevBitsLab.CodeGraphExplorer.Application.Services;
using DevBitsLab.CodeGraphExplorer.Contracts;

namespace DevBitsLab.CodeGraphExplorer.Application.Paths;

public sealed class ExecutionPathService(
    IExecutionPathCandidateSource source,
    PathRanker ranker,
    PathCompressor compressor,
    BreakpointExplainer breakpointExplainer) : IExecutionPathService
{
    public async Task<PathResultDto> QueryAsync(
        PathQueryDto query,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var domainQuery = PathQuery.FromDto(query);
        var sourceResult = await source.QueryCandidatesAsync(
            query,
            cancellationToken).ConfigureAwait(false);
        var normalized = sourceResult.Paths
            .Select(RelationNormalizer.Normalize)
            .ToArray();
        var constraints = PathConstraintFilter.Apply(
            domainQuery,
            normalized);
        if (constraints.Accepted.Count == 0)
        {
            var breakpointResult = sourceResult with
            {
                Paths =
                [
                    breakpointExplainer.ExplainNoPath(
                        sourceResult with { Paths = normalized },
                        constraints),
                ],
            };
            DesktopTelemetry.RecordPath(
                stopwatch.Elapsed.TotalMilliseconds,
                breakpointResult);
            return breakpointResult;
        }

        var ranked = ranker.Rank(
            domainQuery,
            constraints.Accepted,
            sourceResult.Completeness);
        var result = sourceResult with
        {
            Paths = ranked.Select(compressor.Compress).ToArray(),
        };
        DesktopTelemetry.RecordPath(
            stopwatch.Elapsed.TotalMilliseconds,
            result);
        return result;
    }

    public async IAsyncEnumerable<PathProgressEventDto> QueryProgressAsync(
        PathQueryDto query,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var queryId = Guid.NewGuid().ToString("N");
        long sequence = 0;
        yield return Event(
            ++sequence,
            queryId,
            PathProgressKindDto.Started,
            "Path query accepted.");
        yield return Event(
            ++sequence,
            queryId,
            PathProgressKindDto.Searching,
            "Requesting evidence-backed candidates from MCP.");

        PathResultDto? result = null;
        PathProgressEventDto? terminalFailure = null;
        try
        {
            result = (await QueryAsync(query, cancellationToken)
                .ConfigureAwait(false)) with
            {
                QueryId = queryId,
            };
        }
        catch (McpCallException ex)
            when (ex.Kind == McpFailureKind.Cancelled
                || cancellationToken.IsCancellationRequested)
        {
            terminalFailure = Event(
                ++sequence,
                queryId,
                PathProgressKindDto.Cancelled,
                "Path query cancelled.");
        }
        catch (Exception ex)
        {
            terminalFailure = Event(
                ++sequence,
                queryId,
                PathProgressKindDto.Failed,
                $"Path query failed: {ex.GetType().Name}.");
        }
        if (terminalFailure is not null)
        {
            yield return terminalFailure;
            yield break;
        }

        for (var index = 0; index < result!.Paths.Count; index++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                yield return Event(
                    ++sequence,
                    queryId,
                    PathProgressKindDto.Cancelled,
                    "Path query cancelled.",
                    result.Completeness);
                yield break;
            }

            var candidate = result.Paths[index];
            yield return Event(
                ++sequence,
                queryId,
                index == 0 && candidate.Steps.Count > 0
                    ? PathProgressKindDto.FirstPath
                    : PathProgressKindDto.Candidate,
                candidate.Breakpoint is null
                    ? $"Candidate {index + 1} ranked."
                    : "Path search stopped at an explained breakpoint.",
                result.Completeness,
                candidate);
            await Task.Yield();
        }

        if (result.Completeness.Truncated)
        {
            yield return Event(
                ++sequence,
                queryId,
                PathProgressKindDto.LimitReached,
                "MCP reported a bounded/truncated search.",
                result.Completeness);
        }
        yield return Event(
            ++sequence,
            queryId,
            PathProgressKindDto.Completed,
            "Path query completed.",
            result.Completeness);
    }

    private static PathProgressEventDto Event(
        long sequence,
        string queryId,
        PathProgressKindDto kind,
        string message,
        CompletenessDto? completeness = null,
        PathCandidateDto? candidate = null) =>
        new(
            sequence,
            queryId,
            kind,
            DateTimeOffset.UtcNow,
            message,
            ExpandedNodes: 0,
            DepthReached: candidate?.Steps.Count ?? 0,
            candidate,
            completeness);
}
