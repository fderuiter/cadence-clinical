using System.Text.RegularExpressions;

using FluentAssertions;

using Xunit;

namespace Cadence.Architecture.Tests;

public sealed partial class LegacyRatchetTests
{
    // C# member-call occurrences locked to 0/0/0 repo-wide in Phase 5D-2 (72/7/49 -> 0/0/0). Source paths include migrations and exclude build outputs.
    [Theory]
    [InlineData("apps", 0, 0, 0)]
    [InlineData("platform", 0, 0, 0)]
    [InlineData("products", 0, 0, 0)]
    public void DirectPermissionAndPersistenceCallsStayWithinBudget(
        string sourceTree,
        int permissionBudget,
        int saveBudget,
        int commitBudget)
    {
        string root = Path.Combine(ArchitectureInputs.RepositoryRoot(), sourceTree);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (string file in SourceFiles(root))
        {
            string source = File.ReadAllText(file);
            foreach (Match match in DirectCalls().Matches(source))
            {
                string call = match.Groups["method"].Value;
                string category = call.StartsWith("SaveChanges", StringComparison.Ordinal) ? "SaveChanges" : call;
                counts[category] = counts.GetValueOrDefault(category) + 1;
            }
        }

        counts.GetValueOrDefault("RequirePermission").Should().BeLessThanOrEqualTo(permissionBudget, "{0} permission bindings are ratcheted", sourceTree);
        counts.GetValueOrDefault("SaveChanges").Should().BeLessThanOrEqualTo(saveBudget, "{0} direct SaveChanges calls are ratcheted", sourceTree);
        counts.GetValueOrDefault("CommitAsync").Should().BeLessThanOrEqualTo(commitBudget, "{0} direct CommitAsync calls are ratcheted", sourceTree);
    }

    private static IEnumerable<string> SourceFiles(string directory)
    {
        if (!Directory.Exists(directory))
        {
            yield break;
        }

        foreach (string file in Directory.EnumerateFiles(directory, "*.cs"))
        {
            yield return file;
        }

        foreach (string child in Directory.EnumerateDirectories(directory))
        {
            if (Path.GetFileName(child) is "bin" or "obj" or "node_modules" or "tests"
                || File.GetAttributes(child).HasFlag(FileAttributes.ReparsePoint))
            {
                continue;
            }

            foreach (string file in SourceFiles(child))
            {
                yield return file;
            }
        }
    }

    [GeneratedRegex(@"\.\s*(?<method>RequirePermission|SaveChanges\w*|CommitAsync)\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex DirectCalls();
}
