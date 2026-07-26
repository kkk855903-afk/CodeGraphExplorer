using DevBitsLab.CodeGraphExplorer.Contracts;

namespace DevBitsLab.CodeGraphExplorer.Application.Paths;

public sealed class CompletenessEvaluator
{
    public bool CanAssertNoPath(CompletenessDto completeness) =>
        completeness.AbsenceAuthoritative
        && !completeness.Partial
        && !completeness.Truncated
        && !completeness.RetainedLastGood
        && completeness.Projections
            .Where(projection => projection.Applicable)
            .All(projection =>
                projection.Authoritative
                && !projection.RetainedLastGood
                && projection.FailureCount == 0);

    public PathBreakpointReasonDto IncompleteReason(
        CompletenessDto completeness) =>
        completeness.Truncated
            ? PathBreakpointReasonDto.Truncated
            : PathBreakpointReasonDto.IndexIncomplete;
}
