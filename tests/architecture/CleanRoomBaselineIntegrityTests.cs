using System.Security.Cryptography;
using System.Text.RegularExpressions;

using Xunit;

namespace Cadence.Architecture.Tests;

public sealed partial class CleanRoomBaselineIntegrityTests
{
    internal const string BaselinePath = "docs/clean-room-baseline";
    private const string ManifestName = "EXPORT-VERIFIED.txt";

    [Fact]
    public void ExportContainsExactlyTheAllowedByteVerifiedPayload()
    {
        string baseline = Path.Combine(ArchitectureInputs.RepositoryRoot(), BaselinePath);
        var actual = Inventory(new DirectoryInfo(baseline), baseline).ToHashSet(StringComparer.Ordinal);
        Assert.True(actual.Remove(ManifestName), "The baseline must contain its verification manifest.");

        string[] lines = File.ReadAllLines(Path.Combine(baseline, ManifestName));
        Assert.Contains("Payload file count: 174", lines);
        var declared = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string line in lines.Where(line => line.StartsWith("SHA-256 ", StringComparison.Ordinal)))
        {
            if (line == "SHA-256 checksums (one per payload file):")
            {
                continue;
            }

            Match row = ManifestRow().Match(line);
            Assert.True(row.Success, $"Malformed manifest row: {line}");
            string relative = row.Groups["path"].Value;
            Assert.True(IsAllowed(relative), $"Unexpected baseline path: {relative}");
            Assert.True(declared.TryAdd(relative, row.Groups["hash"].Value), $"Duplicate baseline path: {relative}");
        }

        Assert.Equal(174, declared.Count);
        Assert.Equal(declared.Keys.Order(StringComparer.Ordinal), actual.Order(StringComparer.Ordinal));
        foreach ((string relative, string hash) in declared)
        {
            using var file = File.OpenRead(Path.Combine(baseline, relative));
            Assert.True(
                Convert.ToHexStringLower(SHA256.HashData(file)) == hash,
                $"SHA-256 mismatch: {relative}");
        }
    }

    private static IEnumerable<string> Inventory(DirectoryInfo directory, string baseline)
    {
        Assert.True(directory.Exists, $"Missing baseline directory: {directory.FullName}");
        Assert.False(directory.Attributes.HasFlag(FileAttributes.ReparsePoint), $"Linked directory: {directory.FullName}");
        foreach (FileSystemInfo entry in directory.EnumerateFileSystemInfos())
        {
            Assert.False(entry.Attributes.HasFlag(FileAttributes.ReparsePoint), $"Linked baseline entry: {entry.FullName}");
            if (entry is DirectoryInfo child)
            {
                foreach (string relative in Inventory(child, baseline))
                {
                    yield return relative;
                }
            }
            else
            {
                yield return Path.GetRelativePath(baseline, entry.FullName).Replace('\\', '/');
            }
        }
    }

    private static bool IsAllowed(string path) =>
        (path == "00-governance/standards-baseline.md" ||
         path.StartsWith("02-cadence-specs/", StringComparison.Ordinal) ||
         path.StartsWith("03-master-spec/", StringComparison.Ordinal)) &&
        path.Split('/').All(segment => segment is not ("" or "." or ".."));

    [GeneratedRegex(@"^SHA-256 (?<hash>[a-f0-9]{64})  (?<path>[a-zA-Z0-9_./-]+)$", RegexOptions.CultureInvariant)]
    private static partial Regex ManifestRow();
}
