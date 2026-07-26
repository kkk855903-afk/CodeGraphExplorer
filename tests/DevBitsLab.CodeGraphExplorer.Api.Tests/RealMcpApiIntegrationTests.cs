using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using DevBitsLab.CodeGraphExplorer.Application.Mcp;
using DevBitsLab.CodeGraphExplorer.Contracts;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace DevBitsLab.CodeGraphExplorer.Api.Tests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class RealMcpApiCollection
{
    public const string Name = "real-mcp-api";
}

[Collection(RealMcpApiCollection.Name)]
public sealed class RealMcpApiIntegrationTests
{
    [Fact]
    public async Task RealStdioServer_returnsTypedVerticalSlice_andStopsWithHost()
    {
        var repositoryRoot = LocateSourceGraphRepositoryRoot();
        var fixture = Path.Join(
            repositoryRoot,
            "tests",
            "fixtures",
            "MedInteropChain",
            "MedInteropChain.slnx");
        var serverProject = Path.Join(
            repositoryRoot,
            "src",
            "DevBitsLab.Mcp.SourceGraph.Server",
            "DevBitsLab.Mcp.SourceGraph.Server.csproj");
        var temporaryRoot = Path.Join(
            Path.GetTempPath(),
            $"sourcegraph-desktop-api-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temporaryRoot);

        WebApplicationFactory<Program>? factory = null;
        IMcpClientManager? manager = null;
        try
        {
            var configuration = BuildConfiguration(
                serverProject,
                fixture,
                Path.Join(temporaryRoot, "graph.db"));
            factory = new WebApplicationFactory<Program>()
                .WithWebHostBuilder(builder =>
                {
                    foreach (var setting in configuration)
                    {
                        builder.UseSetting(setting.Key, setting.Value);
                    }
                });
            using var client = factory.CreateClient();

            var healthResponse = await client.GetAsync(
                "/api/v1/health/mcp");
            healthResponse.StatusCode.Should().Be(
                HttpStatusCode.OK,
                await healthResponse.Content.ReadAsStringAsync());
            var health = await healthResponse.Content.ReadFromJsonAsync(
                ContractJsonContext.Default.McpHealthDto);
            health.Should().NotBeNull();
            health!.State.Should().Be("ready");
            health.Tools.Should().Contain(
                ["list_scopes", "find_symbol", "trace_call_path"]);

            var scopes = await WaitForIndexAsync(client);
            var scope = scopes.Should().ContainSingle(
                item => item.Id == "default").Subject;
            scope.ProjectCount.Should().BeGreaterThan(0);

            var search = await client.GetFromJsonAsync(
                "/api/v1/symbols/search?scopeId=default&query=RunAlgorithmAsync&limit=10",
                ContractJsonContext.Default.SymbolSearchResultDto);
            search.Should().NotBeNull();
            search!.Candidates.Should().Contain(candidate =>
                candidate.CanonicalKey ==
                "csharp:M:MedInteropChain.ManagedApp.ViewModels.MainViewModel.RunAlgorithmAsync");
            search.Groups.Should().NotBeEmpty();

            var fileSearch = await client.GetFromJsonAsync(
                "/api/v1/symbols/search?scopeId=default&fileHint=ManagedApp%2FViewModels%2FMainViewModel.cs&kind=method&limit=10",
                ContractJsonContext.Default.SymbolSearchResultDto);
            fileSearch.Should().NotBeNull();
            fileSearch!.MatchMode.Should().Be("file");
            fileSearch.Candidates.Should().Contain(candidate =>
                candidate.DisplayName == "RunAlgorithmAsync");
            fileSearch.Candidates.Should().OnlyContain(candidate =>
                candidate.Project != "D:");
            var sourceCandidate = fileSearch.Candidates.Single(candidate =>
                candidate.DisplayName == "RunAlgorithmAsync");
            var sourceResponse = await client.PostAsJsonAsync(
                "/api/v1/source",
                new SourceSegmentRequestDto(
                    "default",
                    sourceCandidate.Definition.FilePath,
                    sourceCandidate.Definition.StartLine,
                    sourceCandidate.Definition.EndLine),
                ContractJsonContext.Default.SourceSegmentRequestDto);
            sourceResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            var source = await sourceResponse.Content.ReadFromJsonAsync(
                ContractJsonContext.Default.SourceSegmentDto);
            source.Should().NotBeNull();
            source!.Content.Should().Contain("RunAlgorithmAsync");
            Path.IsPathRooted(source.FilePath).Should().BeFalse();

            var query = new PathQueryDto(
                "default",
                new SymbolSelectorDto(
                    "xaml:element:ManagedApp/Views/MainWindow.xaml#RunAlgorithmButton",
                    null),
                new SymbolSelectorDto(
                    "csharp:M:MedInteropChain.GrpcService.AlgorithmService.CalculateAsync(System.Int32,System.Threading.CancellationToken)",
                    null),
                PathStrategyDto.HighestConfidence,
                MaxDepth: 8,
                MaxCandidates: 5,
                MustPass: [],
                ExcludedModules: []);
            var response = await client.PostAsJsonAsync(
                "/api/v1/paths",
                query,
                ContractJsonContext.Default.PathQueryDto);
            response.StatusCode.Should().Be(
                HttpStatusCode.OK,
                await response.Content.ReadAsStringAsync());
            var path = await response.Content.ReadFromJsonAsync(
                ContractJsonContext.Default.PathResultDto);
            path.Should().NotBeNull();
            path!.Paths.Should().Contain(candidate =>
                candidate.Steps.Count
                    + candidate.Steps.Sum(step =>
                        step.CollapsedNodeCount) >= 4
                && candidate.Steps[0].Symbol.CanonicalKey ==
                query.From.CanonicalKey
                && candidate.Steps[candidate.Steps.Count - 1]
                    .Symbol.CanonicalKey ==
                query.To!.CanonicalKey);

            manager = factory.Services
                .GetRequiredService<IMcpClientManager>();
        }
        finally
        {
            if (factory is not null)
            {
                await factory.DisposeAsync();
            }

            if (manager is not null)
            {
                manager.Snapshot.State.Should().Be(
                    McpManagerState.Stopped,
                    "disposing the API host must reap its owned MCP stdio process");
            }

            DeleteDirectoryWithRetries(temporaryRoot);
        }
    }

    private static async Task<IReadOnlyList<ScopeStatusDto>> WaitForIndexAsync(
        HttpClient client)
    {
        var deadline = DateTimeOffset.UtcNow.AddMinutes(3);
        IReadOnlyList<ScopeStatusDto>? scopes = null;
        while (DateTimeOffset.UtcNow < deadline)
        {
            scopes = await client.GetFromJsonAsync<IReadOnlyList<ScopeStatusDto>>(
                "/api/v1/scopes",
                ContractJsonContext.WebOptions);
            if (scopes is { Count: > 0 }
                && scopes.All(scope =>
                    scope.Status != IndexStatusDto.Indexing))
            {
                return scopes;
            }
            await Task.Delay(250);
        }

        throw new TimeoutException(
            $"The real MCP index did not settle. Last status: " +
            string.Join(", ", scopes?.Select(scope =>
                $"{scope.Id}={scope.Status}") ?? []));
    }

    private static Dictionary<string, string?> BuildConfiguration(
        string serverProject,
        string fixture,
        string database)
    {
        var configuration = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyConfigurationAttribute>()
            ?.Configuration ?? "Release";
        string[] arguments =
        [
            "run",
            "--project", serverProject,
            "--configuration", configuration,
            "--no-build",
            "--no-launch-profile",
            "--",
            "serve",
            "--solution", fixture,
            "--db", database,
            "--no-embeddings",
            "--no-history",
        ];
        var values = new Dictionary<string, string?>
        {
            ["Desktop:Mcp:Command"] = "dotnet",
            ["Desktop:Mcp:HandshakeTimeoutSeconds"] = "60",
            ["Desktop:Mcp:CallTimeoutSeconds"] = "180",
            ["Desktop:Mcp:ShutdownTimeoutSeconds"] = "15",
            ["Desktop:Mcp:MaxRestarts"] = "1",
        };
        for (var index = 0; index < arguments.Length; index++)
        {
            values[$"Desktop:Mcp:Arguments:{index}"] = arguments[index];
        }
        return values;
    }

    private static string LocateSourceGraphRepositoryRoot()
    {
        var configuredRoot = Environment.GetEnvironmentVariable(
            "SOURCEGRAPH_MCP_REPO_ROOT");
        if (!string.IsNullOrWhiteSpace(configuredRoot)
            && File.Exists(Path.Join(
                configuredRoot,
                "DevBitsLab.Mcp.SourceGraph.slnx")))
        {
            return Path.GetFullPath(configuredRoot);
        }

        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            var sibling = Path.Join(
                directory.FullName,
                "DevBitsLab.Mcp.SourceGraph");
            if (File.Exists(Path.Join(
                    sibling,
                    "DevBitsLab.Mcp.SourceGraph.slnx")))
            {
                return sibling;
            }
        }
        throw new DirectoryNotFoundException(
            "Could not locate the pinned SourceGraph repository.");
    }

    private static void DeleteDirectoryWithRetries(string path)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, recursive: true);
                }
                return;
            }
            catch (IOException) when (attempt < 4)
            {
                Thread.Sleep(100);
            }
            catch (UnauthorizedAccessException) when (attempt < 4)
            {
                Thread.Sleep(100);
            }
        }
    }
}
