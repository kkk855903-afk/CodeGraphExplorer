using System.Collections.ObjectModel;
using System.Text.Json;

namespace DevBitsLab.CodeGraphExplorer.Application.Mcp;

public sealed class McpClientManager : IMcpClientManager
{
    private const int MaximumStderrLines = 200;
    private const int MaximumStderrCharacters = 64 * 1024;

    private readonly IMcpTransportFactory _transportFactory;
    private readonly McpLaunchOptions _options;
    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private readonly Queue<string> _standardError = new();
    private IMcpTransportSession? _session;
    private IReadOnlyList<McpToolDescriptor> _tools = [];
    private McpManagerState _state = McpManagerState.Stopped;
    private int _restartCount;
    private int _stderrCharacters;
    private string? _lastFailure;
    private bool _disposed;

    public McpClientManager(
        IMcpTransportFactory transportFactory,
        McpLaunchOptions options)
    {
        ArgumentNullException.ThrowIfNull(transportFactory);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        _transportFactory = transportFactory;
        _options = options;
    }

    public McpManagerSnapshot Snapshot
    {
        get
        {
            lock (_standardError)
            {
                return new McpManagerSnapshot(
                    _state,
                    _session?.ServerName,
                    _session?.ServerVersion,
                    _restartCount,
                    _tools.Select(tool => tool.Name).ToArray(),
                    new ReadOnlyCollection<string>(
                        _standardError.ToArray()),
                    _lastFailure);
            }
        }
    }

    public async Task StartAsync(
        CancellationToken cancellationToken = default)
    {
        await _lifecycle.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            if (_state == McpManagerState.Ready
                && _session is not null
                && !_session.Completion.IsCompleted)
            {
                return;
            }

            if (_session is not null)
            {
                await RestartAsync(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await ConnectAsync(
                    restarting: _restartCount > 0,
                    cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    public async Task<McpRawToolResult> CallToolAsync(
        string toolName,
        IReadOnlyDictionary<string, object?> arguments,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);
        ArgumentNullException.ThrowIfNull(arguments);

        await _lifecycle.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            if (_session is null
                || _state != McpManagerState.Ready
                || _session.Completion.IsCompleted)
            {
                if (_session is not null)
                {
                    await RestartAsync(cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await ConnectAsync(
                        restarting: _restartCount > 0,
                        cancellationToken).ConfigureAwait(false);
                }
            }

            for (;;)
            {
                try
                {
                    using var timeout =
                        CancellationTokenSource.CreateLinkedTokenSource(
                            cancellationToken);
                    timeout.CancelAfter(_options.CallTimeout);
                    var result = await _session!.CallToolAsync(
                        toolName,
                        arguments,
                        timeout.Token).ConfigureAwait(false);
                    if (result.IsError)
                    {
                        throw new McpCallException(
                            McpFailureKind.ToolError,
                            $"MCP tool `{toolName}` returned an error.",
                            structuredError: result.StructuredContent);
                    }
                    if (result.StructuredContent is null)
                    {
                        throw new McpCallException(
                            McpFailureKind.Protocol,
                            $"MCP tool `{toolName}` returned no structured content.");
                    }
                    return result;
                }
                catch (OperationCanceledException ex)
                    when (cancellationToken.IsCancellationRequested)
                {
                    throw new McpCallException(
                        McpFailureKind.Cancelled,
                        $"MCP tool `{toolName}` was cancelled.",
                        ex);
                }
                catch (OperationCanceledException ex)
                {
                    throw new McpCallException(
                        McpFailureKind.Timeout,
                        $"MCP tool `{toolName}` exceeded {_options.CallTimeout}.",
                        ex);
                }
                catch (McpCallException)
                {
                    throw;
                }
                catch (Exception ex) when (CanRestart())
                {
                    _lastFailure = ex.Message;
                    await RestartAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _state = McpManagerState.Faulted;
                    _lastFailure = ex.Message;
                    throw new McpCallException(
                        McpFailureKind.ProcessCrash,
                        "The managed MCP process failed and the restart budget was exhausted.",
                        ex);
                }
            }
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            _state = McpManagerState.Stopping;
            if (_session is not null)
            {
                await CloseSessionAsync().ConfigureAwait(false);
            }
            _tools = [];
            _state = McpManagerState.Stopped;
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    private bool CanRestart() =>
        _restartCount < _options.MaxRestarts;

    private async Task RestartAsync(CancellationToken cancellationToken)
    {
        if (!CanRestart())
        {
            _state = McpManagerState.Faulted;
            throw new McpCallException(
                McpFailureKind.Unavailable,
                "The MCP restart budget is exhausted.");
        }
        if (_session is not null)
        {
            await CloseSessionAsync().ConfigureAwait(false);
        }
        _restartCount++;
        await ConnectAsync(
            restarting: true,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task ConnectAsync(
        bool restarting,
        CancellationToken cancellationToken)
    {
        _state = restarting
            ? McpManagerState.Restarting
            : McpManagerState.Starting;
        try
        {
            _session = await _transportFactory.ConnectAsync(
                _options,
                CaptureStandardError,
                cancellationToken).ConfigureAwait(false);
            _tools = await _session.ListToolsAsync(
                cancellationToken).ConfigureAwait(false);
            _state = McpManagerState.Ready;
            _lastFailure = null;
        }
        catch (McpCallException)
        {
            _state = McpManagerState.Faulted;
            throw;
        }
        catch (Exception ex)
        {
            _state = McpManagerState.Faulted;
            _lastFailure = ex.Message;
            throw new McpCallException(
                McpFailureKind.Protocol,
                "MCP initialize or tools/list failed.",
                ex);
        }
    }

    private void CaptureStandardError(string line)
    {
        if (string.IsNullOrEmpty(line))
        {
            return;
        }
        lock (_standardError)
        {
            _standardError.Enqueue(line);
            _stderrCharacters += line.Length;
            while (_standardError.Count > MaximumStderrLines
                || _stderrCharacters > MaximumStderrCharacters)
            {
                _stderrCharacters -= _standardError.Dequeue().Length;
            }
        }
    }

    private async Task CloseSessionAsync()
    {
        var session = _session!;
        _session = null;
        await session.DisposeAsync().ConfigureAwait(false);
        try
        {
            var completion = await session.Completion
                .WaitAsync(_options.ShutdownTimeout)
                .ConfigureAwait(false);
            if (completion is not null)
            {
                _lastFailure = completion.Message;
            }
        }
        catch (TimeoutException ex)
        {
            _lastFailure = ex.Message;
            throw new McpCallException(
                McpFailureKind.ProcessCrash,
                "The MCP process did not exit within the shutdown timeout.",
                ex);
        }
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}
