using System.Security.Cryptography;
using System.Text;
using DevBitsLab.Mcp.SourceGraph.Core;
using DevBitsLab.CodeGraphExplorer.Contracts;

namespace DevBitsLab.CodeGraphExplorer.Application.Services;

public enum SourceAccessFailureKind
{
    InvalidInput,
    ScopeNotFound,
    Forbidden,
    NotFound,
    TooLarge,
    ChangedDuringRead,
}

public sealed class SourceAccessException(
    SourceAccessFailureKind kind,
    string message) : Exception(message)
{
    public SourceAccessFailureKind Kind { get; } = kind;
}

public sealed class SourceFileService(
    IScopeAccessService scopes) : ISourceFileService
{
    private const int MaximumLines = 400;
    private const int MaximumStartLine = 1_000_000;
    private const long MaximumFileBytes = 10 * 1024 * 1024;

    public async Task<SourceSegmentDto> ReadAsync(
        string scopeId,
        string filePath,
        int startLine,
        int endLine,
        CancellationToken cancellationToken)
    {
        if (startLine < 1
            || startLine > MaximumStartLine
            || endLine < startLine
            || endLine - startLine + 1 > MaximumLines)
        {
            throw new SourceAccessException(
                SourceAccessFailureKind.InvalidInput,
                $"Source ranges must contain 1-{MaximumLines} lines.");
        }

        var authorized = await AuthorizeAsync(
            scopeId,
            filePath,
            cancellationToken).ConfigureAwait(false);
        var before = new FileInfo(authorized.PhysicalPath);
        if (before.Length > MaximumFileBytes)
        {
            throw new SourceAccessException(
                SourceAccessFailureKind.TooLarge,
                "The requested source file exceeds the preview size limit.");
        }

        string content;
        var actualEndLine = startLine - 1;
        var hasMoreLines = false;
        await using (var stream = new FileStream(
            authorized.PhysicalPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 16 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan))
        using (var reader = new StreamReader(
            stream,
            new UTF8Encoding(
                encoderShouldEmitUTF8Identifier: false,
                throwOnInvalidBytes: true),
            detectEncodingFromByteOrderMarks: true))
        {
            var builder = new StringBuilder();
            var lineNumber = 0;
            while (await reader.ReadLineAsync(cancellationToken)
                .ConfigureAwait(false) is { } line)
            {
                lineNumber++;
                if (lineNumber < startLine)
                {
                    continue;
                }
                if (lineNumber > endLine)
                {
                    hasMoreLines = true;
                    break;
                }
                if (builder.Length > 0)
                {
                    builder.AppendLine();
                }
                builder.Append(line);
                actualEndLine = lineNumber;
            }
            content = builder.ToString();
        }

        string sha256;
        await using (var stream = new FileStream(
            authorized.PhysicalPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 64 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan))
        {
            sha256 = Convert.ToHexString(
                await SHA256.HashDataAsync(stream, cancellationToken)
                    .ConfigureAwait(false))
                .ToLowerInvariant();
        }

        var after = new FileInfo(authorized.PhysicalPath);
        if (before.Length != after.Length
            || before.LastWriteTimeUtc != after.LastWriteTimeUtc)
        {
            throw new SourceAccessException(
                SourceAccessFailureKind.ChangedDuringRead,
                "The source file changed while the preview was being read.");
        }
        var lastModifiedAt = new DateTimeOffset(
            after.LastWriteTimeUtc,
            TimeSpan.Zero);
        return new SourceSegmentDto(
            authorized.ScopeId,
            authorized.RelativePath,
            startLine,
            Math.Max(startLine, actualEndLine),
            content,
            sha256,
            lastModifiedAt,
            authorized.LastIndexedAt,
            authorized.LastIndexedAt is { } indexed
                && lastModifiedAt > indexed,
            hasMoreLines);
    }

    public async Task<AuthorizedSourceFile> AuthorizeAsync(
        string scopeId,
        string filePath,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(filePath)
            || filePath.IndexOf('\0') >= 0)
        {
            throw new SourceAccessException(
                SourceAccessFailureKind.InvalidInput,
                "A non-empty source path is required.");
        }

        ScopeAccessDescriptor scope;
        try
        {
            scope = await scopes.GetAsync(scopeId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Mcp.McpCallException exception)
            when (exception.Kind == Mcp.McpFailureKind.Unavailable)
        {
            throw new SourceAccessException(
                SourceAccessFailureKind.ScopeNotFound,
                "The requested source scope is unavailable.");
        }

        var policy = new ScopePathPolicy(scope.Root, scope.Exclude);
        string? physicalPath;
        try
        {
            if (policy.IsExcludedForDiscovery(filePath, out physicalPath)
                || physicalPath is null)
            {
                throw Forbidden();
            }
        }
        catch (IOException)
        {
            throw Forbidden();
        }
        if (!File.Exists(physicalPath))
        {
            throw new SourceAccessException(
                SourceAccessFailureKind.NotFound,
                "The requested source file does not exist.");
        }

        var relative = Path.GetRelativePath(scope.Root, physicalPath)
            .Replace('\\', '/');
        return new AuthorizedSourceFile(
            scope.Id,
            scope.Root,
            physicalPath,
            relative,
            scope.LastIndexedAt);
    }

    private static SourceAccessException Forbidden() =>
        new(
            SourceAccessFailureKind.Forbidden,
            "The requested source path is outside the authorized scope.");
}
