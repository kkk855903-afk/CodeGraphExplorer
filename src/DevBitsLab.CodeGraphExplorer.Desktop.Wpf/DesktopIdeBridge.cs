using System.Diagnostics;
using System.IO;
using System.Text.Json;
using DevBitsLab.CodeGraphExplorer.Application.Services;

namespace DevBitsLab.CodeGraphExplorer.Desktop.Wpf;

internal sealed record DesktopBridgeResponse(
    string Type,
    string RequestId,
    bool Success,
    string Code,
    string Message);

internal sealed record EditorInstallation(string Id, string Executable);

internal interface IEditorInstallationLocator
{
    EditorInstallation? Find(string editor);
}

internal interface IIdeProcessStarter
{
    void Start(ProcessStartInfo startInfo);
}

internal sealed class DesktopIdeBridge(
    ISourceFileService sourceFiles,
    IEditorInstallationLocator installations,
    IIdeProcessStarter processes)
{
    private const int MaximumMessageLength = 16 * 1024;

    public async Task<DesktopBridgeResponse> HandleAsync(
        string message,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(message)
            || message.Length > MaximumMessageLength)
        {
            return Failure(
                "unknown",
                "bridge.invalid_request",
                "The desktop request is invalid.");
        }

        string requestId;
        string command;
        string editor;
        string scopeId;
        string filePath;
        int line;
        int column;
        try
        {
            using var document = JsonDocument.Parse(message);
            var root = document.RootElement;
            requestId = RequiredShortString(root, "requestId", 64);
            command = RequiredShortString(root, "command", 32);
            editor = RequiredShortString(root, "editor", 32);
            scopeId = RequiredShortString(root, "scopeId", 64);
            filePath = RequiredShortString(root, "filePath", 4096);
            line = root.GetProperty("line").GetInt32();
            column = root.GetProperty("column").GetInt32();
        }
        catch (Exception exception)
            when (exception is JsonException
                or InvalidOperationException
                or KeyNotFoundException
                or FormatException)
        {
            return Failure(
                "unknown",
                "bridge.invalid_request",
                "The desktop request is invalid.");
        }

        if (command != "ide.open"
            || line is < 1 or > 1_000_000
            || column is < 1 or > 100_000)
        {
            return Failure(
                requestId,
                "bridge.command_not_allowed",
                "The requested desktop command is not allowed.");
        }

        AuthorizedSourceFile source;
        try
        {
            source = await sourceFiles.AuthorizeAsync(
                scopeId,
                filePath,
                cancellationToken).ConfigureAwait(false);
        }
        catch (SourceAccessException)
        {
            return Failure(
                requestId,
                "bridge.source_not_authorized",
                "The requested source location is not authorized.");
        }
        catch
        {
            return Failure(
                requestId,
                "bridge.source_unavailable",
                "The source location could not be validated.");
        }

        var installation = installations.Find(editor);
        if (installation is null)
        {
            return Failure(
                requestId,
                "bridge.editor_not_installed",
                "The selected IDE was not found.");
        }

        try
        {
            processes.Start(CreateStartInfo(
                installation,
                source.PhysicalPath,
                line,
                column));
            return new DesktopBridgeResponse(
                "ide.open.result",
                requestId,
                true,
                "ok",
                "The source location was sent to the IDE.");
        }
        catch
        {
            return Failure(
                requestId,
                "bridge.launch_failed",
                "The IDE could not be started.");
        }
    }

    private static ProcessStartInfo CreateStartInfo(
        EditorInstallation installation,
        string physicalPath,
        int line,
        int column)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = installation.Executable,
            UseShellExecute = false,
        };
        switch (installation.Id)
        {
            case "vscode":
                startInfo.ArgumentList.Add("--goto");
                startInfo.ArgumentList.Add(
                    $"{physicalPath}:{line}:{column}");
                break;
            case "rider":
                startInfo.ArgumentList.Add("--line");
                startInfo.ArgumentList.Add(line.ToString());
                startInfo.ArgumentList.Add("--column");
                startInfo.ArgumentList.Add(column.ToString());
                startInfo.ArgumentList.Add(physicalPath);
                break;
            case "visual-studio":
                startInfo.ArgumentList.Add(physicalPath);
                startInfo.ArgumentList.Add("/Command");
                startInfo.ArgumentList.Add($"Edit.Goto {line}");
                break;
            default:
                throw new InvalidOperationException(
                    "The editor is not allowlisted.");
        }
        return startInfo;
    }

    private static string RequiredShortString(
        JsonElement root,
        string name,
        int maximumLength)
    {
        var value = root.GetProperty(name).GetString();
        return !string.IsNullOrWhiteSpace(value)
            && value.Length <= maximumLength
            ? value
            : throw new JsonException($"{name} is invalid.");
    }

    private static DesktopBridgeResponse Failure(
        string requestId,
        string code,
        string message) =>
        new("ide.open.result", requestId, false, code, message);
}

internal sealed class KnownEditorInstallationLocator :
    IEditorInstallationLocator
{
    public EditorInstallation? Find(string editor)
    {
        try
        {
            var candidates = editor switch
            {
                "vscode" => VisualStudioCodeCandidates(),
                "visual-studio" => VisualStudioCandidates(),
                "rider" => RiderCandidates(),
                _ => [],
            };
            var executable = candidates.FirstOrDefault(File.Exists);
            return executable is null
                ? null
                : new EditorInstallation(editor, executable);
        }
        catch
        {
            return null;
        }
    }

    private static IEnumerable<string> VisualStudioCodeCandidates()
    {
        var local = Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData);
        var programFiles = Environment.GetFolderPath(
            Environment.SpecialFolder.ProgramFiles);
        yield return Path.Join(
            local,
            "Programs",
            "Microsoft VS Code",
            "Code.exe");
        yield return Path.Join(
            programFiles,
            "Microsoft VS Code",
            "Code.exe");
    }

    private static IEnumerable<string> VisualStudioCandidates()
    {
        var programFiles = Environment.GetFolderPath(
            Environment.SpecialFolder.ProgramFiles);
        foreach (var edition in new[]
                 {
                     "Community",
                     "Professional",
                     "Enterprise",
                 })
        {
            yield return Path.Join(
                programFiles,
                "Microsoft Visual Studio",
                "2022",
                edition,
                "Common7",
                "IDE",
                "devenv.exe");
        }
    }

    private static IEnumerable<string> RiderCandidates()
    {
        var jetBrains = Path.Join(
            Environment.GetFolderPath(
                Environment.SpecialFolder.ProgramFiles),
            "JetBrains");
        if (!Directory.Exists(jetBrains))
        {
            yield break;
        }
        foreach (var directory in Directory.EnumerateDirectories(
            jetBrains,
            "JetBrains Rider*",
            SearchOption.TopDirectoryOnly))
        {
            yield return Path.Join(directory, "bin", "rider64.exe");
        }
    }
}

internal sealed class IdeProcessStarter : IIdeProcessStarter
{
    public void Start(ProcessStartInfo startInfo)
    {
        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException(
                "The IDE process could not be created.");
    }
}
