using System;
using System.Diagnostics;
using System.IO;

using Cadence.Cli.Commands;
using Cadence.Cli.Services;
using Cadence.ToolingCore.Services;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages;

public class EnvVarExtractorServiceTests
{
    [Fact]
    public void ExtractAndValidateEnvVars_ReturnsExitCode0_WhenRepoIsSynchronized()
    {
        string repoRoot = QualityGateOrchestratorFindRepoRoot();
        EnvRegistryShardLoader.HasShardedRegistry(repoRoot).Should().BeTrue("repository must use sharded docs/env/ registry");

        int exitCode = EnvVarExtractorService.ExtractAndValidateEnvVars(checkOnly: true, repoRoot: repoRoot);
        exitCode.Should().Be(0);
    }

    [Fact]
    public void ExtractAndValidateEnvVars_Shards_ReturnsExitCode0_InStrictFreshnessMode_WhenDerivedFilesMatch()
    {
        string tempDir = CreateTempShardedEnvRepo();
        string? prior = Environment.GetEnvironmentVariable("CADENCE_ENFORCE_ENV_REGISTRY_FRESHNESS");
        try
        {
            Environment.SetEnvironmentVariable("CADENCE_ENFORCE_ENV_REGISTRY_FRESHNESS", "1");
            int exitCode = EnvVarExtractorService.ExtractAndValidateEnvVars(checkOnly: true, repoRoot: tempDir);
            exitCode.Should().Be(0);
        }
        finally
        {
            Environment.SetEnvironmentVariable("CADENCE_ENFORCE_ENV_REGISTRY_FRESHNESS", prior);
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ExtractAndValidateEnvVars_Shards_RejectsMissingKeyInDomainShard()
    {
        string tempDir = CreateTempShardedEnvRepo();
        try
        {
            File.WriteAllText(
                Path.Combine(tempDir, "apps", "test", "Service.cs"),
                "var x = Environment.GetEnvironmentVariable(\"UNDECLARED_SHARD_VAR\");");

            EnvVarExtractorService.ExtractAndValidateEnvVars(checkOnly: true, repoRoot: tempDir)
                .Should().Be(1);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ExtractAndValidateEnvVars_Shards_RejectsDuplicateKeyAcrossDomainShards()
    {
        string tempDir = CreateTempShardedEnvRepo(
            databaseShardJson: """
                {
                  "domain": "database",
                  "title": "Database",
                  "columns": ["Key", "Read by", "Default", "Required"],
                  "entries": [
                    {
                      "key": "EXISTING_SHARD_VAR",
                      "read_by": "`apps/test/Service.cs`",
                      "default": "none",
                      "required": "no",
                      "example_value": "val"
                    }
                  ]
                }
                """);
        try
        {
            EnvVarExtractorService.ExtractAndValidateEnvVars(checkOnly: true, repoRoot: tempDir)
                .Should().Be(1);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ExtractAndValidateEnvVars_Shards_RejectsBrokenCitedRepositoryPath()
    {
        string tempDir = CreateTempShardedEnvRepo(
            hostingShardJson: """
                {
                  "domain": "hosting",
                  "title": "Hosting",
                  "columns": ["Key", "Read by", "Default", "Required"],
                  "entries": [
                    {
                      "key": "EXISTING_SHARD_VAR",
                      "read_by": "`apps/test/DeletedFile.cs`",
                      "default": "none",
                      "required": "no",
                      "example_value": "val"
                    }
                  ]
                }
                """);
        try
        {
            EnvVarExtractorService.ExtractAndValidateEnvVars(checkOnly: true, repoRoot: tempDir)
                .Should().Be(1);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ExtractAndValidateEnvVars_Shards_EnforcesStrictFreshnessOnlyWhenEnabled()
    {
        string tempDir = CreateTempShardedEnvRepo();
        string? prior = Environment.GetEnvironmentVariable("CADENCE_ENFORCE_ENV_REGISTRY_FRESHNESS");
        try
        {
            // Simulate a feature PR that added a new key to docs/env/hosting.json without regenerating .env.example
            File.WriteAllText(
                Path.Combine(tempDir, ".env.example"),
                "# stale derived file\n");

            Environment.SetEnvironmentVariable("CADENCE_ENFORCE_ENV_REGISTRY_FRESHNESS", null);
            EnvVarExtractorService.ExtractAndValidateEnvVars(checkOnly: true, repoRoot: tempDir)
                .Should().Be(0, "default mode validates shards directly without requiring regenerated derived outputs");

            Environment.SetEnvironmentVariable("CADENCE_ENFORCE_ENV_REGISTRY_FRESHNESS", "1");
            EnvVarExtractorService.ExtractAndValidateEnvVars(checkOnly: true, repoRoot: tempDir)
                .Should().Be(1, "strict freshness mode must reject stale .env.example");
        }
        finally
        {
            Environment.SetEnvironmentVariable("CADENCE_ENFORCE_ENV_REGISTRY_FRESHNESS", prior);
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ExtractAndValidateEnvVars_Shards_DetectsUndocumentedVarsInPlatformAndProducts()
    {
        string tempDir = CreateTempShardedEnvRepo();
        try
        {
            Directory.CreateDirectory(Path.Combine(tempDir, "platform", "host"));
            Directory.CreateDirectory(Path.Combine(tempDir, "products", "beacon"));

            File.WriteAllText(
                Path.Combine(tempDir, "platform", "host", "PlatformOptions.cs"),
                """
                namespace Demo.Platform;
                public sealed class PlatformOptions
                {
                    public const string ConfigurationKey = "PLATFORM_ONLY_KEY";
                }
                """);

            File.WriteAllText(
                Path.Combine(tempDir, "products", "beacon", "BeaconProtocol.cs"),
                """
                namespace Demo.Products;
                public static class BeaconProtocol
                {
                    public const string SecretEnvVar = "PRODUCT_ONLY_SECRET";
                    public static string? Read(Microsoft.Extensions.Configuration.IConfiguration cfg) => cfg[SecretEnvVar];
                }
                """);

            EnvVarExtractorService.ExtractAndValidateEnvVars(checkOnly: true, repoRoot: tempDir)
                .Should().Be(1, "undocumented env vars in platform/ and products/ must fail closed");

            File.WriteAllText(
                Path.Combine(tempDir, "docs", "env", "database.json"),
                """
                {
                  "domain": "database",
                  "title": "Database",
                  "columns": ["Key", "Read by", "Default", "Required"],
                  "entries": [
                    {
                      "key": "PLATFORM_ONLY_KEY",
                      "read_by": "`platform/host/PlatformOptions.cs`",
                      "default": "none",
                      "required": "yes",
                      "example_value": "val1"
                    },
                    {
                      "key": "PRODUCT_ONLY_SECRET",
                      "read_by": "`products/beacon/BeaconProtocol.cs`",
                      "default": "none",
                      "required": "yes",
                      "example_value": "val2"
                    }
                  ]
                }
                """);

            EnvVarExtractorService.ExtractAndValidateEnvVars(checkOnly: true, repoRoot: tempDir)
                .Should().Be(0, "declaring platform/ and products/ keys in docs/env/*.json must pass");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Theory]
    [InlineData("platform/host/MissingPlatformFile.cs")]
    [InlineData("products/beacon/MissingProductFile.cs")]
    public void ExtractAndValidateEnvVars_Shards_RejectsBrokenCitedPathsUnderPlatformAndProducts(string missingCitedPath)
    {
        string tempDir = CreateTempShardedEnvRepo(
            hostingShardJson: $$"""
                {
                  "domain": "hosting",
                  "title": "Hosting",
                  "columns": ["Key", "Read by", "Default", "Required"],
                  "entries": [
                    {
                      "key": "EXISTING_SHARD_VAR",
                      "read_by": "`{{missingCitedPath}}`",
                      "default": "none",
                      "required": "no",
                      "example_value": "val"
                    }
                  ]
                }
                """);
        try
        {
            EnvVarExtractorService.ExtractAndValidateEnvVars(checkOnly: true, repoRoot: tempDir)
                .Should().Be(1, $"broken cited path '{missingCitedPath}' must fail closed");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ExtractAndValidateEnvVars_PreCommit_ReadsStagedGitIndexHermetically()
    {
        string tempDir = CreateTempShardedEnvRepo();
        try
        {
            Directory.CreateDirectory(Path.Combine(tempDir, "products", "beacon"));
            string productFile = Path.Combine(tempDir, "products", "beacon", "BeaconService.cs");
            string shardFile = Path.Combine(tempDir, "docs", "env", "database.json");
            File.WriteAllText(productFile, "namespace Demo;\npublic static class BeaconService { }\n");

            RunGit(tempDir, "init");
            RunGit(tempDir, "config", "user.email", "test@cadence.local");
            RunGit(tempDir, "config", "user.name", "Cadence Test");
            RunGit(tempDir, "add", ".");
            RunGit(tempDir, "-c", "commit.gpgsign=false", "commit", "-m", "initial");

            // Case 1: Unstaged undocumented var on disk must NOT fail pre-commit when the staged index is clean.
            File.WriteAllText(
                productFile,
                """
                namespace Demo;
                public static class BeaconService
                {
                    public const string ConfigurationKey = "UNSTAGED_BEACON_SECRET";
                }
                """);

            EnvVarExtractorService.ExtractAndValidateEnvVars(checkOnly: true, repoRoot: tempDir, preCommit: false)
                .Should().Be(1, "working-tree scan must catch the unstaged undocumented variable");

            EnvVarExtractorService.ExtractAndValidateEnvVars(checkOnly: true, repoRoot: tempDir, preCommit: true)
                .Should().Be(0, "pre-commit mode must read staged blobs and ignore unstaged working-tree edits");

            using (var sharedReader = GitIndexReader.TryOpen(tempDir))
            {
                sharedReader.Should().NotBeNull();
                EnvVarExtractorService.ExtractAndValidateEnvVars(checkOnly: true, repoRoot: tempDir, preCommit: true, indexReader: sharedReader)
                    .Should().Be(0, "pre-commit mode with a shared GitIndexReader must also pass on a clean index");
            }

            // Case 2: Staged undocumented var must fail pre-commit even if an unstaged docs/env/*.json edit declares it on disk.
            RunGit(tempDir, "add", "products/beacon/BeaconService.cs");
            File.WriteAllText(
                shardFile,
                """
                {
                  "domain": "database",
                  "title": "Database",
                  "columns": ["Key", "Read by", "Default", "Required"],
                  "entries": [
                    {
                      "key": "UNSTAGED_BEACON_SECRET",
                      "read_by": "`products/beacon/BeaconService.cs`",
                      "default": "none",
                      "required": "yes",
                      "example_value": "val"
                    }
                  ]
                }
                """);

            EnvVarExtractorService.ExtractAndValidateEnvVars(checkOnly: true, repoRoot: tempDir, preCommit: false)
                .Should().Be(0, "working-tree scan sees the unstaged shard declaration on disk");

            EnvVarExtractorService.ExtractAndValidateEnvVars(checkOnly: true, repoRoot: tempDir, preCommit: true)
                .Should().Be(1, "pre-commit mode must reject staged undocumented var even when unstaged docs/env/*.json declares it on disk");

            // Once the shard declaration is staged as well, pre-commit passes.
            RunGit(tempDir, "add", "docs/env/database.json");
            EnvVarExtractorService.ExtractAndValidateEnvVars(checkOnly: true, repoRoot: tempDir, preCommit: true)
                .Should().Be(0, "staging the matching docs/env/*.json declaration must satisfy pre-commit");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void RunGit(string workingDir, params string[] args)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using Process proc = Process.Start(psi)!;
        string stdout = proc.StandardOutput.ReadToEnd();
        string stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        proc.ExitCode.Should().Be(0, $"git {string.Join(' ', args)} failed: {stdout}\n{stderr}");
    }

    private static string CreateTempShardedEnvRepo(
        string? hostingShardJson = null,
        string? databaseShardJson = null)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cadence-env-shards-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(tempDir, "apps", "test"));
        Directory.CreateDirectory(Path.Combine(tempDir, "docs", "env"));

        File.WriteAllText(
            Path.Combine(tempDir, "apps", "test", "Service.cs"),
            "var x = Environment.GetEnvironmentVariable(\"EXISTING_SHARD_VAR\");");

        File.WriteAllText(
            Path.Combine(tempDir, "docs", "env", "manifest.json"),
            """
            {
              "doc_title": "Environment Variables",
              "doc_intro": [],
              "env_banner": [],
              "domains": ["hosting", "database"]
            }
            """);

        File.WriteAllText(
            Path.Combine(tempDir, "docs", "env", "hosting.json"),
            hostingShardJson ?? """
            {
              "domain": "hosting",
              "title": "Hosting",
              "columns": ["Key", "Read by", "Default", "Required"],
              "entries": [
                {
                  "key": "EXISTING_SHARD_VAR",
                  "read_by": "`apps/test/Service.cs`",
                  "default": "none",
                  "required": "no",
                  "example_value": "val"
                }
              ]
            }
            """);

        File.WriteAllText(
            Path.Combine(tempDir, "docs", "env", "database.json"),
            databaseShardJson ?? """
            {
              "domain": "database",
              "title": "Database",
              "columns": ["Key", "Read by", "Default", "Required"],
              "entries": []
            }
            """);

        File.WriteAllText(Path.Combine(tempDir, ".env.example"), "EXISTING_SHARD_VAR=val\n");
        File.WriteAllText(
            Path.Combine(tempDir, "docs", "ENVIRONMENT_VARIABLES.md"),
            "| Key | Read by | Default |\n| --- | --- | --- |\n| `EXISTING_SHARD_VAR` | `apps/test/Service.cs` | none |\n");

        return tempDir;
    }

    [Fact]
    public void ExtractAndValidateEnvVars_ReturnsExitCode1_WhenCodeVarIsMissingFromEnvExample()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            Directory.CreateDirectory(tempDir);
            Directory.CreateDirectory(Path.Combine(tempDir, "apps", "test"));
            Directory.CreateDirectory(Path.Combine(tempDir, "docs"));

            File.WriteAllText(
                Path.Combine(tempDir, "apps", "test", "Service.cs"),
                "var x = Environment.GetEnvironmentVariable(\"MISSING_ENV_VAR_ABC\");");

            File.WriteAllText(
                Path.Combine(tempDir, ".env.example"),
                "EXISTING_ENV_VAR=default\n");

            File.WriteAllText(
                Path.Combine(tempDir, "docs", "ENVIRONMENT_VARIABLES.md"),
                "| `EXISTING_ENV_VAR` | description | default |");

            int exitCode = EnvVarExtractorService.ExtractAndValidateEnvVars(checkOnly: true, repoRoot: tempDir);
            exitCode.Should().Be(1);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void ExtractAndValidateEnvVars_ReturnsExitCode1_WhenEnvExampleVarIsMissingFromDocs()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            Directory.CreateDirectory(tempDir);
            Directory.CreateDirectory(Path.Combine(tempDir, "apps", "test"));
            Directory.CreateDirectory(Path.Combine(tempDir, "docs"));

            File.WriteAllText(
                Path.Combine(tempDir, "apps", "test", "Service.cs"),
                "var x = Environment.GetEnvironmentVariable(\"VAR_ONE\");");

            File.WriteAllText(
                Path.Combine(tempDir, ".env.example"),
                "VAR_ONE=value1\nVAR_TWO=value2\n");

            File.WriteAllText(
                Path.Combine(tempDir, "docs", "ENVIRONMENT_VARIABLES.md"),
                "| `VAR_ONE` | description | default |");

            int exitCode = EnvVarExtractorService.ExtractAndValidateEnvVars(checkOnly: true, repoRoot: tempDir);
            exitCode.Should().Be(1);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void ExtractAndValidateEnvVars_ReturnsExitCode1_WhenDocConcreteVarIsMissingFromEnvExample()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            Directory.CreateDirectory(Path.Combine(tempDir, "apps", "test"));
            Directory.CreateDirectory(Path.Combine(tempDir, "docs"));

            File.WriteAllText(
                Path.Combine(tempDir, "apps", "test", "Service.cs"),
                "var x = Environment.GetEnvironmentVariable(\"VAR_ONE\");");

            File.WriteAllText(
                Path.Combine(tempDir, ".env.example"),
                "VAR_ONE=value1\n");

            File.WriteAllText(
                Path.Combine(tempDir, "docs", "ENVIRONMENT_VARIABLES.md"),
                "| Key | Read by | Default |\n| --- | --- | --- |\n| `VAR_ONE` | `apps/test/Service.cs` | value1 |\n| `RANDOMIZATION_ALLOCATION_KEY` | `apps/test/Service.cs` | none |\n");

            EnvVarExtractorService.ExtractAndValidateEnvVars(checkOnly: true, repoRoot: tempDir).Should().Be(1);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void ExtractAndValidateEnvVars_ReturnsExitCode1_WhenDocCitesDeletedRepositoryPath()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            Directory.CreateDirectory(Path.Combine(tempDir, "apps", "test"));
            Directory.CreateDirectory(Path.Combine(tempDir, "docs"));

            File.WriteAllText(
                Path.Combine(tempDir, "apps", "test", "Service.cs"),
                "var x = Environment.GetEnvironmentVariable(\"GH_TOKEN\");");

            File.WriteAllText(
                Path.Combine(tempDir, ".env.example"),
                "GH_TOKEN=\n");

            File.WriteAllText(
                Path.Combine(tempDir, "docs", "ENVIRONMENT_VARIABLES.md"),
                "| Key | Read by | Default |\n| --- | --- | --- |\n| `GH_TOKEN` | `packages/tooling_core/src/Services/SyncGithubProjectService.cs:10` | none |\n");

            EnvVarExtractorService.ExtractAndValidateEnvVars(checkOnly: true, repoRoot: tempDir).Should().Be(1);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void ExtractAndValidateEnvVars_ExtractsIConfigurationKeysAndConstants()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            Directory.CreateDirectory(tempDir);
            Directory.CreateDirectory(Path.Combine(tempDir, "apps", "execution"));
            Directory.CreateDirectory(Path.Combine(tempDir, "docs"));

            File.WriteAllText(
                Path.Combine(tempDir, "apps", "execution", "AllocationProtectionOptions.cs"),
                """
                namespace Demo;
                public sealed class AllocationProtectionOptions
                {
                    public const string ConfigurationKey = "RANDOMIZATION_ALLOCATION_KEY";
                }
                """);

            File.WriteAllText(
                Path.Combine(tempDir, "apps", "execution", "Program.cs"),
                """
                var authority = builder.Configuration["OIDC_AUTHORITY"];
                var httpsMeta = builder.Configuration.GetValue("OIDC_REQUIRE_HTTPS_METADATA", true);
                var key = builder.Configuration[AllocationProtectionOptions.ConfigurationKey];
                """);

            File.WriteAllText(
                Path.Combine(tempDir, ".env.example"),
                "OIDC_AUTHORITY=http://localhost:8080/realms/cadence\nOIDC_REQUIRE_HTTPS_METADATA=false\n");

            File.WriteAllText(
                Path.Combine(tempDir, "docs", "ENVIRONMENT_VARIABLES.md"),
                "| Key | Description |\n| --- | --- |\n| `OIDC_AUTHORITY` | a |\n| `OIDC_REQUIRE_HTTPS_METADATA` | b |\n| `RANDOMIZATION_ALLOCATION_KEY` | c |\n");

            int missingConstResult = EnvVarExtractorService.ExtractAndValidateEnvVars(checkOnly: true, repoRoot: tempDir);
            missingConstResult.Should().Be(1);

            File.WriteAllText(
                Path.Combine(tempDir, ".env.example"),
                "OIDC_AUTHORITY=http://localhost:8080/realms/cadence\nOIDC_REQUIRE_HTTPS_METADATA=false\nRANDOMIZATION_ALLOCATION_KEY=placeholder\n");

            int synchronizedResult = EnvVarExtractorService.ExtractAndValidateEnvVars(checkOnly: true, repoRoot: tempDir);
            synchronizedResult.Should().Be(0);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void ExtractAndValidateEnvVars_IgnoresPathAndMatchesEnvExampleKeysExactly()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            Directory.CreateDirectory(tempDir);
            Directory.CreateDirectory(Path.Combine(tempDir, "packages", "tooling"));
            Directory.CreateDirectory(Path.Combine(tempDir, "docs"));

            File.WriteAllText(
                Path.Combine(tempDir, "packages", "tooling", "Launcher.cs"),
                """
                var path = Environment.GetEnvironmentVariable("PATH");
                var custom = Environment.GetEnvironmentVariable("CUSTOM_KEY");
                """);

            File.WriteAllText(
                Path.Combine(tempDir, ".env.example"),
                """
                CADENCE_ENV=development
                MY_CUSTOM_KEY_EXTRA=1
                """);

            File.WriteAllText(
                Path.Combine(tempDir, "docs", "ENVIRONMENT_VARIABLES.md"),
                "| Key | Description |\n| --- | --- |\n| `CADENCE_ENV` | a |\n| `MY_CUSTOM_KEY_EXTRA` | b |\n");

            int substringOnlyResult = EnvVarExtractorService.ExtractAndValidateEnvVars(checkOnly: true, repoRoot: tempDir);
            substringOnlyResult.Should().Be(1);

            File.WriteAllText(
                Path.Combine(tempDir, ".env.example"),
                """
                CADENCE_ENV=development
                CUSTOM_KEY=1
                """);

            File.WriteAllText(
                Path.Combine(tempDir, "docs", "ENVIRONMENT_VARIABLES.md"),
                "| Key | Description |\n| --- | --- |\n| `CADENCE_ENV` | a |\n| `CUSTOM_KEY` | b |\n");

            int exactMatchResult = EnvVarExtractorService.ExtractAndValidateEnvVars(checkOnly: true, repoRoot: tempDir);
            exactMatchResult.Should().Be(0);

            File.WriteAllText(
                Path.Combine(tempDir, "packages", "tooling", "retired.py"),
                "import os\nx = os.environ.get(\"RETIRED_PYTHON_ONLY_VAR\")\n");

            EnvVarExtractorService.ExtractAndValidateEnvVars(checkOnly: true, repoRoot: tempDir)
                .Should().Be(0, ".py files are no longer scanned for environment variables");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void CreateScaffoldServiceStartInfo_PassesServiceNameAsPositionalFirstArgument()
    {
        var psi = ScaffoldCommands.CreateScaffoldServiceStartInfo("clinical_billing");

        psi.FileName.Should().Be("bash");
        psi.ArgumentList.Should().Equal("scripts/migrate_service_wizard.sh", "clinical_billing");
        psi.ArgumentList.Should().NotContain("-ServiceName");
    }

    private static string QualityGateOrchestratorFindRepoRoot()
    {
        string current = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(current))
        {
            if (File.Exists(Path.Combine(current, "Cadence.slnx"))) return current;
            string? parent = Directory.GetParent(current)?.FullName;
            if (parent == current) break;
            current = parent ?? "";
        }
        return Directory.GetCurrentDirectory();
    }
}
