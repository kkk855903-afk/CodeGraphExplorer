using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DevBitsLab.CodeGraphExplorer.Contracts;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;

namespace DevBitsLab.CodeGraphExplorer.Api.Tests;

public sealed class ApiContractTests :
    IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;

    public ApiContractTests(WebApplicationFactory<Program> factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task Metadata_usesTheVersionedContract()
    {
        var response = await _client.GetAsync("/api/v1/meta");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var metadata = await response.Content.ReadFromJsonAsync(
            ContractJsonContext.Default.AppInfoDto);
        metadata.Should().NotBeNull();
        metadata!.ApiVersion.Should().Be(ApiVersions.V1);
        metadata.Runtime.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task OpenApi_exposesV1DtosAndOperations()
    {
        var json = await _client.GetStringAsync("/openapi/v1.json");
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        root.GetProperty("paths")
            .TryGetProperty("/api/v1/paths", out _)
            .Should().BeTrue();
        var schemas = root.GetProperty("components").GetProperty("schemas");
        schemas.TryGetProperty(nameof(PathQueryDto), out _).Should().BeTrue();
        schemas.TryGetProperty(nameof(PathResultDto), out _).Should().BeTrue();
        schemas.TryGetProperty(nameof(ProblemDetailsDto), out _).Should().BeTrue();
    }

    [Fact]
    public async Task UnconfiguredMcp_returnsTypedUnavailableProblem()
    {
        var response = await _client.GetAsync("/api/v1/scopes");

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        response.Content.Headers.ContentType!.MediaType
            .Should().Be("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync(
            ContractJsonContext.Default.ProblemDetailsDto);
        problem!.Code.Should().Be("mcp.unavailable");
    }
}
