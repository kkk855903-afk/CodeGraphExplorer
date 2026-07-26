using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using DevBitsLab.CodeGraphExplorer.Application.Services;
using DevBitsLab.CodeGraphExplorer.Contracts;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace DevBitsLab.CodeGraphExplorer.Api.Tests;

public sealed class PathSessionApiTests : IDisposable
{
    private readonly string _root = Path.Join(
        Path.GetTempPath(),
        $"path-session-api-{Guid.NewGuid():N}");

    [Fact]
    public async Task SessionStreamsOrderedEventsAndReplaysAfterLastEvent()
    {
        await using var factory = Factory(new CompletedPathService());
        using var client = factory.CreateClient();

        var session = await StartAsync(client);
        var stream = await client.GetStringAsync(session.EventsUrl);

        stream.Should().Contain("id: 1\r\nevent: started");
        stream.Should().Contain("id: 2\r\nevent: firstpath");
        stream.Should().Contain("id: 3\r\nevent: completed");

        using var replayRequest = new HttpRequestMessage(
            HttpMethod.Get,
            session.EventsUrl);
        replayRequest.Headers.Add("Last-Event-ID", "2");
        var replay = await client.SendAsync(replayRequest);
        var replayText = await replay.Content.ReadAsStringAsync();

        replay.StatusCode.Should().Be(HttpStatusCode.OK);
        replayText.Should().NotContain("id: 1");
        replayText.Should().NotContain("id: 2");
        replayText.Should().Contain("id: 3\r\nevent: completed");
    }

    [Fact]
    public async Task CancelTerminatesTheSessionAndUnknownSessionIsTyped404()
    {
        await using var factory = Factory(new BlockingPathService());
        using var client = factory.CreateClient();
        var session = await StartAsync(client);

        var cancel = await client.DeleteAsync(
            $"/api/v1/paths/{session.QueryId}");
        var stream = await client.GetStringAsync(session.EventsUrl);
        var missing = await client.GetAsync(
            "/api/v1/paths/missing/events");

        cancel.StatusCode.Should().Be(HttpStatusCode.Accepted);
        stream.Should().Contain("event: cancelled");
        missing.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var problem = await missing.Content.ReadFromJsonAsync(
            ContractJsonContext.Default.ProblemDetailsDto);
        problem!.Code.Should().Be("path.session_not_found");
    }

    [Fact]
    public async Task HostStopIsIdempotent()
    {
        await using var factory = Factory(new CompletedPathService());
        using var client = factory.CreateClient();
        _ = await StartAsync(client);
        var sessionStore = factory.Services
            .GetServices<IHostedService>()
            .Single(service =>
                service.GetType().Name == "PathQuerySessionStore");

        await Task.WhenAll(
            sessionStore.StopAsync(default),
            sessionStore.StopAsync(default));
    }

    private WebApplicationFactory<Program> Factory(
        IExecutionPathService service) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            Directory.CreateDirectory(_root);
            builder.UseSetting(
                "Desktop:Data:DatabasePath",
                Path.Join(_root, "app.db"));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IExecutionPathService>();
                services.AddSingleton(service);
            });
        });

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static async Task<PathSessionDto> StartAsync(HttpClient client)
    {
        var query = new PathQueryDto(
            "default",
            new SymbolSelectorDto("csharp:M:App.Start", null),
            new SymbolSelectorDto("csharp:M:App.End", null),
            PathStrategyDto.Shortest,
            8,
            5,
            [],
            []);
        var response = await client.PostAsJsonAsync(
            "/api/v1/path-sessions",
            query,
            ContractJsonContext.Default.PathQueryDto);

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        return (await response.Content.ReadFromJsonAsync(
            ContractJsonContext.Default.PathSessionDto))!;
    }

    private sealed class CompletedPathService : IExecutionPathService
    {
        public Task<PathResultDto> QueryAsync(
            PathQueryDto query,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public async IAsyncEnumerable<PathProgressEventDto> QueryProgressAsync(
            PathQueryDto query,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            yield return Event(1, PathProgressKindDto.Started);
            await Task.Yield();
            yield return Event(2, PathProgressKindDto.FirstPath);
            yield return Event(3, PathProgressKindDto.Completed);
        }
    }

    private sealed class BlockingPathService : IExecutionPathService
    {
        public Task<PathResultDto> QueryAsync(
            PathQueryDto query,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public async IAsyncEnumerable<PathProgressEventDto> QueryProgressAsync(
            PathQueryDto query,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            yield return Event(1, PathProgressKindDto.Started);
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
    }

    private static PathProgressEventDto Event(
        long sequence,
        PathProgressKindDto kind) =>
        new(
            sequence,
            "fake",
            kind,
            DateTimeOffset.UtcNow,
            kind.ToString(),
            0,
            0,
            null,
            null);
}
