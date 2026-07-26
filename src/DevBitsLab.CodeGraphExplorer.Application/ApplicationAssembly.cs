using System.Reflection;
using DevBitsLab.CodeGraphExplorer.Contracts;

namespace DevBitsLab.CodeGraphExplorer.Application;

/// <summary>
/// Stable assembly marker for dependency registration and architecture tests.
/// </summary>
public static class ApplicationAssembly
{
    public static string ContractVersion => ApiVersions.V1;

    public static Assembly ContractAssembly =>
        typeof(ApiVersions).Assembly;
}
