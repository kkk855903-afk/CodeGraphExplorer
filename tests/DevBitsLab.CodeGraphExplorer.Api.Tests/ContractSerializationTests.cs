using System.Text.Json;
using DevBitsLab.CodeGraphExplorer.Contracts;
using FluentAssertions;

namespace DevBitsLab.CodeGraphExplorer.Api.Tests;

public sealed class ContractSerializationTests
{
    [Fact]
    public void PathResult_preservesIdentityEvidenceAndCompleteness()
    {
        var range = new SourceRangeDto("src/Example.cs", 10, 3, 10, 24);
        var symbol = new SymbolDto(
            "csharp:M:Example.Run",
            "Run",
            "Example.Run",
            "method",
            "csharp",
            "default",
            "Example",
            "void Run()",
            range);
        var evidence = new EvidenceDto(
            range,
            EvidenceConfidenceDto.Semantic,
            "roslyn",
            "enabled",
            new Dictionary<string, string> { ["occurrence"] = "call" });
        var completeness = new CompletenessDto(
            "partial",
            Partial: true,
            Truncated: true,
            AbsenceAuthoritative: false,
            RetainedLastGood: true,
            [new ProjectionStatusDto(
                "grpc",
                "failed",
                Applicable: true,
                Authoritative: false,
                RetainedLastGood: true,
                FailureCount: 1)],
            ["grpc refresh failed"]);
        var query = new PathQueryDto(
            "default",
            new SymbolSelectorDto(symbol.CanonicalKey, null),
            null,
            PathStrategyDto.HighestConfidence,
            8,
            10,
            [],
            []);
        var result = new PathResultDto(
            "query-1",
            query,
            [],
            new AmbiguityDto("to", "Run", [symbol]),
            completeness);

        var json = JsonSerializer.Serialize(
            result,
            ContractJsonContext.Default.PathResultDto);

        json.Should().Contain("\"canonicalKey\":\"csharp:M:Example.Run\"");
        json.Should().Contain("\"absenceAuthoritative\":false");
        json.Should().Contain("\"retainedLastGood\":true");
        json.Should().Contain("\"strategy\":\"HighestConfidence\"");

        JsonSerializer.Deserialize(
                json,
                ContractJsonContext.Default.PathResultDto)
            .Should()
            .BeEquivalentTo(result);
    }

    [Fact]
    public void ProblemDetails_usesStableCamelCaseNames()
    {
        var problem = new ProblemDetailsDto(
            "about:blank",
            "Invalid query",
            400,
            "Select one candidate.",
            "/api/v1/paths",
            "path.ambiguous",
            "trace-1",
            new Dictionary<string, string[]>
            {
                ["from"] = ["Multiple symbols matched."],
            },
            null);

        var json = JsonSerializer.Serialize(
            problem,
            ContractJsonContext.Default.ProblemDetailsDto);
        using var document = JsonDocument.Parse(json);

        document.RootElement.GetProperty("traceId").GetString()
            .Should().Be("trace-1");
        document.RootElement.GetProperty("errors")
            .GetProperty("from")[0].GetString()
            .Should().Be("Multiple symbols matched.");
    }
}
