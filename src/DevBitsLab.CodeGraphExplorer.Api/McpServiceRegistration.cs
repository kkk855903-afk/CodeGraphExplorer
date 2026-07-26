using DevBitsLab.CodeGraphExplorer.Application.Mcp;
using DevBitsLab.CodeGraphExplorer.Application.Paths;
using DevBitsLab.CodeGraphExplorer.Application.Persistence;
using DevBitsLab.CodeGraphExplorer.Application.Services;

namespace DevBitsLab.CodeGraphExplorer.Api;

internal static class McpServiceRegistration
{
    public static IServiceCollection AddDesktopMcp(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var command = configuration["Desktop:Mcp:Command"];
        if (string.IsNullOrWhiteSpace(command))
        {
            services.AddSingleton<IMcpClientManager>(
                new UnavailableMcpClientManager(
                    "Desktop:Mcp:Command is not configured."));
        }
        else
        {
            var arguments = configuration
                .GetSection("Desktop:Mcp:Arguments")
                .GetChildren()
                .Select(child => child.Value)
                .Where(value => value is not null)
                .Cast<string>()
                .ToArray();
            var launch = new McpLaunchOptions(
                command,
                arguments,
                configuration["Desktop:Mcp:Name"]
                    ?? "sourcegraph-mcp-desktop",
                TimeSpan.FromSeconds(ReadPositiveInt(
                    configuration,
                    "Desktop:Mcp:HandshakeTimeoutSeconds",
                    60)),
                TimeSpan.FromSeconds(ReadPositiveInt(
                    configuration,
                    "Desktop:Mcp:CallTimeoutSeconds",
                    120)),
                TimeSpan.FromSeconds(ReadPositiveInt(
                    configuration,
                    "Desktop:Mcp:ShutdownTimeoutSeconds",
                    15)),
                ReadNonNegativeInt(
                    configuration,
                    "Desktop:Mcp:MaxRestarts",
                    1));
            services.AddSingleton(launch);
            services.AddSingleton<IMcpTransportFactory,
                SdkMcpTransportFactory>();
            services.AddSingleton<IMcpClientManager>(provider =>
                new McpClientManager(
                    provider.GetRequiredService<IMcpTransportFactory>(),
                    provider.GetRequiredService<McpLaunchOptions>()));
        }

        services.AddSingleton<StructuredMcpQueryServices>();
        services.AddSingleton<IMcpHealthService>(provider =>
            provider.GetRequiredService<StructuredMcpQueryServices>());
        services.AddSingleton<IScopeQueryService>(provider =>
            provider.GetRequiredService<StructuredMcpQueryServices>());
        services.AddSingleton<IScopeAccessService>(provider =>
            provider.GetRequiredService<StructuredMcpQueryServices>());
        services.AddSingleton<ISymbolSearchService>(provider =>
            provider.GetRequiredService<StructuredMcpQueryServices>());
        services.AddSingleton<ISourceFileService, SourceFileService>();
        services.AddSingleton<IExecutionPathCandidateSource>(provider =>
            provider.GetRequiredService<StructuredMcpQueryServices>());
        services.AddSingleton<PathRanker>();
        services.AddSingleton<PathCompressor>();
        services.AddSingleton<CompletenessEvaluator>();
        services.AddSingleton<BreakpointExplainer>();
        services.AddSingleton<IExecutionPathService, ExecutionPathService>();
        services.AddSingleton<IDesktopPathStore>(provider =>
            new DesktopPathStore(
                ResolveApplicationDatabasePath(configuration),
                provider.GetRequiredService<IExecutionPathService>()));
        services.AddSingleton<PathQuerySessionStore>();
        services.AddSingleton<IHostedService>(provider =>
            provider.GetRequiredService<PathQuerySessionStore>());
        services.AddHostedService<McpLifecycleHostedService>();
        return services;
    }

    private static string ResolveApplicationDatabasePath(
        IConfiguration configuration) =>
        Path.GetFullPath(
            configuration["Desktop:Data:DatabasePath"]
            ?? Path.Join(
                Environment.GetFolderPath(
                    Environment.SpecialFolder.LocalApplicationData),
                "DevBitsLab",
                "CodeGraphExplorer",
                "app.db"));

    private static int ReadPositiveInt(
        IConfiguration configuration,
        string key,
        int defaultValue)
    {
        var value = ReadInt(configuration, key, defaultValue);
        return value > 0
            ? value
            : throw new InvalidOperationException($"{key} must be positive.");
    }

    private static int ReadNonNegativeInt(
        IConfiguration configuration,
        string key,
        int defaultValue)
    {
        var value = ReadInt(configuration, key, defaultValue);
        return value >= 0
            ? value
            : throw new InvalidOperationException(
                $"{key} must not be negative.");
    }

    private static int ReadInt(
        IConfiguration configuration,
        string key,
        int defaultValue) =>
        configuration[key] is { } raw
            ? int.TryParse(raw, out var value)
                ? value
                : throw new InvalidOperationException(
                    $"{key} must be an integer.")
            : defaultValue;
}
