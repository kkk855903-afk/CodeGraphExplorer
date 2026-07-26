using DevBitsLab.CodeGraphExplorer.Application.Persistence;
using DevBitsLab.CodeGraphExplorer.Application.Services;
using DevBitsLab.CodeGraphExplorer.Contracts;
using FluentAssertions;
using Microsoft.Data.Sqlite;

namespace DevBitsLab.CodeGraphExplorer.Application.Tests.Persistence;

public sealed class DesktopPathStoreTests : IDisposable
{
    private readonly string _root = Path.Join(
        Path.GetTempPath(),
        $"desktop-path-store-{Guid.NewGuid():N}");

    [Fact]
    public async Task SavedPath_survivesRestart_andKeepsManualMetadataSeparate()
    {
        var database = Path.Join(_root, "app.db");
        var path = Result("a", "b");
        var first = new DesktopPathStore(
            database,
            new StubPathService(path));
        var saved = await first.SaveAsync(
            new SavePathRequestDto(
                "Native flow",
                path,
                "index-1",
                "deadbeef",
                "Review before release.",
                """{"zoom":0.8}""",
                true,
                [new ManualRelationDto("a", "b", "investigate")]),
            CancellationToken.None);

        var restarted = new DesktopPathStore(
            database,
            new StubPathService(path));
        var restored = await restarted.GetSavedAsync(
            saved.Summary.Id,
            CancellationToken.None);
        var export = await restarted.ExportAsync(
            saved.Summary.Id,
            new ExportSavedPathRequestDto(
                IncludeEvidence: false,
                IncludeSensitivePaths: false),
            CancellationToken.None);

        restored.Should().NotBeNull();
        restored!.Summary.Favorite.Should().BeTrue();
        restored.ManualRelations.Should().ContainSingle()
            .Which.Label.Should().Be("investigate");
        restored.Path.Paths[0].Steps.Should().OnlyContain(
            step => step.IncomingEdge == null
                || !step.IncomingEdge.Manual);
        export!.Content.Should().Contain("user-authored relations")
            .And.Contain("[redacted]/File0.cs")
            .And.NotContain("src/private");
    }

    [Fact]
    public async Task DisablingHistory_preventsNewQueries_andClearRemovesOld()
    {
        var store = new DesktopPathStore(
            Path.Join(_root, "privacy.db"),
            new StubPathService(Result("a", "b")));
        var token = CancellationToken.None;
        await store.RecordQueryAsync(Query(), "first", token);
        await store.SetPrivacyAsync(
            new DesktopPrivacySettingsDto(false),
            token);
        await store.RecordQueryAsync(Query(), "must-not-persist", token);

        var history = await store.ListHistoryAsync(token);
        history.Should().ContainSingle()
            .Which.Outcome.Should().Be("first");

        await store.ClearHistoryAsync(token);
        (await store.ListHistoryAsync(token)).Should().BeEmpty();
    }

    [Fact]
    public async Task Revalidation_reportsChanges_andOnlyUpdatesWhenConfirmed()
    {
        var token = CancellationToken.None;
        var oldPath = Result("a", "b");
        var newPath = Result("a", "c");
        var store = new DesktopPathStore(
            Path.Join(_root, "revalidate.db"),
            new StubPathService(newPath));
        var saved = await store.SaveAsync(
            new SavePathRequestDto(
                "Changing path",
                oldPath,
                null,
                null,
                null,
                null,
                false,
                []),
            token);

        var preview = await store.RevalidateAsync(
            saved.Summary.Id,
            confirmUpdate: false,
            token);
        var unchanged = await store.GetSavedAsync(saved.Summary.Id, token);
        var confirmed = await store.RevalidateAsync(
            saved.Summary.Id,
            confirmUpdate: true,
            token);
        var updated = await store.GetSavedAsync(saved.Summary.Id, token);

        preview!.Status.Should().Be(
            SavedPathValidationStatusDto.PartiallyInvalid);
        preview.MissingCanonicalKeys.Should().Contain("b");
        unchanged!.Path.Paths[0].Steps.Select(step =>
            step.Symbol.CanonicalKey).Should().Contain("b");
        confirmed!.SnapshotUpdated.Should().BeTrue();
        updated!.Path.Paths[0].Steps.Select(step =>
            step.Symbol.CanonicalKey).Should().Contain("c");
    }

    [Fact]
    public async Task NewerSchema_failsClosed_withoutDowngrading()
    {
        Directory.CreateDirectory(_root);
        var database = Path.Join(_root, "future.db");
        await using (var connection = new SqliteConnection(
            $"Data Source={database}"))
        {
            await connection.OpenAsync(CancellationToken.None);
            await using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version = 99;";
            await command.ExecuteNonQueryAsync(
                CancellationToken.None);
        }

        var store = new DesktopPathStore(
            database,
            new StubPathService(Result("a", "b")));
        var action = () => store.GetPrivacyAsync(
            CancellationToken.None);

        await action.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*newer than supported*");
        await using var verify = new SqliteConnection($"Data Source={database}");
        await verify.OpenAsync(CancellationToken.None);
        await using var version = verify.CreateCommand();
        version.CommandText = "PRAGMA user_version;";
        Convert.ToInt32(await version.ExecuteScalarAsync(
            CancellationToken.None)).Should().Be(99);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static PathQueryDto Query() =>
        new(
            "default",
            new SymbolSelectorDto("a", null),
            new SymbolSelectorDto("b", null),
            PathStrategyDto.KeyBoundaries,
            8,
            10,
            [],
            []);

    private static PathResultDto Result(params string[] keys)
    {
        var steps = keys.Select((key, index) =>
            new PathStepDto(
                index,
                new SymbolDto(
                    key,
                    key.ToUpperInvariant(),
                    $"Example.{key}",
                    "method",
                    "csharp",
                    "default",
                    "Example",
                    $"void {key}()",
                    new SourceRangeDto(
                        $"src/private/File{index}.cs",
                        index + 1,
                        1,
                        index + 1,
                        10)),
                index == 0
                    ? null
                    : new EdgeDto(
                        keys[index - 1],
                        key,
                        "calls",
                        EvidenceConfidenceDto.Exact,
                        BoundaryKindDto.None,
                        Manual: false,
                        []),
                index == 0 ? "entry" : "application",
                index == 0
                    ? PathNodeRoleDto.Entry
                    : PathNodeRoleDto.Application,
                BoundaryKindDto.None,
                0,
                PathCompressionReasonDto.None,
                [],
                []))
            .ToArray();
        return new PathResultDto(
            "query",
            Query(),
            [new PathCandidateDto(
                "candidate",
                1,
                new PathScoreDto(1, []),
                steps,
                null)],
            null,
            new CompletenessDto(
                "complete",
                false,
                false,
                true,
                false,
                [],
                []));
    }

    private sealed class StubPathService(PathResultDto result)
        : IExecutionPathService
    {
        public Task<PathResultDto> QueryAsync(
            PathQueryDto query,
            CancellationToken cancellationToken) =>
            Task.FromResult(result with { Query = query });

        public async IAsyncEnumerable<PathProgressEventDto> QueryProgressAsync(
            PathQueryDto query,
            [System.Runtime.CompilerServices.EnumeratorCancellation]
            CancellationToken cancellationToken)
        {
            await Task.CompletedTask;
            yield break;
        }
    }
}
