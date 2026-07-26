using System.Diagnostics;
using DevBitsLab.CodeGraphExplorer.Application.Services;
using DevBitsLab.CodeGraphExplorer.Contracts;
using DevBitsLab.CodeGraphExplorer.Desktop.Wpf;
using FluentAssertions;

namespace DevBitsLab.CodeGraphExplorer.E2ETests;

public sealed class DesktopIdeBridgeTests
{
    [Fact]
    public async Task OpenUsesAllowlistedExecutableAndStructuredArguments()
    {
        const string physicalPath =
            """C:\workspace\file.cs" & calc.exe""";
        var starter = new CapturingProcessStarter();
        var bridge = new DesktopIdeBridge(
            new AllowedSourceService(physicalPath),
            new FixedInstallationLocator(
                new EditorInstallation("vscode", "C:\\VSCode\\Code.exe")),
            starter);

        var response = await bridge.HandleAsync(
            """
            {
              "command": "ide.open",
              "requestId": "request-1",
              "editor": "vscode",
              "scopeId": "default",
              "filePath": "src/file.cs",
              "line": 42,
              "column": 7
            }
            """,
            default);

        response.Success.Should().BeTrue();
        starter.FileName.Should().Be("C:\\VSCode\\Code.exe");
        starter.Arguments.Should().Equal(
            "--goto",
            $"{physicalPath}:42:7");
    }

    [Fact]
    public async Task UnknownCommandNeverAuthorizesOrStartsAProcess()
    {
        var source = new AllowedSourceService("C:\\workspace\\file.cs");
        var starter = new CapturingProcessStarter();
        var bridge = new DesktopIdeBridge(
            source,
            new FixedInstallationLocator(
                new EditorInstallation("vscode", "C:\\VSCode\\Code.exe")),
            starter);

        var response = await bridge.HandleAsync(
            """
            {
              "command": "process.run",
              "requestId": "request-2",
              "editor": "vscode",
              "scopeId": "default",
              "filePath": "src/file.cs",
              "line": 1,
              "column": 1
            }
            """,
            default);

        response.Code.Should().Be("bridge.command_not_allowed");
        source.AuthorizeCalls.Should().Be(0);
        starter.FileName.Should().BeNull();
    }

    [Fact]
    public async Task UnauthorizedSourceFailureDoesNotDiscloseThePath()
    {
        var starter = new CapturingProcessStarter();
        var bridge = new DesktopIdeBridge(
            new DeniedSourceService(),
            new FixedInstallationLocator(
                new EditorInstallation("rider", "C:\\Rider\\rider64.exe")),
            starter);

        var response = await bridge.HandleAsync(
            """
            {
              "command": "ide.open",
              "requestId": "request-3",
              "editor": "rider",
              "scopeId": "default",
              "filePath": "../../private.txt",
              "line": 1,
              "column": 1
            }
            """,
            default);

        response.Code.Should().Be("bridge.source_not_authorized");
        response.Message.Should().NotContain("private");
        starter.FileName.Should().BeNull();
    }

    private sealed class AllowedSourceService(
        string physicalPath) : ISourceFileService
    {
        public int AuthorizeCalls { get; private set; }

        public Task<SourceSegmentDto> ReadAsync(
            string scopeId,
            string filePath,
            int startLine,
            int endLine,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AuthorizedSourceFile> AuthorizeAsync(
            string scopeId,
            string filePath,
            CancellationToken cancellationToken)
        {
            AuthorizeCalls++;
            return Task.FromResult(new AuthorizedSourceFile(
                scopeId,
                "C:\\workspace",
                physicalPath,
                "file.cs",
                null));
        }
    }

    private sealed class DeniedSourceService : ISourceFileService
    {
        public Task<SourceSegmentDto> ReadAsync(
            string scopeId,
            string filePath,
            int startLine,
            int endLine,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AuthorizedSourceFile> AuthorizeAsync(
            string scopeId,
            string filePath,
            CancellationToken cancellationToken) =>
            Task.FromException<AuthorizedSourceFile>(
                new SourceAccessException(
                    SourceAccessFailureKind.Forbidden,
                    $"Forbidden: {filePath}"));
    }

    private sealed class FixedInstallationLocator(
        EditorInstallation installation) : IEditorInstallationLocator
    {
        public EditorInstallation? Find(string editor) =>
            editor == installation.Id ? installation : null;
    }

    private sealed class CapturingProcessStarter : IIdeProcessStarter
    {
        public string? FileName { get; private set; }
        public IReadOnlyList<string> Arguments { get; private set; } = [];

        public void Start(ProcessStartInfo startInfo)
        {
            FileName = startInfo.FileName;
            Arguments = startInfo.ArgumentList.ToArray();
        }
    }
}
