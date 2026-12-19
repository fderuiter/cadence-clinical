using System;
using System.IO;

using Cadence.Cli.Commands;
using Cadence.Testing.Time;
using Cadence.ToolingCore.Services;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages;

public sealed class ScaffoldPostAndBlogGatesTests : IDisposable
{
    private readonly string _tempDir;

    public ScaffoldPostAndBlogGatesTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"ScaffoldPostTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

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
    public void ScaffoldPost_CreatesDatedMarkdownDraft_AndExcludesDraftFromDocumentationIndex()
    {
        string docsDir = Path.Combine(_tempDir, "docs");
        Directory.CreateDirectory(Path.Combine(docsDir, "blog"));
        File.WriteAllText(Path.Combine(docsDir, "blog", "index.md"), "# Engineering Blog\n");
        const string hubContent = "# Documentation Index\n\n## Category Shards\n\n| Shard | Scope |\n| --- | --- |\n| [Engineering Blog](blog/DOC_INDEX.md) | Blog |\n";
        File.WriteAllText(Path.Combine(docsDir, "DOCUMENTATION_INDEX.md"), hubContent);
        File.WriteAllText(
            Path.Combine(docsDir, "blog", "DOC_INDEX.md"),
            "# Engineering Blog Index\n\n| Document | Status | What it is |\n| --- | --- | --- |\n| [Blog](index.md) | Current | Overview |\n");

        var clock = new FakeClock(new DateTimeOffset(2026, 11, 20, 14, 30, 0, TimeSpan.Zero));
        int exitCode = ScaffoldCommands.ScaffoldPost(
            title: "Ship Kernel \"Phase 3\" Milestones!",
            repoRoot: _tempDir,
            clock: clock,
            author: "fderuiter, @clinical-architect, Clinical Lead",
            tags: ["Kernel", "Architecture, GxP"],
            summary: "How Phase 3 unifies schedule and rule execution.",
            draft: true);

        exitCode.Should().Be(0);

        string expectedPostPath = Path.Combine(docsDir, "blog", "2026-11-20-ship-kernel-phase-3-milestones.md");
        File.Exists(expectedPostPath).Should().BeTrue();

        string postContent = File.ReadAllText(expectedPostPath);
        postContent.Should().Contain("title: \"Ship Kernel \\\"Phase 3\\\" Milestones!\"");
        postContent.Should().Contain("date: \"2026-11-20\"");
        postContent.Should().Contain("  - \"@fderuiter\"");
        postContent.Should().Contain("  - \"@clinical-architect\"");
        postContent.Should().Contain("tags: [\"kernel\", \"architecture\", \"gxp\"]");
        postContent.Should().Contain("draft: true");
        postContent.Should().Contain("prev: false");
        postContent.Should().Contain("next: false");
        postContent.Should().Contain("# Ship Kernel \"Phase 3\" Milestones!");

        string updatedShard = File.ReadAllText(Path.Combine(docsDir, "blog", "DOC_INDEX.md"));
        updatedShard.Should().NotContain("2026-11-20-ship-kernel-phase-3-milestones.md");
        File.ReadAllText(Path.Combine(docsDir, "DOCUMENTATION_INDEX.md")).Should().Be(hubContent);
        DocIndexSyncService.SyncDocIndex(check: true, repoRoot: _tempDir).Should().Be(0);
    }

    [Fact]
    public void ScaffoldPost_SupportsPublishFlag_IndexesPublishedPost_AndRejectsDuplicatesOrEmptySlugs()
    {
        string docsDir = Path.Combine(_tempDir, "docs");
        Directory.CreateDirectory(Path.Combine(docsDir, "blog"));
        File.WriteAllText(Path.Combine(docsDir, "blog", "index.md"), "# Engineering Blog\n");
        const string hubContent = "# Documentation Index\n\n## Category Shards\n\n| Shard | Scope |\n| --- | --- |\n| [Engineering Blog](blog/DOC_INDEX.md) | Blog |\n";
        File.WriteAllText(Path.Combine(docsDir, "DOCUMENTATION_INDEX.md"), hubContent);
        File.WriteAllText(
            Path.Combine(docsDir, "blog", "DOC_INDEX.md"),
            "# Engineering Blog Index\n\n| Document | Status | What it is |\n| --- | --- | --- |\n| [Blog](index.md) | Current | Overview |\n");

        var clock = new FakeClock(new DateTimeOffset(2026, 11, 20, 9, 0, 0, TimeSpan.Zero));

        ScaffoldCommands.ScaffoldPost("   !!!   ", repoRoot: _tempDir, clock: clock)
            .Should().Be(1, "titles with no alphanumeric characters cannot form a file slug");

        ScaffoldCommands.ScaffoldPost(
            "Immediate Release Note",
            repoRoot: _tempDir,
            clock: clock,
            summary: "Published immediately for subscribers.",
            draft: false)
            .Should().Be(0);

        string postPath = Path.Combine(_tempDir, "docs", "blog", "2026-11-20-immediate-release-note.md");
        File.ReadAllText(postPath).Should().Contain("draft: false");
        File.ReadAllText(postPath).Should().Contain("tags: [\"engineering\"]");

        // By default, scaffolding does not dirty derived blog/DOC_INDEX.md on feature branches.
        string defaultShard = File.ReadAllText(Path.Combine(docsDir, "blog", "DOC_INDEX.md"));
        defaultShard.Should().NotContain("2026-11-20-immediate-release-note.md");
        DocIndexSyncService.SyncDocIndex(check: true, repoRoot: _tempDir, enforceFreshness: false).Should().Be(0);

        // Explicit syncIndex: true updates blog/DOC_INDEX.md and passes strict freshness validation.
        ScaffoldCommands.ScaffoldPost(
            "Second Release Note",
            repoRoot: _tempDir,
            clock: clock,
            summary: "Synced explicitly.",
            draft: false,
            syncIndex: true)
            .Should().Be(0);

        string updatedShard = File.ReadAllText(Path.Combine(docsDir, "blog", "DOC_INDEX.md"));
        updatedShard.Should().Contain("2026-11-20-immediate-release-note.md");
        updatedShard.Should().Contain("2026-11-20 — Published immediately for subscribers.");
        updatedShard.Should().Contain("2026-11-20-second-release-note.md");
        File.ReadAllText(Path.Combine(docsDir, "DOCUMENTATION_INDEX.md")).Should().Be(hubContent);
        DocIndexSyncService.SyncDocIndex(check: true, repoRoot: _tempDir, enforceFreshness: true).Should().Be(0);

        ScaffoldCommands.ScaffoldPost("Immediate Release Note", repoRoot: _tempDir, clock: clock, draft: false)
            .Should().Be(1, "scaffolding an existing dated blog post must not overwrite it");
    }

    [Fact]
    public void PathPatternValidator_AllowsVitePressThemeVueFiles_AndRejectsVueOutsideBoundaries()
    {
        string themeVue = Path.Combine(_tempDir, "docs", ".vitepress", "theme", "components", "BlogIndex.vue");
        Directory.CreateDirectory(Path.GetDirectoryName(themeVue)!);
        File.WriteAllText(themeVue, "<template><div /></template>\n");

        PathPatternValidatorService.ValidatePathPatterns(
            files: ["docs/.vitepress/theme/components/BlogIndex.vue"],
            repoRoot: _tempDir).Should().Be(0);

        string strayVue = Path.Combine(_tempDir, "docs", "blog", "StrayWidget.vue");
        Directory.CreateDirectory(Path.GetDirectoryName(strayVue)!);
        File.WriteAllText(strayVue, "<template><div /></template>\n");

        PathPatternValidatorService.ValidatePathPatterns(
            files: ["docs/blog/StrayWidget.vue"],
            repoRoot: _tempDir).Should().Be(1);
    }

    [Fact]
    public void PathPatternValidator_UnscopedScan_EnforcesRecursiveShellAndVueBoundaries()
    {
        string validScript = Path.Combine(_tempDir, "scripts", "check_env.sh");
        Directory.CreateDirectory(Path.GetDirectoryName(validScript)!);
        File.WriteAllText(validScript, "#!/bin/sh\necho ok\n");

        string validVue = Path.Combine(_tempDir, "apps", "web", "src", "Widget.vue");
        Directory.CreateDirectory(Path.GetDirectoryName(validVue)!);
        File.WriteAllText(validVue, "<template><div /></template>\n");

        PathPatternValidatorService.ValidatePathPatterns(files: null, repoRoot: _tempDir).Should().Be(0);

        string nestedStrayScript = Path.Combine(_tempDir, "tests", "stray_check.sh");
        Directory.CreateDirectory(Path.GetDirectoryName(nestedStrayScript)!);
        File.WriteAllText(nestedStrayScript, "#!/bin/sh\necho stray\n");

        PathPatternValidatorService.ValidatePathPatterns(files: null, repoRoot: _tempDir)
            .Should().Be(1, "unscoped path-patterns scan must reject nested .sh files outside scripts/");

        File.Delete(nestedStrayScript);

        string nestedStrayVue = Path.Combine(_tempDir, "docs", "guide", "InlineDemo.vue");
        Directory.CreateDirectory(Path.GetDirectoryName(nestedStrayVue)!);
        File.WriteAllText(nestedStrayVue, "<template><div /></template>\n");

        PathPatternValidatorService.ValidatePathPatterns(files: null, repoRoot: _tempDir)
            .Should().Be(1, "unscoped path-patterns scan must reject nested .vue files outside apps/, packages/, and docs/.vitepress/");
    }

    [Fact]
    public void PathPatternValidator_RejectsPythonFilesUnderAppsAndPackages()
    {
        string strayPackagePy = Path.Combine(_tempDir, "packages", "security", "legacy.py");
        Directory.CreateDirectory(Path.GetDirectoryName(strayPackagePy)!);
        File.WriteAllText(strayPackagePy, "x = 1\n");

        PathPatternValidatorService.ValidatePathPatterns(
            files: ["packages/security/legacy.py"],
            repoRoot: _tempDir).Should().Be(1);

        File.Delete(strayPackagePy);

        string strayAppPy = Path.Combine(_tempDir, "apps", "ctms", "helper.py");
        Directory.CreateDirectory(Path.GetDirectoryName(strayAppPy)!);
        File.WriteAllText(strayAppPy, "x = 1\n");

        PathPatternValidatorService.ValidatePathPatterns(files: null, repoRoot: _tempDir)
            .Should().Be(1, "unscoped path-patterns scan must reject .py files under apps/ and packages/");
    }
}
