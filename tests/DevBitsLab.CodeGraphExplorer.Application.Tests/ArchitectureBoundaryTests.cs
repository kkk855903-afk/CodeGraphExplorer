using DevBitsLab.CodeGraphExplorer.Application;
using DevBitsLab.CodeGraphExplorer.Contracts;
using FluentAssertions;

namespace DevBitsLab.CodeGraphExplorer.Application.Tests;

public sealed class ArchitectureBoundaryTests
{
    [Fact]
    public void Contracts_hasNoInfrastructureAssemblyReference()
    {
        var references = typeof(ApiVersions).Assembly
            .GetReferencedAssemblies()
            .Select(reference => reference.Name)
            .ToArray();

        references.Where(IsInfrastructureReference)
            .Should().BeEmpty();
    }

    [Fact]
    public void Application_referencesTheVersionedContracts()
    {
        typeof(ApplicationAssembly).Assembly
            .GetReferencedAssemblies()
            .Select(reference => reference.Name)
            .Should()
            .Contain(typeof(ApiVersions).Assembly.GetName().Name);
    }

    private static bool IsInfrastructureReference(string? name) =>
        name is not null
        && (name.StartsWith("ModelContextProtocol", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal)
            || name.StartsWith("Presentation", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.Data.Sqlite", StringComparison.Ordinal));
}
