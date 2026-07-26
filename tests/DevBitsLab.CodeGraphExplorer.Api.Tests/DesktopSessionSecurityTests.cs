using System.Net;
using System.Net.Http.Headers;
using DevBitsLab.CodeGraphExplorer.Api;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace DevBitsLab.CodeGraphExplorer.Api.Tests;

public sealed class DesktopSessionSecurityTests : IAsyncLifetime
{
    private const string Token = "test-session-token";
    private const string Origin = "https://desktop.local";
    private readonly string _staticRoot = Path.Join(
        Path.GetTempPath(),
        $"desktop-static-{Guid.NewGuid():N}");
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_staticRoot);
        File.WriteAllText(
            Path.Join(_staticRoot, "index.html"),
            "<!doctype html><title>Desktop static sentinel</title>");
        _factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseSetting("Desktop:Session:Token", Token);
                builder.UseSetting("Desktop:Web:StaticRoot", _staticRoot);
            });
        _client = _factory.CreateClient();
        _factory.Services.GetRequiredService<DesktopSessionSecurityState>()
            .Configure("localhost", Origin);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        Directory.Delete(_staticRoot, recursive: true);
    }

    [Fact]
    public async Task MissingToken_isRejected()
    {
        using var request = Request("/api/v1/meta", token: null);

        var response = await _client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task WrongOriginAndHost_areRejected()
    {
        using var wrongOrigin = Request("/api/v1/meta", Token);
        wrongOrigin.Headers.Remove("Origin");
        wrongOrigin.Headers.Add("Origin", "https://attacker.local");
        (await _client.SendAsync(wrongOrigin)).StatusCode.Should()
            .Be(HttpStatusCode.Forbidden);

        using var wrongHost = Request("/api/v1/meta", Token);
        wrongHost.Headers.Host = "localhost:9999";
        (await _client.SendAsync(wrongHost)).StatusCode.Should()
            .Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task ValidSessionCanReadApiAndStaticShell()
    {
        using var request = Request("/api/v1/meta", Token);
        var api = await _client.SendAsync(request);
        var shell = await _client.GetStringAsync("/");

        api.StatusCode.Should().Be(HttpStatusCode.OK);
        shell.Should().Contain("Desktop static sentinel");
    }

    [Fact]
    public async Task ApprovedDevOriginPreflight_isBounded()
    {
        using var request = Request("/api/v1/paths", token: null);
        request.Method = HttpMethod.Options;
        request.Headers.Add(
            "Access-Control-Request-Headers",
            "x-sourcegraph-session,content-type");

        var response = await _client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        response.Headers.GetValues("Access-Control-Allow-Origin")
            .Should().ContainSingle().Which.Should().Be(Origin);
    }

    private static HttpRequestMessage Request(
        string path,
        string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("Origin", Origin);
        request.Headers.Host = "localhost";
        if (token is not null)
        {
            request.Headers.Add("X-SourceGraph-Session", token);
        }
        request.Headers.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/json"));
        return request;
    }
}
