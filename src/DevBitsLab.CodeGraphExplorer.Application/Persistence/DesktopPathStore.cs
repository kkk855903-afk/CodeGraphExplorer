using System.Globalization;
using System.Text;
using System.Text.Json;
using DevBitsLab.CodeGraphExplorer.Application.Services;
using DevBitsLab.CodeGraphExplorer.Contracts;
using Microsoft.Data.Sqlite;

namespace DevBitsLab.CodeGraphExplorer.Application.Persistence;

public interface IDesktopPathStore
{
    Task RecordQueryAsync(
        PathQueryDto query,
        string outcome,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<QueryHistoryEntryDto>> ListHistoryAsync(
        CancellationToken cancellationToken);

    Task ClearHistoryAsync(CancellationToken cancellationToken);

    Task<DesktopPrivacySettingsDto> GetPrivacyAsync(
        CancellationToken cancellationToken);

    Task<DesktopPrivacySettingsDto> SetPrivacyAsync(
        DesktopPrivacySettingsDto settings,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<SavedPathSummaryDto>> ListSavedAsync(
        CancellationToken cancellationToken);

    Task<SavedPathDto?> GetSavedAsync(
        string id,
        CancellationToken cancellationToken);

    Task<SavedPathDto> SaveAsync(
        SavePathRequestDto request,
        CancellationToken cancellationToken);

    Task<SavedPathDto?> UpdateAsync(
        string id,
        UpdateSavedPathRequestDto request,
        CancellationToken cancellationToken);

    Task<SavedPathDto?> CopyAsync(
        string id,
        CancellationToken cancellationToken);

    Task<bool> DeleteAsync(
        string id,
        CancellationToken cancellationToken);

    Task<SavedPathRevalidationDto?> RevalidateAsync(
        string id,
        bool confirmUpdate,
        CancellationToken cancellationToken);

    Task<MarkdownExportDto?> ExportAsync(
        string id,
        ExportSavedPathRequestDto request,
        CancellationToken cancellationToken);
}

public sealed class DesktopPathStore(
    string databasePath,
    IExecutionPathService pathService) : IDesktopPathStore, IDisposable
{
    private const int SchemaVersion = 1;
    private const int MaximumHistoryEntries = 200;
    private readonly SemaphoreSlim _initialization = new(1, 1);
    private readonly SemaphoreSlim _operations = new(1, 1);
    private readonly string _connectionString =
        CreateConnectionString(databasePath);
    private bool _initialized;

    public void Dispose()
    {
        using var connection = new SqliteConnection(_connectionString);
        SqliteConnection.ClearPool(connection);
        _initialization.Dispose();
        _operations.Dispose();
    }

    public async Task RecordQueryAsync(
        PathQueryDto query,
        string outcome,
        CancellationToken cancellationToken)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _operations.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var connection = await OpenAsync(cancellationToken)
                .ConfigureAwait(false);
            if (!await HistoryEnabledAsync(connection, cancellationToken)
                .ConfigureAwait(false))
            {
                return;
            }

            await using var command = connection.CreateCommand();
            command.CommandText =
                """
                INSERT INTO query_history(id, created_utc, query_json, outcome)
                VALUES ($id, $created, $query, $outcome);
                DELETE FROM query_history
                WHERE id NOT IN (
                    SELECT id FROM query_history
                    ORDER BY created_utc DESC LIMIT $limit);
                """;
            command.Parameters.AddWithValue("$id", NewId());
            command.Parameters.AddWithValue(
                "$created",
                DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue(
                "$query",
                JsonSerializer.Serialize(
                    query,
                    ContractJsonContext.Default.PathQueryDto));
            command.Parameters.AddWithValue("$outcome", Limit(outcome, 80));
            command.Parameters.AddWithValue("$limit", MaximumHistoryEntries);
            await command.ExecuteNonQueryAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _operations.Release();
        }
    }

    public async Task<IReadOnlyList<QueryHistoryEntryDto>> ListHistoryAsync(
        CancellationToken cancellationToken)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _operations.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var connection = await OpenAsync(cancellationToken)
                .ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText =
                """
                SELECT id, created_utc, query_json, outcome
                FROM query_history
                ORDER BY created_utc DESC;
                """;
            var items = new List<QueryHistoryEntryDto>();
            await using var reader = await command.ExecuteReaderAsync(
                cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                items.Add(new QueryHistoryEntryDto(
                    reader.GetString(0),
                    DateTimeOffset.Parse(
                        reader.GetString(1),
                        CultureInfo.InvariantCulture),
                    Deserialize<PathQueryDto>(
                        reader.GetString(2),
                        ContractJsonContext.Default.PathQueryDto),
                    reader.GetString(3)));
            }

            return items;
        }
        finally
        {
            _operations.Release();
        }
    }

    public Task ClearHistoryAsync(CancellationToken cancellationToken) =>
        ExecuteNonQueryAsync(
            "DELETE FROM query_history;",
            cancellationToken);

    public async Task<DesktopPrivacySettingsDto> GetPrivacyAsync(
        CancellationToken cancellationToken)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _operations.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var connection = await OpenAsync(cancellationToken)
                .ConfigureAwait(false);
            return new DesktopPrivacySettingsDto(
                await HistoryEnabledAsync(connection, cancellationToken)
                    .ConfigureAwait(false));
        }
        finally
        {
            _operations.Release();
        }
    }

    public async Task<DesktopPrivacySettingsDto> SetPrivacyAsync(
        DesktopPrivacySettingsDto settings,
        CancellationToken cancellationToken)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _operations.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var connection = await OpenAsync(cancellationToken)
                .ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText =
                """
                INSERT INTO settings(key, value) VALUES ('history_enabled', $value)
                ON CONFLICT(key) DO UPDATE SET value = excluded.value;
                """;
            command.Parameters.AddWithValue(
                "$value",
                settings.HistoryEnabled ? "1" : "0");
            await command.ExecuteNonQueryAsync(cancellationToken)
                .ConfigureAwait(false);
            return settings;
        }
        finally
        {
            _operations.Release();
        }
    }

    public async Task<IReadOnlyList<SavedPathSummaryDto>> ListSavedAsync(
        CancellationToken cancellationToken)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _operations.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var connection = await OpenAsync(cancellationToken)
                .ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText =
                """
                SELECT id, name, favorite, scope_id, index_version,
                       git_revision, validation_status, created_utc, updated_utc
                FROM saved_paths
                ORDER BY favorite DESC, updated_utc DESC;
                """;
            var items = new List<SavedPathSummaryDto>();
            await using var reader = await command.ExecuteReaderAsync(
                cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                items.Add(ReadSummary(reader));
            }

            return items;
        }
        finally
        {
            _operations.Release();
        }
    }

    public async Task<SavedPathDto?> GetSavedAsync(
        string id,
        CancellationToken cancellationToken)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _operations.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var connection = await OpenAsync(cancellationToken)
                .ConfigureAwait(false);
            return await ReadSavedAsync(connection, id, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _operations.Release();
        }
    }

    public async Task<SavedPathDto> SaveAsync(
        SavePathRequestDto request,
        CancellationToken cancellationToken)
    {
        Validate(request.Name, request.Notes, request.Layout);
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _operations.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var connection = await OpenAsync(cancellationToken)
                .ConfigureAwait(false);
            await using var transaction = await connection.BeginTransactionAsync(
                cancellationToken).ConfigureAwait(false);
            var id = NewId();
            var now = DateTimeOffset.UtcNow.ToString(
                "O",
                CultureInfo.InvariantCulture);
            await using (var command = connection.CreateCommand())
            {
                command.Transaction = (SqliteTransaction)transaction;
                command.CommandText =
                    """
                    INSERT INTO saved_paths(
                        id, name, favorite, scope_id, index_version,
                        git_revision, validation_status, query_json, path_json,
                        notes, layout_json, created_utc, updated_utc)
                    VALUES (
                        $id, $name, $favorite, $scope, $index,
                        $git, 'Unverified', $query, $path,
                        $notes, $layout, $created, $updated);
                    """;
                command.Parameters.AddWithValue("$id", id);
                command.Parameters.AddWithValue("$name", request.Name.Trim());
                command.Parameters.AddWithValue(
                    "$favorite",
                    request.Favorite ? 1 : 0);
                command.Parameters.AddWithValue(
                    "$scope",
                    request.Path.Query.ScopeId);
                command.Parameters.AddWithValue(
                    "$index",
                    DbValue(request.IndexVersion));
                command.Parameters.AddWithValue(
                    "$git",
                    DbValue(request.GitRevision));
                command.Parameters.AddWithValue(
                    "$query",
                    JsonSerializer.Serialize(
                        request.Path.Query,
                        ContractJsonContext.Default.PathQueryDto));
                command.Parameters.AddWithValue(
                    "$path",
                    JsonSerializer.Serialize(
                        request.Path,
                        ContractJsonContext.Default.PathResultDto));
                command.Parameters.AddWithValue("$notes", DbValue(request.Notes));
                command.Parameters.AddWithValue("$layout", DbValue(request.Layout));
                command.Parameters.AddWithValue("$created", now);
                command.Parameters.AddWithValue("$updated", now);
                await command.ExecuteNonQueryAsync(cancellationToken)
                    .ConfigureAwait(false);
            }

            await ReplaceManualRelationsAsync(
                connection,
                (SqliteTransaction)transaction,
                id,
                request.ManualRelations,
                cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return (await ReadSavedAsync(connection, id, cancellationToken)
                .ConfigureAwait(false))!;
        }
        finally
        {
            _operations.Release();
        }
    }

    public async Task<SavedPathDto?> UpdateAsync(
        string id,
        UpdateSavedPathRequestDto request,
        CancellationToken cancellationToken)
    {
        Validate(request.Name, request.Notes, request.Layout, nameOptional: true);
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _operations.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var connection = await OpenAsync(cancellationToken)
                .ConfigureAwait(false);
            await using var transaction = await connection.BeginTransactionAsync(
                cancellationToken).ConfigureAwait(false);
            await using (var command = connection.CreateCommand())
            {
                command.Transaction = (SqliteTransaction)transaction;
                command.CommandText =
                    """
                    UPDATE saved_paths SET
                        name = COALESCE($name, name),
                        notes = CASE WHEN $notes_set = 1 THEN $notes ELSE notes END,
                        layout_json = CASE
                            WHEN $layout_set = 1 THEN $layout ELSE layout_json END,
                        favorite = COALESCE($favorite, favorite),
                        updated_utc = $updated
                    WHERE id = $id;
                    """;
                command.Parameters.AddWithValue("$id", id);
                command.Parameters.AddWithValue("$name", DbValue(
                    request.Name?.Trim()));
                command.Parameters.AddWithValue(
                    "$notes_set",
                    request.Notes is null ? 0 : 1);
                command.Parameters.AddWithValue("$notes", DbValue(request.Notes));
                command.Parameters.AddWithValue(
                    "$layout_set",
                    request.Layout is null ? 0 : 1);
                command.Parameters.AddWithValue("$layout", DbValue(request.Layout));
                command.Parameters.AddWithValue(
                    "$favorite",
                    request.Favorite is null
                        ? DBNull.Value
                        : request.Favorite.Value ? 1 : 0);
                command.Parameters.AddWithValue(
                    "$updated",
                    DateTimeOffset.UtcNow.ToString(
                        "O",
                        CultureInfo.InvariantCulture));
                if (await command.ExecuteNonQueryAsync(cancellationToken)
                    .ConfigureAwait(false) == 0)
                {
                    await transaction.RollbackAsync(cancellationToken)
                        .ConfigureAwait(false);
                    return null;
                }
            }

            if (request.ManualRelations is not null)
            {
                await ReplaceManualRelationsAsync(
                    connection,
                    (SqliteTransaction)transaction,
                    id,
                    request.ManualRelations,
                    cancellationToken).ConfigureAwait(false);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return await ReadSavedAsync(connection, id, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _operations.Release();
        }
    }

    public async Task<SavedPathDto?> CopyAsync(
        string id,
        CancellationToken cancellationToken)
    {
        var source = await GetSavedAsync(id, cancellationToken)
            .ConfigureAwait(false);
        return source is null
            ? null
            : await SaveAsync(
                new SavePathRequestDto(
                    $"{source.Summary.Name} copy",
                    source.Path,
                    source.Summary.IndexVersion,
                    source.Summary.GitRevision,
                    source.Notes,
                    source.Layout,
                    false,
                    source.ManualRelations),
                cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> DeleteAsync(
        string id,
        CancellationToken cancellationToken)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _operations.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var connection = await OpenAsync(cancellationToken)
                .ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM saved_paths WHERE id = $id;";
            command.Parameters.AddWithValue("$id", id);
            return await command.ExecuteNonQueryAsync(cancellationToken)
                .ConfigureAwait(false) > 0;
        }
        finally
        {
            _operations.Release();
        }
    }

    public async Task<SavedPathRevalidationDto?> RevalidateAsync(
        string id,
        bool confirmUpdate,
        CancellationToken cancellationToken)
    {
        var saved = await GetSavedAsync(id, cancellationToken)
            .ConfigureAwait(false);
        if (saved is null)
        {
            return null;
        }

        PathResultDto? current = null;
        SavedPathValidationStatusDto status;
        IReadOnlyList<string> missing;
        IReadOnlyList<string> added;
        try
        {
            current = await pathService.QueryAsync(
                saved.Path.Query,
                cancellationToken).ConfigureAwait(false);
            var oldKeys = CanonicalKeys(saved.Path);
            var currentKeys = CanonicalKeys(current);
            missing = oldKeys.Except(currentKeys, StringComparer.Ordinal).ToArray();
            added = currentKeys.Except(oldKeys, StringComparer.Ordinal).ToArray();
            status = current.Paths.Count == 0
                ? SavedPathValidationStatusDto.Unverifiable
                : missing.Count > 0
                    ? SavedPathValidationStatusDto.PartiallyInvalid
                    : oldKeys.SequenceEqual(currentKeys, StringComparer.Ordinal)
                        ? SavedPathValidationStatusDto.Valid
                        : SavedPathValidationStatusDto.Changed;
        }
        catch (Exception exception)
            when (exception is not OperationCanceledException)
        {
            status = SavedPathValidationStatusDto.Unverifiable;
            missing = CanonicalKeys(saved.Path);
            added = [];
        }

        await UpdateValidationAsync(
            id,
            status,
            confirmUpdate ? current : null,
            cancellationToken).ConfigureAwait(false);
        return new SavedPathRevalidationDto(
            status,
            missing,
            added,
            confirmUpdate && current is not null,
            current);
    }

    public async Task<MarkdownExportDto?> ExportAsync(
        string id,
        ExportSavedPathRequestDto request,
        CancellationToken cancellationToken)
    {
        var saved = await GetSavedAsync(id, cancellationToken)
            .ConfigureAwait(false);
        if (saved is null)
        {
            return null;
        }

        var builder = new StringBuilder()
            .Append("# ").AppendLine(saved.Summary.Name)
            .AppendLine()
            .Append("- Scope: `").Append(saved.Summary.ScopeId)
            .AppendLine("`")
            .Append("- Validation: ").AppendLine(
                saved.Summary.ValidationStatus.ToString())
            .Append("- Strategy: ").AppendLine(
                saved.Path.Query.Strategy.ToString())
            .Append("- Completeness: ").AppendLine(
                saved.Path.Completeness.Status);
        if (saved.Summary.GitRevision is { Length: > 0 } revision)
        {
            builder.Append("- Git revision: `").Append(revision)
                .AppendLine("`");
        }

        if (saved.Notes is { Length: > 0 } notes)
        {
            builder.AppendLine().AppendLine("## Notes")
                .AppendLine().AppendLine(notes);
        }

        builder.AppendLine().AppendLine("## Path");
        foreach (var step in saved.Path.Paths.FirstOrDefault()?.Steps ?? [])
        {
            builder.AppendLine()
                .Append(Number(step.Index) + 1).Append(". **")
                .Append(step.Symbol.DisplayName).Append("** — ")
                .Append(step.IncomingEdge?.Relation ?? "entry")
                .Append(" · ").Append(step.IncomingEdge?.Confidence ?? EvidenceConfidenceDto.Exact)
                .Append(" · boundary: ").Append(step.Boundary)
                .AppendLine();
            builder.Append("   - Canonical key: `")
                .Append(step.Symbol.CanonicalKey).AppendLine("`");
            builder.Append("   - Location: `")
                .Append(request.IncludeSensitivePaths
                    ? step.Symbol.Definition.FilePath
                    : $"[redacted]/{Path.GetFileName(step.Symbol.Definition.FilePath)}")
                .Append(':').Append(step.Symbol.Definition.StartLine)
                .AppendLine("`");
            if (step.CollapsedNodeCount > 0)
            {
                builder.Append("   - Compressed: ")
                    .Append(step.CollapsedNodeCount).Append(" (")
                    .Append(step.CompressionReason).AppendLine(")");
            }

            if (request.IncludeEvidence)
            {
                foreach (var evidence in step.Evidence)
                {
                    builder.Append("   - Evidence: ")
                        .Append(evidence.Confidence).Append(" from ")
                        .Append(evidence.Producer).Append(" at lines ")
                        .Append(evidence.Range.StartLine).Append('-')
                        .Append(evidence.Range.EndLine).AppendLine();
                }
            }
        }

        var breakpoint = saved.Path.Paths.FirstOrDefault()?.Breakpoint;
        if (breakpoint is not null)
        {
            builder.AppendLine().AppendLine("## Breakpoint")
                .AppendLine()
                .Append("- Reason: ").AppendLine(breakpoint.Reason.ToString())
                .Append("- Detail: ").AppendLine(breakpoint.Message);
        }

        if (saved.ManualRelations.Count > 0)
        {
            builder.AppendLine().AppendLine("## Manual metadata")
                .AppendLine()
                .AppendLine(
                    "> These user-authored relations are not automatic graph facts.");
            foreach (var relation in saved.ManualRelations)
            {
                builder.Append("- `").Append(relation.FromCanonicalKey)
                    .Append("` → `").Append(relation.ToCanonicalKey)
                    .Append("`: ").AppendLine(relation.Label);
            }
        }

        return new MarkdownExportDto(
            $"{Slug(saved.Summary.Name)}.md",
            builder.ToString());
    }

    private async Task UpdateValidationAsync(
        string id,
        SavedPathValidationStatusDto status,
        PathResultDto? replacement,
        CancellationToken cancellationToken)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _operations.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var connection = await OpenAsync(cancellationToken)
                .ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText =
                """
                UPDATE saved_paths SET
                    validation_status = $status,
                    path_json = COALESCE($path, path_json),
                    query_json = COALESCE($query, query_json),
                    updated_utc = $updated
                WHERE id = $id;
                """;
            command.Parameters.AddWithValue("$id", id);
            command.Parameters.AddWithValue("$status", status.ToString());
            command.Parameters.AddWithValue(
                "$path",
                replacement is null
                    ? DBNull.Value
                    : JsonSerializer.Serialize(
                        replacement,
                        ContractJsonContext.Default.PathResultDto));
            command.Parameters.AddWithValue(
                "$query",
                replacement is null
                    ? DBNull.Value
                    : JsonSerializer.Serialize(
                        replacement.Query,
                        ContractJsonContext.Default.PathQueryDto));
            command.Parameters.AddWithValue(
                "$updated",
                DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            await command.ExecuteNonQueryAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _operations.Release();
        }
    }

    private async Task ExecuteNonQueryAsync(
        string sql,
        CancellationToken cancellationToken)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _operations.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var connection = await OpenAsync(cancellationToken)
                .ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _operations.Release();
        }
    }

    private async Task EnsureInitializedAsync(
        CancellationToken cancellationToken)
    {
        if (_initialized)
        {
            return;
        }

        await _initialization.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_initialized)
            {
                return;
            }

            var fullPath = Path.GetFullPath(databasePath);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            await using var connection = await OpenAsync(cancellationToken)
                .ConfigureAwait(false);
            await using var versionCommand = connection.CreateCommand();
            versionCommand.CommandText = "PRAGMA user_version;";
            var version = Convert.ToInt32(
                await versionCommand.ExecuteScalarAsync(cancellationToken)
                    .ConfigureAwait(false),
                CultureInfo.InvariantCulture);
            if (version > SchemaVersion)
            {
                throw new InvalidOperationException(
                    $"Application database schema {version} is newer than supported schema {SchemaVersion}.");
            }

            if (version < 1)
            {
                await using var transaction =
                    await connection.BeginTransactionAsync(cancellationToken)
                        .ConfigureAwait(false);
                try
                {
                    await using var command = connection.CreateCommand();
                    command.Transaction = (SqliteTransaction)transaction;
                    command.CommandText =
                        """
                        CREATE TABLE settings(
                            key TEXT PRIMARY KEY,
                            value TEXT NOT NULL);
                        INSERT INTO settings(key, value)
                        VALUES ('history_enabled', '1');
                        CREATE TABLE query_history(
                            id TEXT PRIMARY KEY,
                            created_utc TEXT NOT NULL,
                            query_json TEXT NOT NULL,
                            outcome TEXT NOT NULL);
                        CREATE INDEX query_history_created
                            ON query_history(created_utc DESC);
                        CREATE TABLE saved_paths(
                            id TEXT PRIMARY KEY,
                            name TEXT NOT NULL,
                            favorite INTEGER NOT NULL,
                            scope_id TEXT NOT NULL,
                            index_version TEXT NULL,
                            git_revision TEXT NULL,
                            validation_status TEXT NOT NULL,
                            query_json TEXT NOT NULL,
                            path_json TEXT NOT NULL,
                            notes TEXT NULL,
                            layout_json TEXT NULL,
                            created_utc TEXT NOT NULL,
                            updated_utc TEXT NOT NULL);
                        CREATE TABLE saved_path_manual_relations(
                            id INTEGER PRIMARY KEY AUTOINCREMENT,
                            path_id TEXT NOT NULL REFERENCES saved_paths(id)
                                ON DELETE CASCADE,
                            from_key TEXT NOT NULL,
                            to_key TEXT NOT NULL,
                            label TEXT NOT NULL);
                        PRAGMA user_version = 1;
                        """;
                    await command.ExecuteNonQueryAsync(cancellationToken)
                        .ConfigureAwait(false);
                    await transaction.CommitAsync(cancellationToken)
                        .ConfigureAwait(false);
                }
                catch
                {
                    await transaction.RollbackAsync(cancellationToken)
                        .ConfigureAwait(false);
                    throw;
                }
            }

            _initialized = true;
        }
        finally
        {
            _initialization.Release();
        }
    }

    private async Task<SqliteConnection> OpenAsync(
        CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText =
            "PRAGMA busy_timeout=5000; PRAGMA journal_mode=WAL;";
        await command.ExecuteNonQueryAsync(cancellationToken)
            .ConfigureAwait(false);
        return connection;
    }

    private static string CreateConnectionString(string path) =>
        new SqliteConnectionStringBuilder
        {
            DataSource = Path.GetFullPath(path),
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            ForeignKeys = true,
            Pooling = true,
        }.ConnectionString;

    private static async Task<bool> HistoryEnabledAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT value FROM settings WHERE key = 'history_enabled';";
        return (string?)await command.ExecuteScalarAsync(cancellationToken)
            .ConfigureAwait(false) != "0";
    }

    private static async Task<SavedPathDto?> ReadSavedAsync(
        SqliteConnection connection,
        string id,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT id, name, favorite, scope_id, index_version,
                   git_revision, validation_status, created_utc, updated_utc,
                   path_json, notes, layout_json
            FROM saved_paths WHERE id = $id;
            """;
        command.Parameters.AddWithValue("$id", id);
        await using var reader = await command.ExecuteReaderAsync(
            cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var summary = ReadSummary(reader);
        var path = Deserialize<PathResultDto>(
            reader.GetString(9),
            ContractJsonContext.Default.PathResultDto);
        var notes = reader.IsDBNull(10) ? null : reader.GetString(10);
        var layout = reader.IsDBNull(11) ? null : reader.GetString(11);
        await reader.DisposeAsync().ConfigureAwait(false);

        await using var manual = connection.CreateCommand();
        manual.CommandText =
            """
            SELECT from_key, to_key, label
            FROM saved_path_manual_relations
            WHERE path_id = $id ORDER BY id;
            """;
        manual.Parameters.AddWithValue("$id", id);
        var relations = new List<ManualRelationDto>();
        await using var manualReader = await manual.ExecuteReaderAsync(
            cancellationToken).ConfigureAwait(false);
        while (await manualReader.ReadAsync(cancellationToken)
            .ConfigureAwait(false))
        {
            relations.Add(new ManualRelationDto(
                manualReader.GetString(0),
                manualReader.GetString(1),
                manualReader.GetString(2)));
        }

        return new SavedPathDto(summary, path, notes, layout, relations);
    }

    private static SavedPathSummaryDto ReadSummary(SqliteDataReader reader) =>
        new(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetInt64(2) != 0,
            reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetString(4),
            reader.IsDBNull(5) ? null : reader.GetString(5),
            Enum.Parse<SavedPathValidationStatusDto>(reader.GetString(6)),
            DateTimeOffset.Parse(
                reader.GetString(7),
                CultureInfo.InvariantCulture),
            DateTimeOffset.Parse(
                reader.GetString(8),
                CultureInfo.InvariantCulture));

    private static async Task ReplaceManualRelationsAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string id,
        IReadOnlyList<ManualRelationDto> relations,
        CancellationToken cancellationToken)
    {
        if (relations.Count > 100)
        {
            throw new ArgumentException(
                "A saved path cannot contain more than 100 manual relations.");
        }

        await using (var delete = connection.CreateCommand())
        {
            delete.Transaction = transaction;
            delete.CommandText =
                "DELETE FROM saved_path_manual_relations WHERE path_id = $id;";
            delete.Parameters.AddWithValue("$id", id);
            await delete.ExecuteNonQueryAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        foreach (var relation in relations)
        {
            if (string.IsNullOrWhiteSpace(relation.FromCanonicalKey)
                || string.IsNullOrWhiteSpace(relation.ToCanonicalKey)
                || string.IsNullOrWhiteSpace(relation.Label))
            {
                throw new ArgumentException(
                    "Manual relation keys and labels are required.");
            }

            await using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText =
                """
                INSERT INTO saved_path_manual_relations(
                    path_id, from_key, to_key, label)
                VALUES ($id, $from, $to, $label);
                """;
            insert.Parameters.AddWithValue("$id", id);
            insert.Parameters.AddWithValue(
                "$from",
                Limit(relation.FromCanonicalKey, 2000));
            insert.Parameters.AddWithValue(
                "$to",
                Limit(relation.ToCanonicalKey, 2000));
            insert.Parameters.AddWithValue(
                "$label",
                Limit(relation.Label, 500));
            await insert.ExecuteNonQueryAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private static string[] CanonicalKeys(PathResultDto path) =>
        path.Paths.FirstOrDefault()?.Steps
            .SelectMany(step =>
                step.CollapsedSteps.Select(item => (
                    Index: item.OriginalIndex,
                    Key: item.Symbol.CanonicalKey))
                .Append((
                    Index: step.Index,
                    Key: step.Symbol.CanonicalKey)))
            .OrderBy(item => item.Index)
            .Select(item => item.Key)
            .ToArray()
        ?? [];

    private static T Deserialize<T>(
        string json,
        System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo) =>
        JsonSerializer.Deserialize(json, typeInfo)
        ?? throw new InvalidDataException(
            "Application database contains an invalid serialized record.");

    private static void Validate(
        string? name,
        string? notes,
        string? layout,
        bool nameOptional = false)
    {
        if (!nameOptional && string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Saved path name is required.");
        }

        if (name is { Length: > 120 })
        {
            throw new ArgumentException(
                "Saved path name cannot exceed 120 characters.");
        }

        if (notes is { Length: > 20_000 })
        {
            throw new ArgumentException(
                "Saved path notes cannot exceed 20,000 characters.");
        }

        if (layout is { Length: > 100_000 })
        {
            throw new ArgumentException(
                "Saved path layout cannot exceed 100,000 characters.");
        }
    }

    private static object DbValue(string? value) =>
        value is null ? DBNull.Value : value;

    private static string NewId() =>
        Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);

    private static string Limit(string value, int length) =>
        value.Length <= length ? value : value[..length];

    private static int Number(int value) => value;

    private static string Slug(string value)
    {
        var chars = value
            .Where(character => char.IsLetterOrDigit(character)
                || character is '-' or '_')
            .Take(60)
            .ToArray();
        return chars.Length == 0 ? "saved-path" : new string(chars);
    }
}
