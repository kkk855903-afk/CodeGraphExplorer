using DevBitsLab.CodeGraphExplorer.Desktop.Wpf;
using FluentAssertions;
using Microsoft.Extensions.Configuration;

namespace DevBitsLab.CodeGraphExplorer.E2ETests;

public sealed class DesktopMcpLaunchTests
{
    [Fact]
    public void UsesRepositoryRootWhenScopeConfigurationExists()
    {
        var root = CreateTemporaryRoot();
        try
        {
            var solution = Path.Join(root, "Sample.slnx");
            File.WriteAllText(solution, "<Solution />");
            File.WriteAllText(
                Path.Join(root, ".sourcegraph.json"),
                """{"scopes":[{"name":"default","solutions":["Sample.slnx"]}]}""");

            var arguments = ResolveArguments(solution);

            arguments.Should().ContainInOrder(
                "serve",
                "--root",
                Path.GetFullPath(root),
                "--no-embeddings",
                "--no-history");
            arguments.Should().NotContain("--solution");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void UsesSolutionWhenScopeConfigurationIsAbsent()
    {
        var root = CreateTemporaryRoot();
        try
        {
            var solution = Path.Join(root, "Sample.slnx");
            File.WriteAllText(solution, "<Solution />");

            var arguments = ResolveArguments(solution);

            arguments.Should().ContainInOrder(
                "serve",
                "--solution",
                Path.GetFullPath(solution),
                "--no-embeddings",
                "--no-history");
            arguments.Should().NotContain("--root");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static IReadOnlyList<string?> ResolveArguments(string solution)
    {
        var configuration = new ConfigurationBuilder().Build();
        var settings = DesktopMcpLaunch.Resolve(
            ["--solution", solution],
            configuration);
        return settings
            .Where(entry => entry.Key.StartsWith(
                "Desktop:Mcp:Arguments:",
                StringComparison.Ordinal))
            .OrderBy(entry => int.Parse(entry.Key[
                "Desktop:Mcp:Arguments:".Length..]))
            .Select(entry => entry.Value)
            .ToArray();
    }

    private static string CreateTemporaryRoot()
    {
        var root = Path.Join(
            Path.GetTempPath(),
            $"desktop-mcp-launch-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
    }
}
