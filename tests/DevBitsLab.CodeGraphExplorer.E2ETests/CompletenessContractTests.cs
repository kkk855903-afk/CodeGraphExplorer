using DevBitsLab.CodeGraphExplorer.Contracts;
using FluentAssertions;

namespace DevBitsLab.CodeGraphExplorer.E2ETests;

public sealed class CompletenessContractTests
{
    [Fact]
    public void EmptyPath_isNotAuthoritativeWhenAnyProjectionIsPartial()
    {
        var completeness = new CompletenessDto(
            "partial",
            Partial: true,
            Truncated: false,
            AbsenceAuthoritative: false,
            RetainedLastGood: false,
            [new ProjectionStatusDto(
                "native",
                "partial",
                Applicable: true,
                Authoritative: false,
                RetainedLastGood: false,
                FailureCount: 1)],
            ["native projection incomplete"]);

        completeness.AbsenceAuthoritative.Should().BeFalse();
        completeness.Partial.Should().BeTrue();
    }
}
