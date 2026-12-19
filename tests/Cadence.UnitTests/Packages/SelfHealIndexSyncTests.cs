using System;
using System.IO;

using Cadence.Cli.Commands;
using Cadence.Testing.Time;
using Cadence.ToolingCore.Services;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages;

/// <summary>
/// Step 5 of <c>cadence fix</c> must leave the derived ADR and documentation index shards alone unless
/// <c>--sync-index</c> is passed, because CI rejects feature PRs that touch them and <c>repo-sync.yml</c>
/// regenerates them after merge.
/// </summary>
public sealed class SelfHealIndexSyncTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"SelfHealIndexSync_{Guid.NewGuid():N}");

    public SelfHealIndexSyncTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            try
            {
                Directory.Delete(_tempDir, recursive: true);
            }
            catch (IOException)
            {
                // Ignore cleanup races in temp directory
            }
        }
    }

    [Fact]
    [Trait("Category", "Tooling")]
    public void SynchronizeIndexes_LeavesAdrDomainShardUnchangedByDefault_AndSyncsItOnlyWithSyncIndex()
    {
        string repoRoot = Path.Combine(_tempDir, "adr-repo");
        string adrDir = Path.Combine(repoRoot, "docs", "adr");
        string secDir = Path.Combine(adrDir, "security");
        Directory.CreateDirectory(secDir);

        File.WriteAllText(Path.Combine(adrDir, "TEMPLATE.md"), "# ADR-[NUMBER]: Title\n");
        File.WriteAllText(Path.Combine(adrDir, "2026-01-01-first.md"), "# ADR-100: First\n\n## Status\nAccepted\n");
        File.WriteAllText(
            Path.Combine(adrDir, "index.md"),
            "# Hub\n\n- [ADR Template](TEMPLATE.md)\n- [Legacy](legacy-index.md)\n- [Security](security/index.md)\n");
        File.WriteAllText(
            Path.Combine(adrDir, "legacy-index.md"),
            "# Legacy\n\n- [ADR-100: First](2026-01-01-first.md) (2026-01-01)\n");
        File.WriteAllText(
            Path.Combine(secDir, "2026-11-20-zeta.md"),
            "# ADR-SECURITY-20261120-zeta: Zeta\n\n- **Status:** Accepted\n");
        File.WriteAllText(
            Path.Combine(secDir, "index.md"),
            "# Security ADRs\n\n## Decisions\n\n- [ADR-SECURITY-20261120-zeta: Zeta](2026-11-20-zeta.md) (2026-11-20)\n");

        // A feature branch adds a new ADR that the derived shard does not list yet.
        File.WriteAllText(
            Path.Combine(secDir, "2026-11-19-alpha.md"),
            "# ADR-SECURITY-20261119-alpha: Alpha\n\n- **Status:** Accepted\n");

        string shardPath = Path.Combine(secDir, "index.md");
        string shardBefore = File.ReadAllText(shardPath);

        SelfHealService.SynchronizeIndexes(repoRoot, syncIndex: false);

        File.ReadAllText(shardPath).Should().Be(shardBefore, "cadence fix must not dirty derived ADR shards by default");

        SelfHealService.SynchronizeIndexes(repoRoot, syncIndex: true);

        string synced = File.ReadAllText(shardPath);
        synced.Should().Contain("2026-11-19-alpha.md");
        AdrValidatorService.FindIntegrityErrors(adrDir, enforceDomainShardFreshness: true).Should().BeEmpty();
    }

    [Fact]
    [Trait("Category", "Tooling")]
    public void SynchronizeIndexes_LeavesDocumentationShardUnchangedByDefault_AndSyncsItOnlyWithSyncIndex()
    {
        string docsDir = Path.Combine(_tempDir, "docs");
        Directory.CreateDirectory(Path.Combine(docsDir, "blog"));
        File.WriteAllText(Path.Combine(docsDir, "blog", "index.md"), "# Engineering Blog\n");
        const string hubContent = "# Documentation Index\n\n## Category Shards\n\n| Shard | Scope |\n| --- | --- |\n| [Engineering Blog](blog/DOC_INDEX.md) | Blog |\n";
        File.WriteAllText(Path.Combine(docsDir, "DOCUMENTATION_INDEX.md"), hubContent);
        string shardPath = Path.Combine(docsDir, "blog", "DOC_INDEX.md");
        File.WriteAllText(
            shardPath,
            "# Engineering Blog Index\n\n| Document | Status | What it is |\n| --- | --- | --- |\n| [Blog](index.md) | Current | Overview |\n");

        // A feature branch adds a published page that the derived shard does not list yet.
        var clock = new FakeClock(new DateTimeOffset(2026, 11, 20, 9, 0, 0, TimeSpan.Zero));
        ScaffoldCommands.ScaffoldPost(
            "Self Heal Release Note",
            repoRoot: _tempDir,
            clock: clock,
            summary: "Added on a feature branch.",
            draft: false)
            .Should().Be(0);

        string shardBefore = File.ReadAllText(shardPath);

        SelfHealService.SynchronizeIndexes(_tempDir, syncIndex: false)
            .Should().BeTrue("structural validation still passes while freshness is left to the post-merge sync");

        File.ReadAllText(shardPath).Should().Be(shardBefore, "cadence fix must not dirty derived documentation shards by default");
        File.ReadAllText(Path.Combine(docsDir, "DOCUMENTATION_INDEX.md")).Should().Be(hubContent);

        SelfHealService.SynchronizeIndexes(_tempDir, syncIndex: true).Should().BeTrue();

        File.ReadAllText(shardPath).Should().Contain("2026-11-20-self-heal-release-note.md");
        File.ReadAllText(Path.Combine(docsDir, "DOCUMENTATION_INDEX.md")).Should().Be(hubContent);
        DocIndexSyncService.SyncDocIndex(check: true, repoRoot: _tempDir, enforceFreshness: true).Should().Be(0);
    }
}
