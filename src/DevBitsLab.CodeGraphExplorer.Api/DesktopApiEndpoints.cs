using System.Runtime.InteropServices;
using System.Text.Json;
using DevBitsLab.CodeGraphExplorer.Application.Mcp;
using DevBitsLab.CodeGraphExplorer.Application.Diagnostics;
using DevBitsLab.CodeGraphExplorer.Application.Persistence;
using DevBitsLab.CodeGraphExplorer.Application.Services;
using DevBitsLab.CodeGraphExplorer.Contracts;

namespace DevBitsLab.CodeGraphExplorer.Api;

internal static class DesktopApiEndpoints
{
    public static IEndpointRouteBuilder MapDesktopApiV1(
        this IEndpointRouteBuilder endpoints)
    {
        var api = endpoints.MapGroup(ApiVersions.RoutePrefix)
            .WithTags("Desktop API v1");

        api.MapGet("/meta", GetMeta)
            .WithName("GetApplicationMetadata")
            .Produces<AppInfoDto>();

        api.MapGet("/health/mcp", GetHealth)
            .WithName("GetMcpHealth")
            .Produces<McpHealthDto>()
            .ProducesMcpProblems();

        api.MapGet("/scopes", ListScopes)
            .WithName("ListScopes")
            .Produces<IReadOnlyList<ScopeStatusDto>>()
            .ProducesMcpProblems();

        api.MapGet("/symbols/search", SearchSymbols)
            .WithName("SearchSymbols")
            .Produces<SymbolSearchResultDto>()
            .ProducesMcpProblems();

        api.MapPost("/source", ReadSource)
            .WithName("ReadSourceSegment")
            .Accepts<SourceSegmentRequestDto>("application/json")
            .Produces<SourceSegmentDto>()
            .Produces<ProblemDetailsDto>(
                StatusCodes.Status400BadRequest,
                "application/problem+json")
            .Produces<ProblemDetailsDto>(
                StatusCodes.Status403Forbidden,
                "application/problem+json")
            .Produces<ProblemDetailsDto>(
                StatusCodes.Status404NotFound,
                "application/problem+json")
            .Produces<ProblemDetailsDto>(
                StatusCodes.Status409Conflict,
                "application/problem+json")
            .Produces<ProblemDetailsDto>(
                StatusCodes.Status413PayloadTooLarge,
                "application/problem+json");

        api.MapPost("/paths", StartPath)
            .WithName("StartPathQuery")
            .Accepts<PathQueryDto>("application/json")
            .Produces<PathResultDto>()
            .ProducesMcpProblems();

        api.MapPost("/path-sessions", StartPathSession)
            .WithName("StartPathSession")
            .Accepts<PathQueryDto>("application/json")
            .Produces<PathSessionDto>(StatusCodes.Status202Accepted)
            .ProducesMcpProblems();

        api.MapGet("/paths/{queryId}/events", StreamPathProgress)
            .WithName("StreamPathProgress")
            .Produces<PathProgressEventDto>(
                StatusCodes.Status200OK,
                "text/event-stream")
            .Produces<ProblemDetailsDto>(StatusCodes.Status404NotFound);

        api.MapDelete("/paths/{queryId}", CancelPathSession)
            .WithName("CancelPathSession")
            .Produces(StatusCodes.Status202Accepted)
            .Produces<ProblemDetailsDto>(StatusCodes.Status404NotFound);

        api.MapGet("/history", ListHistory)
            .WithName("ListQueryHistory")
            .Produces<IReadOnlyList<QueryHistoryEntryDto>>();
        api.MapDelete("/history", ClearHistory)
            .WithName("ClearQueryHistory")
            .Produces(StatusCodes.Status204NoContent);
        api.MapGet("/privacy", GetPrivacy)
            .WithName("GetDesktopPrivacy")
            .Produces<DesktopPrivacySettingsDto>();
        api.MapPut("/privacy", SetPrivacy)
            .WithName("SetDesktopPrivacy")
            .Accepts<DesktopPrivacySettingsDto>("application/json")
            .Produces<DesktopPrivacySettingsDto>();
        api.MapGet("/diagnostics/metrics", GetMetrics)
            .WithName("GetDesktopMetrics")
            .Produces<DesktopMetricsDto>();

        api.MapGet("/saved-paths", ListSavedPaths)
            .WithName("ListSavedPaths")
            .Produces<IReadOnlyList<SavedPathSummaryDto>>();
        api.MapPost("/saved-paths", SavePath)
            .WithName("SavePath")
            .Accepts<SavePathRequestDto>("application/json")
            .Produces<SavedPathDto>(StatusCodes.Status201Created);
        api.MapGet("/saved-paths/{id}", GetSavedPath)
            .WithName("GetSavedPath")
            .Produces<SavedPathDto>()
            .Produces(StatusCodes.Status404NotFound);
        api.MapPatch("/saved-paths/{id}", UpdateSavedPath)
            .WithName("UpdateSavedPath")
            .Accepts<UpdateSavedPathRequestDto>("application/json")
            .Produces<SavedPathDto>()
            .Produces(StatusCodes.Status404NotFound);
        api.MapPost("/saved-paths/{id}/copy", CopySavedPath)
            .WithName("CopySavedPath")
            .Produces<SavedPathDto>(StatusCodes.Status201Created)
            .Produces(StatusCodes.Status404NotFound);
        api.MapPost("/saved-paths/{id}/revalidate", RevalidateSavedPath)
            .WithName("RevalidateSavedPath")
            .Accepts<RevalidateSavedPathRequestDto>("application/json")
            .Produces<SavedPathRevalidationDto>()
            .Produces(StatusCodes.Status404NotFound);
        api.MapPost("/saved-paths/{id}/export", ExportSavedPath)
            .WithName("ExportSavedPath")
            .Accepts<ExportSavedPathRequestDto>("application/json")
            .Produces<MarkdownExportDto>()
            .Produces(StatusCodes.Status404NotFound);
        api.MapDelete("/saved-paths/{id}", DeleteSavedPath)
            .WithName("DeleteSavedPath")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status404NotFound);

        return endpoints;
    }

    private static AppInfoDto GetMeta() =>
        new(
            ApiVersions.V1,
            typeof(Program).Assembly.GetName().Version?.ToString()
                ?? "0.0.0",
            RuntimeInformation.FrameworkDescription,
            RuntimeInformation.OSDescription);

    private static async Task<IResult> GetHealth(
        IMcpHealthService service,
        HttpContext context,
        CancellationToken cancellationToken) =>
        await ExecuteAsync(
            () => service.GetAsync(cancellationToken),
            context).ConfigureAwait(false);

    private static async Task<IResult> ListScopes(
        IScopeQueryService service,
        HttpContext context,
        CancellationToken cancellationToken) =>
        await ExecuteAsync(
            () => service.ListAsync(cancellationToken),
            context).ConfigureAwait(false);

    private static async Task<IResult> SearchSymbols(
        string scopeId,
        string? query,
        string? fileHint,
        string? kind,
        int? offset,
        int? limit,
        ISymbolSearchService service,
        HttpContext context,
        CancellationToken cancellationToken) =>
        await ExecuteAsync(
            () => service.SearchAsync(
                scopeId,
                query,
                fileHint,
                kind,
                offset ?? 0,
                limit ?? 25,
                cancellationToken),
            context).ConfigureAwait(false);

    private static async Task<IResult> StartPath(
        PathQueryDto query,
        IExecutionPathService service,
        IDesktopPathStore store,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        await store.RecordQueryAsync(
            query,
            "synchronous",
            cancellationToken).ConfigureAwait(false);
        return await ExecuteAsync(
            () => service.QueryAsync(query, cancellationToken),
            context).ConfigureAwait(false);
    }

    private static async Task<IResult> ReadSource(
        SourceSegmentRequestDto request,
        ISourceFileService service,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        try
        {
            return Results.Ok(await service.ReadAsync(
                request.ScopeId,
                request.FilePath,
                request.StartLine,
                request.EndLine,
                cancellationToken).ConfigureAwait(false));
        }
        catch (SourceAccessException exception)
        {
            var status = exception.Kind switch
            {
                SourceAccessFailureKind.InvalidInput =>
                    StatusCodes.Status400BadRequest,
                SourceAccessFailureKind.ScopeNotFound =>
                    StatusCodes.Status404NotFound,
                SourceAccessFailureKind.Forbidden =>
                    StatusCodes.Status403Forbidden,
                SourceAccessFailureKind.NotFound =>
                    StatusCodes.Status404NotFound,
                SourceAccessFailureKind.TooLarge =>
                    StatusCodes.Status413PayloadTooLarge,
                SourceAccessFailureKind.ChangedDuringRead =>
                    StatusCodes.Status409Conflict,
                _ => StatusCodes.Status403Forbidden,
            };
            return Results.Json(
                Problem(
                    context,
                    status,
                    $"source.{exception.Kind.ToString().ToLowerInvariant()}",
                    exception.Message),
                statusCode: status,
                contentType: "application/problem+json",
                jsonTypeInfo: ContractJsonContext.Default.ProblemDetailsDto);
        }
    }

    private static async Task<IResult> StartPathSession(
        PathQueryDto query,
        PathQuerySessionStore sessions,
        IDesktopPathStore store,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        try
        {
            await store.RecordQueryAsync(
                query,
                "streaming",
                cancellationToken).ConfigureAwait(false);
            var session = sessions.Start(query);
            return Results.Accepted(session.EventsUrl, session);
        }
        catch (InvalidOperationException exception)
        {
            return Results.Json(
                Problem(
                    context,
                    StatusCodes.Status429TooManyRequests,
                    "path.capacity",
                    exception.Message),
                statusCode: StatusCodes.Status429TooManyRequests,
                contentType: "application/problem+json",
                jsonTypeInfo: ContractJsonContext.Default.ProblemDetailsDto);
        }
    }

    private static async Task StreamPathProgress(
        string queryId,
        long? after,
        PathQuerySessionStore sessions,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        if (!sessions.Contains(queryId))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            await context.Response.WriteAsJsonAsync(
                Problem(
                    context,
                    StatusCodes.Status404NotFound,
                    "path.session_not_found",
                    "The path query session does not exist."),
                ContractJsonContext.Default.ProblemDetailsDto,
                cancellationToken: cancellationToken);
            return;
        }

        var afterSequence = after ?? ParseLastEventId(context.Request);
        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = "text/event-stream";
        context.Response.Headers.CacheControl = "no-cache, no-store";
        context.Response.Headers["X-Accel-Buffering"] = "no";
        await foreach (var item in sessions.ReadAsync(
            queryId,
            afterSequence,
            cancellationToken).ConfigureAwait(false))
        {
            await context.Response.WriteAsync(
                $"id: {item.Sequence}\r\nevent: {item.Kind.ToString().ToLowerInvariant()}\r\ndata: ",
                cancellationToken);
            await JsonSerializer.SerializeAsync(
                context.Response.Body,
                item,
                ContractJsonContext.Default.PathProgressEventDto,
                cancellationToken);
            await context.Response.WriteAsync(
                "\r\n\r\n",
                cancellationToken);
            await context.Response.Body.FlushAsync(cancellationToken);
        }
    }

    private static IResult CancelPathSession(
        string queryId,
        PathQuerySessionStore sessions,
        HttpContext context) =>
        sessions.Cancel(queryId)
            ? Results.Accepted()
            : Results.Json(
                Problem(
                    context,
                    StatusCodes.Status404NotFound,
                    "path.session_not_found",
                    "The path query session does not exist."),
                statusCode: StatusCodes.Status404NotFound,
                contentType: "application/problem+json",
                jsonTypeInfo: ContractJsonContext.Default.ProblemDetailsDto);

    private static Task<IReadOnlyList<QueryHistoryEntryDto>> ListHistory(
        IDesktopPathStore store,
        CancellationToken cancellationToken) =>
        store.ListHistoryAsync(cancellationToken);

    private static async Task<IResult> ClearHistory(
        IDesktopPathStore store,
        CancellationToken cancellationToken)
    {
        await store.ClearHistoryAsync(cancellationToken).ConfigureAwait(false);
        return Results.NoContent();
    }

    private static Task<DesktopPrivacySettingsDto> GetPrivacy(
        IDesktopPathStore store,
        CancellationToken cancellationToken) =>
        store.GetPrivacyAsync(cancellationToken);

    private static Task<DesktopPrivacySettingsDto> SetPrivacy(
        DesktopPrivacySettingsDto settings,
        IDesktopPathStore store,
        CancellationToken cancellationToken) =>
        store.SetPrivacyAsync(settings, cancellationToken);

    private static DesktopMetricsDto GetMetrics() =>
        DesktopTelemetry.Snapshot();

    private static Task<IReadOnlyList<SavedPathSummaryDto>> ListSavedPaths(
        IDesktopPathStore store,
        CancellationToken cancellationToken) =>
        store.ListSavedAsync(cancellationToken);

    private static async Task<IResult> SavePath(
        SavePathRequestDto request,
        IDesktopPathStore store,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        try
        {
            var saved = await store.SaveAsync(request, cancellationToken)
                .ConfigureAwait(false);
            return Results.Created(
                $"{ApiVersions.RoutePrefix}/saved-paths/{saved.Summary.Id}",
                saved);
        }
        catch (ArgumentException exception)
        {
            return PersistenceProblem(context, exception.Message);
        }
    }

    private static async Task<IResult> GetSavedPath(
        string id,
        IDesktopPathStore store,
        CancellationToken cancellationToken) =>
        await store.GetSavedAsync(id, cancellationToken).ConfigureAwait(false)
            is { } saved
                ? Results.Ok(saved)
                : Results.NotFound();

    private static async Task<IResult> UpdateSavedPath(
        string id,
        UpdateSavedPathRequestDto request,
        IDesktopPathStore store,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        try
        {
            return await store.UpdateAsync(id, request, cancellationToken)
                .ConfigureAwait(false) is { } saved
                    ? Results.Ok(saved)
                    : Results.NotFound();
        }
        catch (ArgumentException exception)
        {
            return PersistenceProblem(context, exception.Message);
        }
    }

    private static async Task<IResult> CopySavedPath(
        string id,
        IDesktopPathStore store,
        CancellationToken cancellationToken) =>
        await store.CopyAsync(id, cancellationToken).ConfigureAwait(false)
            is { } saved
                ? Results.Created(
                    $"{ApiVersions.RoutePrefix}/saved-paths/{saved.Summary.Id}",
                    saved)
                : Results.NotFound();

    private static async Task<IResult> RevalidateSavedPath(
        string id,
        RevalidateSavedPathRequestDto request,
        IDesktopPathStore store,
        CancellationToken cancellationToken) =>
        await store.RevalidateAsync(
            id,
            request.ConfirmUpdate,
            cancellationToken).ConfigureAwait(false) is { } result
                ? Results.Ok(result)
                : Results.NotFound();

    private static async Task<IResult> ExportSavedPath(
        string id,
        ExportSavedPathRequestDto request,
        IDesktopPathStore store,
        CancellationToken cancellationToken) =>
        await store.ExportAsync(id, request, cancellationToken)
            .ConfigureAwait(false) is { } export
                ? Results.Ok(export)
                : Results.NotFound();

    private static async Task<IResult> DeleteSavedPath(
        string id,
        IDesktopPathStore store,
        CancellationToken cancellationToken) =>
        await store.DeleteAsync(id, cancellationToken).ConfigureAwait(false)
            ? Results.NoContent()
            : Results.NotFound();

    private static IResult PersistenceProblem(
        HttpContext context,
        string detail) =>
        Results.Json(
            Problem(
                context,
                StatusCodes.Status400BadRequest,
                "saved_path.invalid",
                detail),
            statusCode: StatusCodes.Status400BadRequest,
            contentType: "application/problem+json",
            jsonTypeInfo: ContractJsonContext.Default.ProblemDetailsDto);

    private static long ParseLastEventId(HttpRequest request) =>
        long.TryParse(request.Headers["Last-Event-ID"], out var value)
            && value >= 0
            ? value
            : 0;

    private static ProblemDetailsDto Problem(
        HttpContext context,
        int status,
        string code,
        string detail) =>
        new(
            Type: $"https://code-graph-explorer.local/problems/{code}",
            Title: code.StartsWith("source.", StringComparison.Ordinal)
                ? "Source preview unavailable."
                : status == StatusCodes.Status404NotFound
                    ? "Path session not found."
                    : "Path session unavailable.",
            Status: status,
            Detail: detail,
            Instance: context.Request.Path,
            Code: code,
            TraceId: context.TraceIdentifier,
            Errors: null,
            Completeness: null);

    private static async Task<IResult> ExecuteAsync<T>(
        Func<Task<T>> action,
        HttpContext context)
    {
        try
        {
            return Results.Ok(await action().ConfigureAwait(false));
        }
        catch (McpCallException exception)
        {
            var status = exception.Kind switch
            {
                McpFailureKind.InvalidInput =>
                    StatusCodes.Status400BadRequest,
                McpFailureKind.Ambiguous =>
                    StatusCodes.Status409Conflict,
                McpFailureKind.ScopePartial =>
                    StatusCodes.Status409Conflict,
                McpFailureKind.Timeout =>
                    StatusCodes.Status504GatewayTimeout,
                McpFailureKind.Truncated =>
                    StatusCodes.Status422UnprocessableEntity,
                McpFailureKind.ProcessCrash =>
                    StatusCodes.Status503ServiceUnavailable,
                McpFailureKind.Protocol =>
                    StatusCodes.Status502BadGateway,
                McpFailureKind.Cancelled => 499,
                McpFailureKind.Unavailable =>
                    StatusCodes.Status503ServiceUnavailable,
                _ => StatusCodes.Status502BadGateway,
            };
            return Results.Json(
                new ProblemDetailsDto(
                    Type:
                        $"https://code-graph-explorer.local/problems/{exception.Kind.ToString().ToLowerInvariant()}",
                    Title: "The MCP request failed.",
                    Status: status,
                    Detail: exception.Message,
                    Instance: context.Request.Path,
                    Code:
                        $"mcp.{exception.Kind.ToString().ToLowerInvariant()}",
                    TraceId: context.TraceIdentifier,
                    Errors: null,
                    Completeness: null),
                statusCode: status,
                contentType: "application/problem+json",
                jsonTypeInfo: ContractJsonContext.Default.ProblemDetailsDto);
        }
    }

    private static RouteHandlerBuilder ProducesMcpProblems(
        this RouteHandlerBuilder builder) =>
        builder
            .Produces<ProblemDetailsDto>(
                StatusCodes.Status400BadRequest,
                "application/problem+json")
            .Produces<ProblemDetailsDto>(
                StatusCodes.Status409Conflict,
                "application/problem+json")
            .Produces<ProblemDetailsDto>(
                StatusCodes.Status422UnprocessableEntity,
                "application/problem+json")
            .Produces<ProblemDetailsDto>(
                499,
                "application/problem+json")
            .Produces<ProblemDetailsDto>(
                StatusCodes.Status502BadGateway,
                "application/problem+json")
            .Produces<ProblemDetailsDto>(
                StatusCodes.Status503ServiceUnavailable,
                "application/problem+json")
            .Produces<ProblemDetailsDto>(
                StatusCodes.Status504GatewayTimeout,
                "application/problem+json");
}
