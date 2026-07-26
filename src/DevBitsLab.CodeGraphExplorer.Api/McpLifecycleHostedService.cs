using DevBitsLab.CodeGraphExplorer.Application.Mcp;

namespace DevBitsLab.CodeGraphExplorer.Api;

internal sealed class McpLifecycleHostedService(
    IMcpClientManager manager) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) =>
        manager.DisposeAsync().AsTask();
}
