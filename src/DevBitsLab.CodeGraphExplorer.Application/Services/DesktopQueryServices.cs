using DevBitsLab.CodeGraphExplorer.Contracts;

namespace DevBitsLab.CodeGraphExplorer.Application.Services;

public interface IMcpHealthService
{
    Task<McpHealthDto> GetAsync(CancellationToken cancellationToken);
}

public interface IScopeQueryService
{
    Task<IReadOnlyList<ScopeStatusDto>> ListAsync(
        CancellationToken cancellationToken);
}

public interface ISymbolSearchService
{
    Task<SymbolSearchResultDto> SearchAsync(
        string scopeId,
        string? query,
        string? fileHint,
        string? kind,
        int offset,
        int limit,
        CancellationToken cancellationToken);
}

public interface IExecutionPathService
{
    Task<PathResultDto> QueryAsync(
        PathQueryDto query,
        CancellationToken cancellationToken);

    IAsyncEnumerable<PathProgressEventDto> QueryProgressAsync(
        PathQueryDto query,
        CancellationToken cancellationToken);
}

public interface IExecutionPathCandidateSource
{
    Task<PathResultDto> QueryCandidatesAsync(
        PathQueryDto query,
        CancellationToken cancellationToken);
}

public sealed record ScopeAccessDescriptor(
    string Id,
    string Root,
    IReadOnlyList<string> Exclude,
    DateTimeOffset? LastIndexedAt);

public interface IScopeAccessService
{
    Task<ScopeAccessDescriptor> GetAsync(
        string scopeId,
        CancellationToken cancellationToken);
}

public sealed record AuthorizedSourceFile(
    string ScopeId,
    string Root,
    string PhysicalPath,
    string RelativePath,
    DateTimeOffset? LastIndexedAt);

public interface ISourceFileService
{
    Task<SourceSegmentDto> ReadAsync(
        string scopeId,
        string filePath,
        int startLine,
        int endLine,
        CancellationToken cancellationToken);

    Task<AuthorizedSourceFile> AuthorizeAsync(
        string scopeId,
        string filePath,
        CancellationToken cancellationToken);
}
