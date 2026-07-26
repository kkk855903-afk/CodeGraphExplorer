using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using DevBitsLab.CodeGraphExplorer.Desktop.Wpf;
using DevBitsLab.CodeGraphExplorer.Contracts;
using FluentAssertions;

namespace DevBitsLab.CodeGraphExplorer.E2ETests;

public sealed class DesktopHostSmokeTests
{
    [Fact]
    public async Task InProcessHostUsesRandomLoopbackAndStops()
    {
        const string devOrigin = "http://127.0.0.1:5173";
        Environment.SetEnvironmentVariable(
            "CODE_GRAPH_EXPLORER_DEV_ORIGIN",
            devOrigin);
        var temporaryRoot = Path.Join(
            Path.GetTempPath(),
            $"desktop-host-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temporaryRoot);
        Environment.SetEnvironmentVariable(
            "Desktop__Data__DatabasePath",
            Path.Join(temporaryRoot, "app.db"));
        DesktopHostSession? session = null;
        try
        {
            var fixture = Path.Join(
                LocateSourceGraphRepositoryRoot(),
                "tests",
                "fixtures",
                "MedInteropChain",
                "MedInteropChain.slnx");
            session = await DesktopHostSession.StartAsync(
            [
                "--solution", fixture,
                "--db", Path.Join(temporaryRoot, "graph.db"),
            ]);
            session.ApiOrigin.Host.Should().Be("127.0.0.1");
            session.ApiOrigin.Port.Should().BePositive();
            session.NavigationUri.GetLeftPart(UriPartial.Authority)
                .Should().Be(devOrigin);

            using var client = new HttpClient();
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                new Uri(session.ApiOrigin, "/api/v1/meta"));
            request.Headers.Host = session.ApiOrigin.Authority;
            request.Headers.Add("Origin", devOrigin);
            request.Headers.Add(
                "X-SourceGraph-Session",
                session.SessionToken);
            (await client.SendAsync(request)).StatusCode.Should()
                .Be(HttpStatusCode.OK);

            var query = new PathQueryDto(
                "default",
                new SymbolSelectorDto(
                    "xaml:element:ManagedApp/Views/MainWindow.xaml#RunAlgorithmButton",
                    null),
                new SymbolSelectorDto(
                    "csharp:M:MedInteropChain.GrpcService.AlgorithmService.CalculateAsync(System.Int32,System.Threading.CancellationToken)",
                    null),
                PathStrategyDto.KeyBoundaries,
                8,
                10,
                [],
                []);
            using var pathRequest = new HttpRequestMessage(
                HttpMethod.Post,
                new Uri(session.ApiOrigin, "/api/v1/paths"))
            {
                Content = JsonContent.Create(
                    query,
                    ContractJsonContext.Default.PathQueryDto),
            };
            pathRequest.Headers.Host = session.ApiOrigin.Authority;
            pathRequest.Headers.Add("Origin", devOrigin);
            pathRequest.Headers.Add(
                "X-SourceGraph-Session",
                session.SessionToken);
            var pathResponse = await client.SendAsync(pathRequest);
            pathResponse.StatusCode.Should().Be(
                HttpStatusCode.OK,
                $"{await pathResponse.Content.ReadAsStringAsync()} " +
                $"MCP stderr: {string.Join(" | ", session.McpSnapshot.StandardError)} " +
                $"Last failure: {session.McpSnapshot.LastFailure}");
            var path = await pathResponse.Content.ReadFromJsonAsync(
                ContractJsonContext.Default.PathResultDto);
            path!.Paths.Should().Contain(candidate =>
                candidate.Steps.Count
                    + candidate.Steps.Sum(step =>
                        step.CollapsedNodeCount) >= 4);

            using var sessionRequest = new HttpRequestMessage(
                HttpMethod.Post,
                new Uri(session.ApiOrigin, "/api/v1/path-sessions"))
            {
                Content = JsonContent.Create(
                    query,
                    ContractJsonContext.Default.PathQueryDto),
            };
            AddSessionHeaders(sessionRequest, session, devOrigin);
            var sessionResponse = await client.SendAsync(sessionRequest);
            sessionResponse.StatusCode.Should().Be(HttpStatusCode.Accepted);
            var pathSession = await sessionResponse.Content.ReadFromJsonAsync(
                ContractJsonContext.Default.PathSessionDto);
            using var eventRequest = new HttpRequestMessage(
                HttpMethod.Get,
                new Uri(session.ApiOrigin, pathSession!.EventsUrl));
            AddSessionHeaders(eventRequest, session, devOrigin);
            var eventResponse = await client.SendAsync(eventRequest);
            var events = await eventResponse.Content.ReadAsStringAsync();
            events.Should().Contain("event: firstpath");
            events.Should().Contain("event: completed");

            var origin = session.ApiOrigin;
            await session.DisposeAsync();
            session = null;
            var action = () => client.GetAsync(
                new Uri(origin, "/api/v1/meta"));
            await action.Should().ThrowAsync<HttpRequestException>();
        }
        finally
        {
            if (session is not null)
            {
                await session.DisposeAsync();
            }
            Environment.SetEnvironmentVariable(
                "CODE_GRAPH_EXPLORER_DEV_ORIGIN",
                null);
            Environment.SetEnvironmentVariable(
                "Desktop__Data__DatabasePath",
                null);
            if (Directory.Exists(temporaryRoot))
            {
                Directory.Delete(temporaryRoot, recursive: true);
            }
        }
    }

    private static void AddSessionHeaders(
        HttpRequestMessage request,
        DesktopHostSession session,
        string origin)
    {
        request.Headers.Host = session.ApiOrigin.Authority;
        request.Headers.Add("Origin", origin);
        request.Headers.Add(
            "X-SourceGraph-Session",
            session.SessionToken);
    }

    [Fact]
    public async Task PackagedEntryPointCompletesHeadlessSmoke()
    {
        var staticRoot = Path.Join(
            Path.GetTempPath(),
            $"desktop-smoke-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staticRoot);
        File.WriteAllText(
            Path.Join(staticRoot, "index.html"),
            "<!doctype html><title>smoke</title>");
        try
        {
            var executable = Path.Join(
                LocateDesktopRepositoryRoot(),
                "src",
                "DevBitsLab.CodeGraphExplorer.Desktop.Wpf",
                "bin",
                "Release",
                "net10.0-windows",
                "DevBitsLab.CodeGraphExplorer.Desktop.Wpf.exe");
            File.Exists(executable).Should().BeTrue();
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = executable,
                Arguments = "--smoke-test",
                UseShellExecute = false,
                CreateNoWindow = true,
                Environment =
                {
                    ["Desktop__Web__StaticRoot"] = staticRoot,
                    ["Desktop__Data__DatabasePath"] =
                        Path.Join(staticRoot, "app.db"),
                },
            })!;

            await process.WaitForExitAsync()
                .WaitAsync(TimeSpan.FromSeconds(30));

            process.ExitCode.Should().Be(0);
        }
        finally
        {
            Directory.Delete(staticRoot, recursive: true);
        }
    }

    [Fact]
    public async Task PinnedSourceGraphFixtureProvidesARealConstrainedPath()
    {
        const string devOrigin = "http://127.0.0.1:5173";
        var repositoryRoot = LocateSourceGraphRepositoryRoot();
        var temporaryRoot = Path.Join(
            Path.GetTempPath(),
            $"desktop-real-project-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temporaryRoot);
        Environment.SetEnvironmentVariable(
            "CODE_GRAPH_EXPLORER_DEV_ORIGIN",
            devOrigin);
        Environment.SetEnvironmentVariable(
            "Desktop__Data__DatabasePath",
            Path.Join(temporaryRoot, "app.db"));
        DesktopHostSession? session = null;
        try
        {
            session = await DesktopHostSession.StartAsync(
            [
                "--solution",
                Path.Join(
                    repositoryRoot,
                    "tests",
                    "fixtures",
                    "Sample.sln"),
                "--db",
                Path.Join(temporaryRoot, "graph.db"),
            ]);
            using var client = new HttpClient();
            await WaitForIndexAsync(client, session, devOrigin);

            var start = await SearchByFileAsync(
                client,
                session,
                devOrigin,
                "LegacyGreet",
                "Greeter.cs");
            var required = await SearchByFileAsync(
                client,
                session,
                devOrigin,
                "Greet",
                "Greeter.cs");
            var target = await SearchByFileAsync(
                client,
                session,
                devOrigin,
                "Bump",
                "Greeter.cs");
            var query = new PathQueryDto(
                "default",
                new SymbolSelectorDto(start.CanonicalKey, null),
                new SymbolSelectorDto(target.CanonicalKey, null),
                PathStrategyDto.KeyBoundaries,
                MaxDepth: 8,
                MaxCandidates: 5,
                MustPass: [required.CanonicalKey],
                ExcludedModules: []);
            using var request = new HttpRequestMessage(
                HttpMethod.Post,
                new Uri(session.ApiOrigin, "/api/v1/paths"))
            {
                Content = JsonContent.Create(
                    query,
                    ContractJsonContext.Default.PathQueryDto),
            };
            AddSessionHeaders(request, session, devOrigin);
            var watch = Stopwatch.StartNew();
            using var response = await client.SendAsync(request);
            watch.Stop();
            response.StatusCode.Should().Be(
                HttpStatusCode.OK,
                $"{await response.Content.ReadAsStringAsync()} " +
                $"MCP stderr: {string.Join(" | ", session.McpSnapshot.StandardError)}");
            var result = await response.Content.ReadFromJsonAsync(
                ContractJsonContext.Default.PathResultDto);
            result!.Paths.Should().Contain(path =>
                path.Steps.Count
                    + path.Steps.Sum(step =>
                        step.CollapsedNodeCount) >= 3
                && path.Steps[0].Symbol.CanonicalKey
                    == start.CanonicalKey
                && path.Steps[path.Steps.Count - 1].Symbol.CanonicalKey
                    == target.CanonicalKey
                && path.Steps.Any(step =>
                    step.Symbol.CanonicalKey == required.CanonicalKey));
            watch.Elapsed.Should().BeLessThan(
                TimeSpan.FromSeconds(60),
                "a confirmed real-project path must remain interactive");
        }
        finally
        {
            if (session is not null)
            {
                await session.DisposeAsync();
            }
            Environment.SetEnvironmentVariable(
                "CODE_GRAPH_EXPLORER_DEV_ORIGIN",
                null);
            Environment.SetEnvironmentVariable(
                "Desktop__Data__DatabasePath",
                null);
            DeleteDirectoryWithRetries(temporaryRoot);
        }
    }

    private static async Task WaitForIndexAsync(
        HttpClient client,
        DesktopHostSession session,
        string origin)
    {
        var deadline = DateTimeOffset.UtcNow.AddMinutes(4);
        while (DateTimeOffset.UtcNow < deadline)
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                new Uri(session.ApiOrigin, "/api/v1/scopes"));
            AddSessionHeaders(request, session, origin);
            using var response = await client.SendAsync(request);
            if (response.IsSuccessStatusCode)
            {
                var scopes = await response.Content.ReadFromJsonAsync<
                    IReadOnlyList<ScopeStatusDto>>(
                    ContractJsonContext.WebOptions);
                if (scopes is { Count: > 0 }
                    && scopes.All(scope =>
                        scope.Status != IndexStatusDto.Indexing))
                {
                    return;
                }
            }
            await Task.Delay(250);
        }
        throw new TimeoutException(
            "The repository index did not settle within four minutes.");
    }

    private static async Task<SymbolDto> SearchByFileAsync(
        HttpClient client,
        DesktopHostSession session,
        string origin,
        string query,
        string fileHint)
    {
        var uri = new Uri(
            session.ApiOrigin,
            "/api/v1/symbols/search?scopeId=default" +
            $"&query={Uri.EscapeDataString(query)}" +
            $"&fileHint={Uri.EscapeDataString(fileHint)}" +
            "&kind=method&limit=20");
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        AddSessionHeaders(request, session, origin);
        using var response = await client.SendAsync(request);
        response.StatusCode.Should().Be(
            HttpStatusCode.OK,
            await response.Content.ReadAsStringAsync());
        var result = await response.Content.ReadFromJsonAsync(
            ContractJsonContext.Default.SymbolSearchResultDto);
        return result!.Candidates.Should().ContainSingle(candidate =>
            candidate.CanonicalKey.Contains(
                $".{query}(",
                StringComparison.Ordinal)
            && candidate.Definition.FilePath
                .Replace('\\', '/')
                .EndsWith(
                    $"/{fileHint}",
                    StringComparison.OrdinalIgnoreCase)).Subject;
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

    private static string LocateDesktopRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            if (File.Exists(Path.Join(
                    directory.FullName,
                    "CodeGraphExplorer.slnx")))
            {
                return directory.FullName;
            }
        }
        throw new DirectoryNotFoundException(
            "Could not locate the Code Graph Explorer repository.");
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

        var desktopRoot = LocateDesktopRepositoryRoot();
        var sibling = Path.Join(
            Directory.GetParent(desktopRoot)!.FullName,
            "DevBitsLab.Mcp.SourceGraph");
        if (File.Exists(Path.Join(
                sibling,
                "DevBitsLab.Mcp.SourceGraph.slnx")))
        {
            return sibling;
        }

        throw new DirectoryNotFoundException(
            "Could not locate the pinned SourceGraph repository.");
    }
}
