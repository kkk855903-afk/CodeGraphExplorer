using System.Text.Json;
using DevBitsLab.CodeGraphExplorer.Application.Mcp;
using FluentAssertions;

namespace DevBitsLab.CodeGraphExplorer.Application.Tests.Mcp;

public sealed class McpClientManagerTests
{
    private static readonly McpLaunchOptions Options = new(
        "fake",
        [],
        "test",
        TimeSpan.FromSeconds(1),
        TimeSpan.FromMilliseconds(100),
        TimeSpan.FromSeconds(1),
        MaxRestarts: 1);

    [Fact]
    public async Task Start_performsHandshakeAndToolsListOnce()
    {
        var session = FakeSession.Success("""{"scopes":[]}""");
        var factory = new FakeFactory(session);
        await using var manager = new McpClientManager(factory, Options);

        await manager.StartAsync();
        await manager.StartAsync();

        manager.Snapshot.State.Should().Be(McpManagerState.Ready);
        manager.Snapshot.Tools.Should().Equal("list_scopes");
        manager.Snapshot.ServerName.Should().Be("sourcegraph-mcp");
        factory.ConnectCount.Should().Be(1);
        session.ListToolsCount.Should().Be(1);
    }

    [Fact]
    public async Task Call_returnsStructuredContentWithoutInspectingText()
    {
        var session = FakeSession.Success(
            """{"scopes":[],"future_field":{"value":1}}""");
        await using var manager = new McpClientManager(
            new FakeFactory(session),
            Options);

        var result = await manager.CallToolAsync(
            "list_scopes",
            new Dictionary<string, object?>());

        result.StructuredContent!.Value
            .GetProperty("future_field")
            .GetProperty("value")
            .GetInt32()
            .Should().Be(1);
    }

    [Fact]
    public async Task ProcessFailure_restartsOnceAndRetriesTheCall()
    {
        var failed = new FakeSession
        {
            Call = (_, _) => throw new IOException("broken pipe"),
        };
        var recovered = FakeSession.Success("""{"scopes":[]}""");
        var factory = new FakeFactory(failed, recovered);
        await using var manager = new McpClientManager(factory, Options);

        var result = await manager.CallToolAsync(
            "list_scopes",
            new Dictionary<string, object?>());

        result.IsError.Should().BeFalse();
        factory.ConnectCount.Should().Be(2);
        failed.DisposeCount.Should().Be(1);
        manager.Snapshot.RestartCount.Should().Be(1);
    }

    [Fact]
    public async Task RestartBudget_preventsAnInfiniteLoop()
    {
        var first = new FakeSession
        {
            Call = (_, _) => throw new IOException("first crash"),
        };
        var second = new FakeSession
        {
            Call = (_, _) => throw new IOException("second crash"),
        };
        await using var manager = new McpClientManager(
            new FakeFactory(first, second),
            Options);

        var action = () => manager.CallToolAsync(
            "list_scopes",
            new Dictionary<string, object?>());

        var exception = await action.Should()
            .ThrowAsync<McpCallException>();
        exception.Which.Kind.Should().Be(McpFailureKind.ProcessCrash);
        manager.Snapshot.RestartCount.Should().Be(1);
        manager.Snapshot.State.Should().Be(McpManagerState.Faulted);
    }

    [Fact]
    public async Task CallerCancellation_isClassifiedAndPropagatedToTransport()
    {
        var observedCancellation = false;
        var started = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var session = new FakeSession
        {
            Call = async (_, token) =>
            {
                started.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                    throw new InvalidOperationException("unreachable");
                }
                catch (OperationCanceledException)
                {
                    observedCancellation = true;
                    throw;
                }
            },
        };
        await using var manager = new McpClientManager(
            new FakeFactory(session),
            Options);
        using var cancellation = new CancellationTokenSource();

        var call = manager.CallToolAsync(
            "list_scopes",
            new Dictionary<string, object?>(),
            cancellation.Token);
        await started.Task;
        cancellation.Cancel();
        Func<Task> action = async () => await call;

        var exception = await action.Should()
            .ThrowAsync<McpCallException>();
        exception.Which.Kind.Should().Be(McpFailureKind.Cancelled);
        observedCancellation.Should().BeTrue();
    }

    [Fact]
    public async Task ManagerTimeout_isDistinctFromCallerCancellation()
    {
        var session = new FakeSession
        {
            Call = async (_, token) =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                throw new InvalidOperationException("unreachable");
            },
        };
        await using var manager = new McpClientManager(
            new FakeFactory(session),
            Options);

        var action = () => manager.CallToolAsync(
            "list_scopes",
            new Dictionary<string, object?>());

        var exception = await action.Should()
            .ThrowAsync<McpCallException>();
        exception.Which.Kind.Should().Be(McpFailureKind.Timeout);
    }

    [Fact]
    public async Task ToolError_preservesStructuredDiagnostic()
    {
        var session = FakeSession.Error(
            """{"error":"bad_argument","message":"invalid scope"}""");
        await using var manager = new McpClientManager(
            new FakeFactory(session),
            Options);

        var action = () => manager.CallToolAsync(
            "list_scopes",
            new Dictionary<string, object?>());

        var exception = await action.Should()
            .ThrowAsync<McpCallException>();
        exception.Which.Kind.Should().Be(McpFailureKind.ToolError);
        exception.Which.StructuredError!.Value
            .GetProperty("error").GetString()
            .Should().Be("bad_argument");
    }

    [Fact]
    public async Task Dispose_closesTheOwnedSession()
    {
        var session = FakeSession.Success("""{"scopes":[]}""");
        var manager = new McpClientManager(
            new FakeFactory(session),
            Options);
        await manager.StartAsync();

        await manager.DisposeAsync();
        await manager.DisposeAsync();

        session.DisposeCount.Should().Be(1);
        manager.Snapshot.State.Should().Be(McpManagerState.Stopped);
    }

    private sealed class FakeFactory(
        params FakeSession[] sessions) : IMcpTransportFactory
    {
        private readonly Queue<FakeSession> _sessions = new(sessions);

        public int ConnectCount { get; private set; }

        public Task<IMcpTransportSession> ConnectAsync(
            McpLaunchOptions options,
            Action<string> standardErrorLine,
            CancellationToken cancellationToken)
        {
            ConnectCount++;
            return Task.FromResult<IMcpTransportSession>(
                _sessions.Dequeue());
        }
    }

    private sealed class FakeSession : IMcpTransportSession
    {
        private readonly TaskCompletionSource<Exception?> _completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Func<string, CancellationToken, Task<McpRawToolResult>> Call
            { get; init; } = (_, _) => Task.FromResult(
                new McpRawToolResult(
                    false,
                    JsonSerializer.SerializeToElement(new { ok = true })));

        public string? ServerName => "sourcegraph-mcp";

        public string? ServerVersion => "0.9.0";

        public Task<Exception?> Completion => _completion.Task;

        public int ListToolsCount { get; private set; }

        public int DisposeCount { get; private set; }

        public static FakeSession Success(string json) => new()
        {
            Call = (_, _) => Task.FromResult(
                new McpRawToolResult(
                    false,
                    JsonDocument.Parse(json).RootElement.Clone())),
        };

        public static FakeSession Error(string json) => new()
        {
            Call = (_, _) => Task.FromResult(
                new McpRawToolResult(
                    true,
                    JsonDocument.Parse(json).RootElement.Clone())),
        };

        public Task<IReadOnlyList<McpToolDescriptor>> ListToolsAsync(
            CancellationToken cancellationToken)
        {
            ListToolsCount++;
            return Task.FromResult<IReadOnlyList<McpToolDescriptor>>(
                [new("list_scopes", null)]);
        }

        public Task<McpRawToolResult> CallToolAsync(
            string toolName,
            IReadOnlyDictionary<string, object?> arguments,
            CancellationToken cancellationToken) =>
            Call(toolName, cancellationToken);

        public ValueTask DisposeAsync()
        {
            DisposeCount++;
            _completion.TrySetResult(null);
            return ValueTask.CompletedTask;
        }
    }
}
