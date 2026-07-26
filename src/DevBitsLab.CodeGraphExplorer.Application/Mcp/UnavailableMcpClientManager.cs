namespace DevBitsLab.CodeGraphExplorer.Application.Mcp;

public sealed class UnavailableMcpClientManager(
    string reason) : IMcpClientManager
{
    public McpManagerSnapshot Snapshot => new(
        McpManagerState.Faulted,
        null,
        null,
        0,
        [],
        [],
        reason);

    public Task StartAsync(CancellationToken cancellationToken = default) =>
        Task.FromException(new McpCallException(
            McpFailureKind.Unavailable,
            reason));

    public Task<McpRawToolResult> CallToolAsync(
        string toolName,
        IReadOnlyDictionary<string, object?> arguments,
        CancellationToken cancellationToken = default) =>
        Task.FromException<McpRawToolResult>(new McpCallException(
            McpFailureKind.Unavailable,
            reason));

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
