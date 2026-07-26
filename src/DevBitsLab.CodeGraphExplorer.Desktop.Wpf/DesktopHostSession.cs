using System.IO;
using System.Security.Cryptography;
using DevBitsLab.CodeGraphExplorer.Api;
using DevBitsLab.CodeGraphExplorer.Application.Mcp;
using DevBitsLab.CodeGraphExplorer.Application.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DevBitsLab.CodeGraphExplorer.Desktop.Wpf;

public sealed class DesktopHostSession : IAsyncDisposable
{
    private readonly WebApplication _application;
    private readonly DesktopIdeBridge _ideBridge;

    private DesktopHostSession(
        WebApplication application,
        DesktopIdeBridge ideBridge,
        Uri apiOrigin,
        Uri navigationUri,
        string token)
    {
        _application = application;
        _ideBridge = ideBridge;
        ApiOrigin = apiOrigin;
        NavigationUri = navigationUri;
        SessionToken = token;
    }

    public Uri ApiOrigin { get; }

    public Uri NavigationUri { get; }

    public string SessionToken { get; }

    public McpManagerSnapshot McpSnapshot => _application.Services
        .GetRequiredService<IMcpClientManager>().Snapshot;

    internal Task<DesktopBridgeResponse> HandleBridgeMessageAsync(
        string message,
        CancellationToken cancellationToken = default) =>
        _ideBridge.HandleAsync(message, cancellationToken);

    public static async Task<DesktopHostSession> StartAsync(
        string[] args,
        CancellationToken cancellationToken = default)
    {
        var token = CreateToken();
        var developmentOrigin =
            Environment.GetEnvironmentVariable(
                "CODE_GRAPH_EXPLORER_DEV_ORIGIN");
        var staticRoot = string.IsNullOrWhiteSpace(developmentOrigin)
            ? Environment.GetEnvironmentVariable(
                "Desktop__Web__StaticRoot")
                ?? DesktopWebAssets.Find()
            : null;
        if (string.IsNullOrWhiteSpace(developmentOrigin)
            && staticRoot is null)
        {
            throw new InvalidOperationException(
                "React static assets are missing. Run `npm run build` in the Desktop.Web project.");
        }

        var application = DesktopApiBootstrap.Build(args, builder =>
        {
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            var settings = new Dictionary<string, string?>
            {
                ["Desktop:Session:Token"] = token,
                ["Desktop:Web:StaticRoot"] = staticRoot,
            };
            foreach (var setting in DesktopMcpLaunch.Resolve(
                         args,
                         builder.Configuration))
            {
                settings[setting.Key] = setting.Value;
            }
            builder.Configuration.AddInMemoryCollection(settings);
        });
        try
        {
            await application.StartAsync(cancellationToken)
                .ConfigureAwait(false);
            var addresses = application.Services
                .GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()
                ?.Addresses;
            var address = addresses?.SingleOrDefault(value =>
                value.StartsWith(
                    "http://127.0.0.1:",
                    StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException(
                    "Kestrel did not publish its loopback address.");
            var apiOrigin = new Uri(address);
            var approvedOrigin = string.IsNullOrWhiteSpace(developmentOrigin)
                ? apiOrigin.GetLeftPart(UriPartial.Authority)
                : new Uri(developmentOrigin)
                    .GetLeftPart(UriPartial.Authority);
            application.Services
                .GetRequiredService<DesktopSessionSecurityState>()
                .Configure(apiOrigin.Authority, approvedOrigin);
            var webOrigin = string.IsNullOrWhiteSpace(developmentOrigin)
                ? apiOrigin
                : new Uri(developmentOrigin);
            var fragment =
                $"session={Uri.EscapeDataString(token)}&api={Uri.EscapeDataString(apiOrigin.GetLeftPart(UriPartial.Authority))}";
            return new DesktopHostSession(
                application,
                new DesktopIdeBridge(
                    application.Services
                        .GetRequiredService<ISourceFileService>(),
                    new KnownEditorInstallationLocator(),
                    new IdeProcessStarter()),
                apiOrigin,
                new UriBuilder(webOrigin) { Fragment = fragment }.Uri,
                token);
        }
        catch
        {
            await application.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        using var timeout = new CancellationTokenSource(
            TimeSpan.FromSeconds(20));
        await _application.StopAsync(timeout.Token)
            .ConfigureAwait(false);
        await _application.DisposeAsync().ConfigureAwait(false);
    }

    private static string CreateToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
}

internal static class DesktopWebAssets
{
    public static string? Find()
    {
        var packaged = Path.Join(AppContext.BaseDirectory, "wwwroot");
        if (File.Exists(Path.Join(packaged, "index.html")))
        {
            return packaged;
        }

        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            var candidate = Path.Join(
                directory.FullName,
                "src",
                "DevBitsLab.CodeGraphExplorer.Web",
                "dist");
            if (File.Exists(Path.Join(candidate, "index.html")))
            {
                return candidate;
            }
        }
        return null;
    }
}

internal static class DesktopMcpLaunch
{
    public static IReadOnlyDictionary<string, string?> Resolve(
        IReadOnlyList<string> args,
        IConfiguration configuration)
    {
        if (!string.IsNullOrWhiteSpace(
                configuration["Desktop:Mcp:Command"]))
        {
            return new Dictionary<string, string?>();
        }
        var solutionIndex = -1;
        for (var index = 0; index < args.Count; index++)
        {
            if (args[index].Equals(
                    "--solution",
                    StringComparison.OrdinalIgnoreCase))
            {
                solutionIndex = index;
                break;
            }
        }
        if (solutionIndex < 0 || solutionIndex + 1 >= args.Count)
        {
            return new Dictionary<string, string?>();
        }
        var solution = Path.GetFullPath(args[solutionIndex + 1]);
        if (!File.Exists(solution))
        {
            throw new FileNotFoundException(
                "The requested solution does not exist.",
                solution);
        }
        var repositoryRoot = Path.GetDirectoryName(solution)
            ?? throw new InvalidOperationException(
                "The requested solution has no repository root.");
        var scopeOption = File.Exists(Path.Join(
            repositoryRoot,
            ".sourcegraph.json"))
            ? "--root"
            : "--solution";
        var scopeValue = scopeOption == "--root"
            ? repositoryRoot
            : solution;

        var packagedDirectory = Path.Join(
            AppContext.BaseDirectory,
            "mcp");
        if (!Directory.Exists(packagedDirectory))
        {
            packagedDirectory = AppContext.BaseDirectory;
        }
        var executable = Path.Join(
            packagedDirectory,
            "sourcegraph-mcp.exe");
        var managedEntryPoint = Path.Join(
            packagedDirectory,
            "sourcegraph-mcp.dll");
        string command;
        List<string> launchArguments;
        if (File.Exists(executable) && File.Exists(managedEntryPoint))
        {
            command = executable;
            launchArguments =
            [
                "serve",
                scopeOption, scopeValue,
                "--no-embeddings",
                "--no-history",
            ];
        }
        else
        {
            var project = FindServerProject()
                ?? throw new FileNotFoundException(
                    "sourcegraph-mcp is not packaged and the development Server project could not be located.");
            command = "dotnet";
            launchArguments =
            [
                "run",
                "--project", project,
                "--configuration", "Release",
                "--no-build",
                "--no-launch-profile",
                "--",
                "serve",
                scopeOption, scopeValue,
                "--no-embeddings",
                "--no-history",
            ];
        }
        var databaseIndex = -1;
        for (var index = 0; index < args.Count; index++)
        {
            if (args[index].Equals(
                    "--db",
                    StringComparison.OrdinalIgnoreCase))
            {
                databaseIndex = index;
                break;
            }
        }
        if (databaseIndex >= 0 && databaseIndex + 1 < args.Count)
        {
            launchArguments.Add("--db");
            launchArguments.Add(
                Path.GetFullPath(args[databaseIndex + 1]));
        }

        var settings = new Dictionary<string, string?>
        {
            ["Desktop:Mcp:Command"] = command,
        };
        for (var index = 0; index < launchArguments.Count; index++)
        {
            settings[$"Desktop:Mcp:Arguments:{index}"] =
                launchArguments[index];
        }
        return settings;
    }

    private static string? FindServerProject()
    {
        var configuredRoot = Environment.GetEnvironmentVariable(
            "SOURCEGRAPH_MCP_REPO_ROOT");
        if (!string.IsNullOrWhiteSpace(configuredRoot))
        {
            var configuredProject = Path.Join(
                Path.GetFullPath(configuredRoot),
                "src",
                "DevBitsLab.Mcp.SourceGraph.Server",
                "DevBitsLab.Mcp.SourceGraph.Server.csproj");
            if (File.Exists(configuredProject))
            {
                return configuredProject;
            }
        }

        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            var nestedCandidate = Path.Join(
                directory.FullName,
                "src",
                "DevBitsLab.Mcp.SourceGraph.Server",
                "DevBitsLab.Mcp.SourceGraph.Server.csproj");
            if (File.Exists(nestedCandidate))
            {
                return nestedCandidate;
            }

            var siblingCandidate = Path.Join(
                directory.FullName,
                "DevBitsLab.Mcp.SourceGraph",
                "src",
                "DevBitsLab.Mcp.SourceGraph.Server",
                "DevBitsLab.Mcp.SourceGraph.Server.csproj");
            if (File.Exists(siblingCandidate))
            {
                return siblingCandidate;
            }
        }
        return null;
    }
}
