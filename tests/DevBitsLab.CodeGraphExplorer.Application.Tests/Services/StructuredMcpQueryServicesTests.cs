using System.Text.Json;
using DevBitsLab.CodeGraphExplorer.Application.Mcp;
using DevBitsLab.CodeGraphExplorer.Application.Services;
using DevBitsLab.CodeGraphExplorer.Contracts;
using FluentAssertions;

namespace DevBitsLab.CodeGraphExplorer.Application.Tests.Services;

public sealed class StructuredMcpQueryServicesTests
{
    [Fact]
    public async Task ScopeMapping_preservesPartialFailuresAndUnknownFields()
    {
        var manager = new FakeManager();
        manager.Enqueue("list_scopes", """
            {
              "default_scope": "app",
              "future_field": true,
              "scopes": [{
                "id": "app",
                "name": "Application",
                "root": "C:/repo",
                "status": "partial",
                "status_message": "one file failed",
                "isolated": false,
                "last_indexed_at": "2026-07-26T04:00:00Z",
                "project_count": 2,
                "failed_projects": [{"name":"Broken","reason":"load failed"}],
                "failed_files": [{"path":"Bad.cs","reason":"parse failed"}],
                "new_scope_field": {"ignored": true}
              }]
            }
            """);
        var service = new StructuredMcpQueryServices(manager);

        var scope = (await service.ListAsync(default)).Single();

        scope.Status.Should().Be(IndexStatusDto.Partial);
        scope.Completeness.Partial.Should().BeTrue();
        scope.Completeness.AbsenceAuthoritative.Should().BeFalse();
        scope.FailedProjects.Should().ContainSingle();
        scope.FailedFiles.Should().ContainSingle();
    }

    [Fact]
    public async Task Search_returnsEveryCandidateAndDoesNotGuessAmbiguity()
    {
        var manager = new FakeManager();
        manager.Enqueue("list_scopes", HealthyScope);
        manager.Enqueue("find_symbol", """
            {
              "hits": [
                {
                  "symbol_id": 1,
                  "canonical_key": "csharp:M:App.Service.Run",
                  "fqn": "App.Service.Run",
                  "kind": "method",
                  "relation": "definition",
                  "confidence": "exact",
                  "file_path": "App/Service.cs",
                  "start_line": 10,
                  "start_column": 3,
                  "end_line": 12,
                  "end_column": 4,
                  "signature": "void Run()",
                  "xml_summary": null
                },
                {
                  "symbol_id": 2,
                  "canonical_key": "csharp:M:App.Other.Run",
                  "fqn": "App.Other.Run",
                  "kind": "method",
                  "relation": "definition",
                  "confidence": "semantic",
                  "file_path": "App/Other.cs",
                  "start_line": 20,
                  "start_column": 3,
                  "end_line": 22,
                  "end_column": 4,
                  "signature": "void Run()",
                  "xml_summary": null,
                  "future": 1
                }
              ]
            }
            """);
        var service = new StructuredMcpQueryServices(manager);

        var result = await service.SearchAsync(
            "app",
            "Run",
            null,
            null,
            0,
            25,
            default);

        result.Candidates.Should().HaveCount(2);
        result.Groups.Should().ContainSingle();
        result.MatchMode.Should().Be("name");
        result.HasMore.Should().BeFalse();
        result.Ambiguity.Should().NotBeNull();
        result.Ambiguity!.Candidates.Should().HaveCount(2);
        result.Candidates.Select(item => item.CanonicalKey)
            .Should().OnlyHaveUniqueItems();
        manager.Calls.Should().Equal("list_scopes", "find_symbol");
    }

    [Fact]
    public async Task Search_displayNameIgnoresQualifiedParameterTypes()
    {
        var manager = new FakeManager();
        manager.Enqueue("list_scopes", HealthyScope);
        manager.Enqueue("find_symbol", """
            {
              "hits": [{
                "symbol_id": 1,
                "canonical_key": "csharp:M:SampleApp.MainWindow.StartCamera_Click",
                "fqn": "SampleApp.MainWindow.StartCamera_Click(object sender, System.Windows.RoutedEventArgs e)",
                "kind": "method",
                "relation": "definition",
                "confidence": "exact",
                "file_path": "SampleApp/MainWindow.xaml.cs",
                "start_line": 45,
                "start_column": 5,
                "end_line": 48,
                "end_column": 6,
                "signature": "private void StartCamera_Click(object sender, RoutedEventArgs e)",
                "xml_summary": null
              }]
            }
            """);
        var service = new StructuredMcpQueryServices(manager);

        var result = await service.SearchAsync(
            "app",
            "StartCamera_Click",
            null,
            null,
            0,
            25,
            default);

        result.Candidates.Should().ContainSingle()
            .Which.DisplayName.Should().Be("StartCamera_Click");
    }

    [Fact]
    public async Task Search_byFileSupportsKindFilteringAndPaging()
    {
        var manager = new FakeManager();
        manager.Enqueue("list_scopes", HealthyScope);
        manager.Enqueue("list_symbols_in_file", """
            {
              "file_path": "App/Service.cs",
              "symbols": [
                {
                  "symbol_id": 1,
                  "canonical_key": "csharp:T:App.Service",
                  "name": "Service",
                  "fqn": "App.Service",
                  "kind": "class",
                  "line": 2,
                  "column": 1,
                  "end_line": 30,
                  "end_column": 2,
                  "signature": null,
                  "xml_summary": null
                },
                {
                  "symbol_id": 2,
                  "canonical_key": "csharp:M:App.Service.Run",
                  "name": "Run",
                  "fqn": "App.Service.Run",
                  "kind": "method",
                  "line": 10,
                  "column": 3,
                  "end_line": 12,
                  "end_column": 4,
                  "signature": "void Run()",
                  "xml_summary": null
                },
                {
                  "symbol_id": 3,
                  "canonical_key": "csharp:M:App.Service.Stop",
                  "name": "Stop",
                  "fqn": "App.Service.Stop",
                  "kind": "method",
                  "line": 14,
                  "column": 3,
                  "end_line": 16,
                  "end_column": 4,
                  "signature": "void Stop()",
                  "xml_summary": null
                }
              ]
            }
            """);
        var service = new StructuredMcpQueryServices(manager);

        var result = await service.SearchAsync(
            "app",
            null,
            "Service.cs",
            "method",
            0,
            1,
            default);

        result.MatchMode.Should().Be("file");
        result.Candidates.Should().ContainSingle()
            .Which.DisplayName.Should().Be("Run");
        result.HasMore.Should().BeTrue();
        manager.Calls.Should().Equal(
            "list_scopes",
            "list_symbols_in_file");
    }

    [Fact]
    public async Task Path_mapsEvidenceBoundariesAndCompleteness()
    {
        var manager = new FakeManager();
        manager.Enqueue("trace_call_path", """
            {
              "from_query": "xaml:element:View.xaml#Run",
              "to_query": "csharp:M:App.Run",
              "profile": "execution",
              "detail": "detail",
              "destination_mode": "explicit",
              "terminal_definition": null,
              "edge_kind": null,
              "relations": ["binds-path"],
              "max_depth": 8,
              "max_paths": 10,
              "max_nodes": 1000,
              "scopes": [{
                "scope_id": "app",
                "paths": [{
                  "from": {
                    "symbol_id": 1,
                    "canonical_key": "xaml:element:View.xaml#Run",
                    "fqn": "App.View.Run",
                    "kind": "xaml-element",
                    "file_path": "App/View.xaml",
                    "line": 4,
                    "column": 5,
                    "end_line": 4,
                    "end_column": 20
                  },
                  "to": {
                    "symbol_id": 2,
                    "canonical_key": "csharp:M:App.Run",
                    "fqn": "App.Run",
                    "kind": "method",
                    "file_path": "App/Run.cs",
                    "line": 10,
                    "column": 3,
                    "end_line": 12,
                    "end_column": 4
                  },
                  "confidence": "semantic",
                  "hop_count": 1,
                  "hops": [{
                    "from": {
                      "symbol_id": 1,
                      "canonical_key": "xaml:element:View.xaml#Run",
                      "fqn": "App.View.Run",
                      "kind": "xaml-element",
                      "file_path": "App/View.xaml",
                      "line": 4,
                      "column": 5,
                      "end_line": 4,
                      "end_column": 20
                    },
                    "to": {
                      "symbol_id": 2,
                      "canonical_key": "csharp:M:App.Run",
                      "fqn": "App.Run",
                      "kind": "method",
                      "file_path": "App/Run.cs",
                      "line": 10,
                      "column": 3,
                      "end_line": 12,
                      "end_column": 4
                    },
                    "relation": "binds-path",
                    "confidence": "semantic",
                    "evidence": [{
                      "file_path": "App/View.xaml",
                      "start_line": 4,
                      "start_column": 5,
                      "end_line": 4,
                      "end_column": 20,
                      "confidence": "semantic",
                      "producer": "xaml-indexer",
                      "metadata": {"condition":"IsEnabled","future":1}
                    }],
                    "evidence_truncated": false
                  }]
                }],
                "truncated": false,
                "expanded_nodes": 2,
                "note": null,
                "execution_state": {
                  "status": "complete",
                  "partial": false,
                  "absence_authoritative": true,
                  "retained_last_good": false,
                  "projections": [{
                    "name": "scope",
                    "status": "ok",
                    "applicable": true,
                    "authoritative": true,
                    "retained_last_good": false,
                    "failure_count": 0
                  }],
                  "failures": []
                },
                "status": "ok",
                "path_search_executed": true,
                "ambiguous_role": null,
                "candidates": []
              }]
            }
            """);
        var service = new StructuredMcpQueryServices(manager);
        var query = new PathQueryDto(
            "app",
            new SymbolSelectorDto(
                "xaml:element:View.xaml#Run",
                null),
            new SymbolSelectorDto("csharp:M:App.Run", null),
            PathStrategyDto.Shortest,
            8,
            10,
            [],
            []);

        var result = await service.QueryCandidatesAsync(query, default);

        result.Paths.Should().ContainSingle();
        result.Paths[0].Steps.Should().HaveCount(2);
        var edge = result.Paths[0].Steps[1].IncomingEdge!;
        edge.Relation.Should().Be("binds-path");
        edge.Evidence.Should().ContainSingle();
        edge.Evidence[0].Producer.Should().Be("xaml-indexer");
        edge.Evidence[0].Condition.Should().Be("IsEnabled");
        result.Completeness.AbsenceAuthoritative.Should().BeTrue();
        result.Completeness.Truncated.Should().BeFalse();
    }

    [Fact]
    public async Task PathBreakpoint_mapsStructuredFrontierWithoutParsingNote()
    {
        var manager = new FakeManager();
        manager.Enqueue("trace_call_path", """
            {
              "scopes": [{
                "scope_id": "app",
                "paths": [],
                "truncated": true,
                "expanded_nodes": 5,
                "note": "prose may change",
                "last_resolved": {
                  "symbol_id": 2,
                  "canonical_key": "csharp:M:App.Middle",
                  "fqn": "App.Middle",
                  "kind": "method",
                  "file_path": "App/Middle.cs",
                  "line": 10,
                  "column": 3,
                  "end_line": 12,
                  "end_column": 4
                },
                "candidate_next_steps": [{
                  "symbol_id": 3,
                  "canonical_key": "csharp:M:App.Next",
                  "fqn": "App.Next",
                  "kind": "method",
                  "file_path": "App/Next.cs",
                  "line": 20,
                  "column": 3,
                  "end_line": 22,
                  "end_column": 4
                }],
                "execution_state": {
                  "status": "truncated",
                  "partial": true,
                  "absence_authoritative": false,
                  "retained_last_good": false,
                  "projections": [],
                  "failures": ["max_depth"]
                },
                "status": "ok",
                "path_search_executed": true,
                "ambiguous_role": null,
                "candidates": []
              }]
            }
            """);
        var service = new StructuredMcpQueryServices(manager);
        var query = new PathQueryDto(
            "app",
            new SymbolSelectorDto("csharp:M:App.Start", null),
            new SymbolSelectorDto("csharp:M:App.End", null),
            PathStrategyDto.Shortest,
            4,
            10,
            [],
            []);

        var result = await service.QueryCandidatesAsync(query, default);

        var breakpoint = result.Paths.Single().Breakpoint!;
        breakpoint.Reason.Should().Be(PathBreakpointReasonDto.Truncated);
        breakpoint.LastResolvedSymbol!.CanonicalKey.Should().Be(
            "csharp:M:App.Middle");
        breakpoint.CandidateNextSteps.Should().ContainSingle()
            .Which.CanonicalKey.Should().Be("csharp:M:App.Next");
        result.Completeness.AbsenceAuthoritative.Should().BeFalse();
    }

    [Fact]
    public async Task MissingRequiredField_isAProtocolFailure()
    {
        var manager = new FakeManager();
        manager.Enqueue("list_scopes", """{"scopes":[{"id":"app"}]}""");
        var service = new StructuredMcpQueryServices(manager);

        var action = () => service.ListAsync(default);

        var exception = await action.Should()
            .ThrowAsync<McpCallException>();
        exception.Which.Kind.Should().Be(McpFailureKind.Protocol);
    }

    [Fact]
    public async Task StructuredToolError_isClassifiedWithoutParsingProse()
    {
        var manager = new FakeManager();
        manager.EnqueueError(
            "list_scopes",
            """{"error":"bad_argument","message":"bad scope","future":true}""");
        var service = new StructuredMcpQueryServices(manager);

        var action = () => service.ListAsync(default);

        var exception = await action.Should()
            .ThrowAsync<McpCallException>();
        exception.Which.Kind.Should().Be(McpFailureKind.InvalidInput);
    }

    private const string HealthyScope = """
        {
          "default_scope": "app",
          "scopes": [{
            "id": "app",
            "name": "Application",
            "root": "C:/repo",
            "status": "ok",
            "status_message": null,
            "isolated": false,
            "last_indexed_at": "2026-07-26T04:00:00Z",
            "project_count": 1,
            "failed_projects": [],
            "failed_files": []
          }]
        }
        """;

    private sealed class FakeManager : IMcpClientManager
    {
        private readonly Dictionary<string, Queue<object>> _results = [];

        public List<string> Calls { get; } = [];

        public McpManagerSnapshot Snapshot => new(
            McpManagerState.Ready,
            "sourcegraph-mcp",
            "0.9.0",
            0,
            [],
            [],
            null);

        public void Enqueue(string tool, string json) =>
            Queue(tool).Enqueue(JsonDocument.Parse(json).RootElement.Clone());

        public void EnqueueError(string tool, string json) =>
            Queue(tool).Enqueue(new McpCallException(
                McpFailureKind.ToolError,
                "tool error",
                structuredError:
                    JsonDocument.Parse(json).RootElement.Clone()));

        public Task StartAsync(CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<McpRawToolResult> CallToolAsync(
            string toolName,
            IReadOnlyDictionary<string, object?> arguments,
            CancellationToken cancellationToken = default)
        {
            Calls.Add(toolName);
            var next = Queue(toolName).Dequeue();
            return next switch
            {
                JsonElement json => Task.FromResult(
                    new McpRawToolResult(false, json)),
                Exception exception => Task.FromException<McpRawToolResult>(
                    exception),
                _ => throw new InvalidOperationException(),
            };
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        private Queue<object> Queue(string tool)
        {
            if (!_results.TryGetValue(tool, out var queue))
            {
                queue = new Queue<object>();
                _results.Add(tool, queue);
            }
            return queue;
        }
    }
}
