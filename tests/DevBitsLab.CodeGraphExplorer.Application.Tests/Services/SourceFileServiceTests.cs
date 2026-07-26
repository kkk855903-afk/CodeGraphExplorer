using DevBitsLab.CodeGraphExplorer.Application.Services;
using FluentAssertions;

namespace DevBitsLab.CodeGraphExplorer.Application.Tests.Services;

public sealed class SourceFileServiceTests : IDisposable
{
    private readonly string _temporaryRoot = Path.Join(
        Path.GetTempPath(),
        $"source-preview-{Guid.NewGuid():N}");
    private readonly string _scopeRoot;

    public SourceFileServiceTests()
    {
        _scopeRoot = Path.Join(_temporaryRoot, "scope");
        Directory.CreateDirectory(_scopeRoot);
    }

    [Fact]
    public async Task ReadReturnsOnlyRequestedLinesAndVersionState()
    {
        var sourcePath = Path.Join(_scopeRoot, "src", "Service.cs");
        Directory.CreateDirectory(Path.GetDirectoryName(sourcePath)!);
        await File.WriteAllTextAsync(
            sourcePath,
            "line 1\nline 2\nline 3\nline 4");
        File.SetLastWriteTimeUtc(sourcePath, DateTime.UtcNow);
        var service = Service(
            lastIndexedAt: DateTimeOffset.UtcNow.AddMinutes(-5));

        var segment = await service.ReadAsync(
            "app",
            "src/Service.cs",
            2,
            3,
            default);

        segment.Content.Should().Be($"line 2{Environment.NewLine}line 3");
        segment.FilePath.Should().Be("src/Service.cs");
        segment.Sha256.Should().MatchRegex("^[a-f0-9]{64}$");
        segment.MayBeNewerThanIndex.Should().BeTrue();
        segment.Truncated.Should().BeTrue();
    }

    [Theory]
    [InlineData("../outside.cs")]
    [InlineData("secret/passwords.cs")]
    [InlineData(".git/config")]
    public async Task ReadRejectsTraversalAndPrivacyExcludedPaths(
        string path)
    {
        var service = Service();

        var action = () => service.ReadAsync(
            "app",
            path,
            1,
            10,
            default);

        var exception = await action.Should()
            .ThrowAsync<SourceAccessException>();
        exception.Which.Kind.Should().Be(
            SourceAccessFailureKind.Forbidden);
    }

    [Fact]
    public async Task ReadRejectsSymlinkEscape()
    {
        var outside = Path.Join(_temporaryRoot, "outside.cs");
        await File.WriteAllTextAsync(outside, "private");
        var link = Path.Join(_scopeRoot, "linked.cs");
        try
        {
            File.CreateSymbolicLink(link, outside);
        }
        catch (Exception linkException)
            when (linkException is UnauthorizedAccessException
                or IOException
                or NotSupportedException)
        {
            return;
        }
        var service = Service();

        var action = () => service.ReadAsync(
            "app",
            "linked.cs",
            1,
            10,
            default);

        var exception = await action.Should()
            .ThrowAsync<SourceAccessException>();
        exception.Which.Kind.Should().Be(
            SourceAccessFailureKind.Forbidden);
    }

    [Fact]
    public async Task ReadEnforcesTheLineBudgetBeforeOpeningAFile()
    {
        var service = Service();

        var action = () => service.ReadAsync(
            "app",
            "missing.cs",
            1,
            401,
            default);

        var exception = await action.Should()
            .ThrowAsync<SourceAccessException>();
        exception.Which.Kind.Should().Be(
            SourceAccessFailureKind.InvalidInput);
    }

    public void Dispose()
    {
        var resolved = Path.GetFullPath(_temporaryRoot);
        if (resolved.StartsWith(
            Path.GetFullPath(Path.GetTempPath()),
            StringComparison.OrdinalIgnoreCase))
        {
            Directory.Delete(resolved, recursive: true);
        }
    }

    private SourceFileService Service(
        DateTimeOffset? lastIndexedAt = null) =>
        new(new FakeScopeAccess(
            new ScopeAccessDescriptor(
                "app",
                _scopeRoot,
                ["secret/**"],
                lastIndexedAt)));

    private sealed class FakeScopeAccess(
        ScopeAccessDescriptor descriptor) : IScopeAccessService
    {
        public Task<ScopeAccessDescriptor> GetAsync(
            string scopeId,
            CancellationToken cancellationToken) =>
            Task.FromResult(descriptor);
    }
}
