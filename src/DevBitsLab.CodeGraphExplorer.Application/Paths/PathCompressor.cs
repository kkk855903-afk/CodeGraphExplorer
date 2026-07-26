using DevBitsLab.CodeGraphExplorer.Contracts;

namespace DevBitsLab.CodeGraphExplorer.Application.Paths;

public sealed class PathCompressor
{
    private static readonly HashSet<BoundaryKindDto> ProtectedBoundaries =
    [
        BoundaryKindDto.Interface,
        BoundaryKindDto.Conditional,
        BoundaryKindDto.Async,
        BoundaryKindDto.Event,
        BoundaryKindDto.Process,
        BoundaryKindDto.Grpc,
        BoundaryKindDto.PInvoke,
        BoundaryKindDto.Native,
        BoundaryKindDto.StateChange,
        BoundaryKindDto.InputOutput,
        BoundaryKindDto.Exception,
    ];

    public PathCandidateDto Compress(PathCandidateDto candidate)
    {
        if (candidate.Steps.Count < 4)
        {
            return candidate;
        }

        var visible = new List<PathStepDto> { candidate.Steps[0] };
        var collapsed = new List<PathStepDto>();
        for (var index = 1; index < candidate.Steps.Count; index++)
        {
            var step = candidate.Steps[index];
            var last = index == candidate.Steps.Count - 1;
            if (!last && CanCollapse(step))
            {
                collapsed.Add(step);
                continue;
            }

            visible.Add(AttachCollapsed(step, collapsed));
            collapsed.Clear();
        }
        return candidate with { Steps = visible };
    }

    public IReadOnlyList<PathStepDto> Expand(PathCandidateDto candidate)
    {
        var expanded = new List<PathStepDto>();
        foreach (var step in candidate.Steps)
        {
            expanded.AddRange(step.CollapsedSteps.Select(item =>
                new PathStepDto(
                    item.OriginalIndex,
                    item.Symbol,
                    item.IncomingEdge,
                    item.RoleLabel,
                    item.Role,
                    item.Boundary,
                    0,
                    PathCompressionReasonDto.None,
                    [],
                    item.Evidence)));
            expanded.Add(step with
            {
                CollapsedNodeCount = 0,
                CompressionReason = PathCompressionReasonDto.None,
                CollapsedSteps = [],
            });
        }
        return expanded.OrderBy(step => step.Index).ToArray();
    }

    private static bool CanCollapse(PathStepDto step) =>
        step.IncomingEdge is not null
        && !ProtectedBoundaries.Contains(step.Boundary)
        && step.RoleKind == PathNodeRoleDto.Application
        && step.IncomingEdge.Evidence.All(evidence =>
            string.IsNullOrWhiteSpace(evidence.Condition));

    private static PathStepDto AttachCollapsed(
        PathStepDto step,
        IReadOnlyList<PathStepDto> collapsed)
    {
        if (collapsed.Count == 0)
        {
            return step;
        }
        return step with
        {
            CollapsedNodeCount = collapsed.Count,
            CompressionReason = collapsed.All(item =>
                item.Symbol.FullyQualifiedName.Contains(
                    "Generated",
                    StringComparison.OrdinalIgnoreCase)
                || item.Symbol.Definition.FilePath.Contains(
                    "Generated",
                    StringComparison.OrdinalIgnoreCase))
                ? PathCompressionReasonDto.GeneratedGlue
                : PathCompressionReasonDto.LinearImplementationDetail,
            CollapsedSteps = collapsed.Select(item =>
                new CollapsedPathStepDto(
                    item.Index,
                    item.Symbol,
                    item.IncomingEdge!,
                    item.RoleKind,
                    item.Role,
                    item.Boundary,
                    item.Evidence)).ToArray(),
        };
    }
}
