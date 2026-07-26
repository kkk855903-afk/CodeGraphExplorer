using System.Text.Json;

namespace DevBitsLab.CodeGraphExplorer.Application.Mcp;

public sealed record McpLaunchOptions(
    string Command,
    IReadOnlyList<string> Arguments,
    string Name,
    TimeSpan HandshakeTimeout,
    TimeSpan CallTimeout,
    TimeSpan ShutdownTimeout,
    int MaxRestarts,
    IReadOnlyDictionary<string, string?>? EnvironmentVariables = null)
{
    public void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(Command);
        ArgumentException.ThrowIfNullOrWhiteSpace(Name);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(
            HandshakeTimeout,
            TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(
            CallTimeout,
            TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(
            ShutdownTimeout,
            TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfNegative(MaxRestarts);
    }
}

public sealed record McpToolDescriptor(
    string Name,
    JsonElement? OutputSchema);

public sealed record McpRawToolResult(
    bool IsError,
    JsonElement? StructuredContent);

public interface IMcpTransportSession : IAsyncDisposable
{
    string? ServerName { get; }

    string? ServerVersion { get; }

    Task<Exception?> Completion { get; }

    Task<IReadOnlyList<McpToolDescriptor>> ListToolsAsync(
        CancellationToken cancellationToken);

    Task<McpRawToolResult> CallToolAsync(
        string toolName,
        IReadOnlyDictionary<string, object?> arguments,
        CancellationToken cancellationToken);
}

public interface IMcpTransportFactory
{
    Task<IMcpTransportSession> ConnectAsync(
        McpLaunchOptions options,
        Action<string> standardErrorLine,
        CancellationToken cancellationToken);
}

public enum McpManagerState
{
    Stopped,
    Starting,
    Ready,
    Restarting,
    Faulted,
    Stopping,
}

public enum McpFailureKind
{
    InvalidInput,
    Ambiguous,
    ScopePartial,
    Timeout,
    Truncated,
    ProcessCrash,
    Protocol,
    ToolError,
    Cancelled,
    Unavailable,
}

public sealed record McpManagerSnapshot(
    McpManagerState State,
    string? ServerName,
    string? ServerVersion,
    int RestartCount,
    IReadOnlyList<string> Tools,
    IReadOnlyList<string> StandardError,
    string? LastFailure);

public sealed class McpCallException : Exception
{
    public McpCallException(
        McpFailureKind kind,
        string message,
        Exception? innerException = null,
        JsonElement? structuredError = null)
        : base(message, innerException)
    {
        Kind = kind;
        StructuredError = structuredError?.Clone();
    }

    public McpFailureKind Kind { get; }

    public JsonElement? StructuredError { get; }
}

public interface IMcpClientManager : IAsyncDisposable
{
    McpManagerSnapshot Snapshot { get; }

    Task StartAsync(CancellationToken cancellationToken = default);

    Task<McpRawToolResult> CallToolAsync(
        string toolName,
        IReadOnlyDictionary<string, object?> arguments,
        CancellationToken cancellationToken = default);
}
