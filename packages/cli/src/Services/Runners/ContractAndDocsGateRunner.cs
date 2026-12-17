using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Cadence.ToolingCore.Services;

namespace Cadence.Cli.Services.Runners;

/// <summary>Runs the <c>cli-docs</c>, <c>schema-doc</c>, and <c>demo-manifest</c> quality gates.</summary>
public static class ContractAndDocsGateRunner
{
    /// <summary>Both halves of the <c>cli-docs</c> gate, so one failure does not hide the other.</summary>
    public static bool CheckCliDocs(string repoRoot)
    {
        bool commandsDocumented = CliDocsGeneratorService.GenerateCliDocs(check: true, repoRoot: repoRoot) == 0;
        bool tablesCurrent = GateDocs.Check(repoRoot);
        return commandsDocumented && tablesCurrent;
    }

    public static bool CheckSchemaDoc(GateContext ctx)
    {
        if (ctx.TargetFiles is { Length: 0 })
        {
            return true;
        }

        if (ctx.PreCommit)
        {
            var files = ctx.TargetFiles ?? (IEnumerable<string>)PreCommitOpenApiService.GetStagedFiles(ctx.RepoRoot);
            if (!files.Any(AffectsSchemaDocGate))
            {
                Console.WriteLine("Staged changes do not include Entity Framework entities, migrations, or configurations. Skipping schema documentation check...");
                return true;
            }
        }
        else if (ctx.Files is not null && !ctx.Files.Any(AffectsSchemaDocGate))
        {
            return true;
        }

        return SchemaDocGeneratorService.GenerateSchemaDocumentation(
            validate: true,
            repoRoot: ctx.RepoRoot,
            preCommit: ctx.PreCommit,
            indexReader: ctx.IndexReader) == 0;
    }

    public static bool CheckDemoManifest(GateContext ctx)
    {
        if (ctx.TargetFiles is { Length: 0 })
        {
            return true;
        }

        if (ctx.PreCommit)
        {
            var files = ctx.TargetFiles is not null
                ? (IEnumerable<string>)ctx.TargetFiles
                : PreCommitOpenApiService.GetStagedFiles(ctx.RepoRoot);

            if (!files.Any(f => AffectsDemoManifest(ctx.RepoRoot, f)))
            {
                Console.WriteLine("Staged changes do not touch demo seed or fixture inputs. Skipping demo manifest check...");
                return true;
            }

            var reader = GitIndexReader.ResolvePreCommitReader(ctx.RepoRoot, preCommit: true, ctx.IndexReader, out var ownedReader);
            using (ownedReader)
            {
                if (reader is { HasAuthoritativeIndex: true })
                {
                    using var stagedWorkspace = reader.Materialize(
                    [
                        DemoManifestGeneratorService.DemoSeedRelativePath,
                        DemoManifestGeneratorService.RealmRelativePath,
                        DemoManifestGeneratorService.ManifestJsRelativePath,
                        DemoManifestGeneratorService.ManifestDtsRelativePath,
                    ]);
                    return DemoManifestGeneratorService.GenerateDemoManifest(validateOnly: true, repoRoot: stagedWorkspace.RootPath) == 0;
                }
            }
        }
        else if (ctx.Files is not null && !ctx.Files.Any(f => AffectsDemoManifest(ctx.RepoRoot, f)))
        {
            return true;
        }

        return DemoManifestGeneratorService.GenerateDemoManifest(validateOnly: true, repoRoot: ctx.RepoRoot) == 0;
    }

    private static bool AffectsSchemaDocGate(string file)
    {
        if (PreCommitOpenApiService.AffectsEfCoreSchema(file))
        {
            return true;
        }

        string normalized = file.Replace('\\', '/');
        return normalized.StartsWith("docs/schema/", StringComparison.OrdinalIgnoreCase) &&
               normalized.EndsWith(".md", StringComparison.OrdinalIgnoreCase);
    }

    private static bool AffectsDemoManifest(string repoRoot, string file)
    {
        string rel = Path.IsPathRooted(file)
            ? Path.GetRelativePath(repoRoot, file)
            : file;
        string normalized = rel.Replace('\\', '/');
        if (normalized.StartsWith("./", StringComparison.Ordinal))
        {
            normalized = normalized[2..];
        }

        return normalized.StartsWith("packages/demo-fixtures/", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(normalized, DemoManifestGeneratorService.DemoSeedRelativePath, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(normalized, DemoManifestGeneratorService.KernelSeedRelativePath, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(normalized, DemoManifestGeneratorService.RealmRelativePath, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(normalized, "packages/tooling_core/src/Services/DemoManifestGeneratorService.cs", StringComparison.OrdinalIgnoreCase);
    }
}
