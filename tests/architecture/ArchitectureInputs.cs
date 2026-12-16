using System.Reflection;

namespace Cadence.Architecture.Tests;

internal static class ArchitectureInputs
{
    internal static IEnumerable<Assembly> LegacyAssemblies => LoadProjects("LegacyProject");

    internal static IEnumerable<Assembly> TargetAssemblies => LoadProjects("TargetProject");

    internal static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Cadence.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException("Locate Cadence.slnx above the architecture test output.");
    }

    private static IEnumerable<Assembly> LoadProjects(string key) =>
        typeof(ArchitectureInputs).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Where(attribute => attribute.Key == key && !string.IsNullOrEmpty(attribute.Value))
            .SelectMany(attribute => attribute.Value!.Split('|', StringSplitOptions.RemoveEmptyEntries))
            .Select(name => Assembly.Load(new AssemblyName(name)));
}
