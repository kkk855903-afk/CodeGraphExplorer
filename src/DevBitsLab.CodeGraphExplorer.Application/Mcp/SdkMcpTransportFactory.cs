using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Client;

namespace DevBitsLab.CodeGraphExplorer.Application.Mcp;

public sealed class SdkMcpTransportFactory(
    ILoggerFactory? loggerFactory = null) : IMcpTransportFactory
{
    private readonly ILoggerFactory _loggerFactory =
        loggerFactory ?? NullLoggerFactory.Instance;

    public async Task<IMcpTransportSession> ConnectAsync(
        McpLaunchOptions options,
        Action<string> standardErrorLine,
        CancellationToken cancellationToken)
    {
        var transportOptions = new StdioClientTransportOptions
        {
            Command = options.Command,
            Arguments = [.. options.Arguments],
            Name = options.Name,
            ShutdownTimeout = options.ShutdownTimeout,
            StandardErrorLines = standardErrorLine,
        };
        if (options.EnvironmentVariables is not null)
        {
            transportOptions.EnvironmentVariables =
                options.EnvironmentVariables.ToDictionary();
        }

        var transport = new StdioClientTransport(
            transportOptions,
            _loggerFactory);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken);
        timeout.CancelAfter(options.HandshakeTimeout);

        McpClient? client = null;
        try
        {
            client = await McpClient.CreateAsync(
                transport,
                clientOptions: null,
                _loggerFactory,
                timeout.Token).ConfigureAwait(false);
            return new SdkMcpTransportSession(client);
        }
        catch (OperationCanceledException ex)
            when (!cancellationToken.IsCancellationRequested)
        {
            await DisposeTransportAsync(transport).ConfigureAwait(false);
            throw new McpCallException(
                McpFailureKind.Timeout,
                $"MCP initialize exceeded {options.HandshakeTimeout}.",
                ex);
        }
        catch
        {
            if (client is null)
            {
                await DisposeTransportAsync(transport).ConfigureAwait(false);
            }
            throw;
        }
    }

    private static async ValueTask DisposeTransportAsync(
        IClientTransport transport)
    {
        if (transport is IAsyncDisposable asyncDisposable)
        {
            await asyncDisposable.DisposeAsync().ConfigureAwait(false);
        }
        else if (transport is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }

    private sealed class SdkMcpTransportSession(
        McpClient client) : IMcpTransportSession
    {
        public string? ServerName => client.ServerInfo?.Name;

        public string? ServerVersion => client.ServerInfo?.Version;

        public Task<Exception?> Completion =>
            AwaitCompletionAsync(client.Completion);

        public async Task<IReadOnlyList<McpToolDescriptor>> ListToolsAsync(
            CancellationToken cancellationToken)
        {
            var tools = await client.ListToolsAsync(
                cancellationToken: cancellationToken).ConfigureAwait(false);
            return tools.Select(tool => new McpToolDescriptor(
                    tool.Name,
                    tool.ProtocolTool.OutputSchema is null
                        ? null
                        : JsonSerializer.SerializeToElement(
                            tool.ProtocolTool.OutputSchema)))
                .ToArray();
        }

        public async Task<McpRawToolResult> CallToolAsync(
            string toolName,
            IReadOnlyDictionary<string, object?> arguments,
            CancellationToken cancellationToken)
        {
            var result = await client.CallToolAsync(
                toolName,
                arguments,
                progress: null,
                options: null,
                cancellationToken).ConfigureAwait(false);
            return new McpRawToolResult(
                result.IsError == true,
                result.StructuredContent?.Clone());
        }

        public ValueTask DisposeAsync() => client.DisposeAsync();

        private static async Task<Exception?> AwaitCompletionAsync(
            Task<ClientCompletionDetails> completion)
        {
            try
            {
                return (await completion.ConfigureAwait(false)).Exception;
            }
            catch (Exception ex)
            {
                return ex;
            }
        }
    }
}
