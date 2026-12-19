using System.CommandLine;

using Cadence.Cli.Services;
using Cadence.Compliance;
using Cadence.ToolingCore.Services;

namespace Cadence.Cli.Commands;

/// <summary>Options for the tool commands that take any; the rest are registered directly in <c>Program.cs</c>.</summary>
public static class ToolCommands
{
    public static void ConfigureFix(Command command)
    {
        var full = new Option<bool>("--full")
        {
            Description = "Force full regeneration of EF Core schema docs, all OpenAPI specs, API docs, and web client types",
        };
        var openApi = new Option<bool>("--openapi")
        {
            Description = "Force OpenAPI specification export, API docs generation, and web client type generation",
        };
        var syncIndex = new Option<bool>("--sync-index")
        {
            Description = "Also rewrite derived ADR and documentation index shards locally (normally regenerated post-merge by repo-sync.yml)",
        };
        command.Options.Add(full);
        command.Options.Add(openApi);
        command.Options.Add(syncIndex);
        command.SetAction(result => SelfHealService.ExecuteSelfHealing(
            full: result.GetValue(full),
            openApi: result.GetValue(openApi),
            syncCliDocs: GateDocs.Write,
            syncIndex: result.GetValue(syncIndex)));
    }

    public static void ConfigureCleanSecretsBaseline(Command command)
    {
        var check = new Option<bool>("--check")
        {
            Description = "Only check that baselines/secrets/ config and shards are normalized without modifying them; exit 1 when they are not",
        };
        command.Options.Add(check);
        command.SetAction(result => SecretsBaselineCleanerService.CleanSecretsBaseline(check: result.GetValue(check)));
    }

    public static void ConfigureExtractEnvVars(Command command)
    {
        var check = new Option<bool>("--check") { Description = "Check environment variables without modifying documentation" };
        command.Options.Add(check);
        command.SetAction(result => EnvVarExtractorService.ExtractAndValidateEnvVars(checkOnly: result.GetValue(check)));
    }

    public static void ConfigureSyncOpenApiSpec(Command command)
    {
        var validate = new Option<bool>("--validate") { Description = "Only report whether docs/openapi matches the services; exit 1 when it does not" };
        var emitUnified = new Option<string?>("--emit-unified")
        {
            Description = "Opt-in path to emit an aggregated unified OpenAPI specification (for release/CI packaging; not committed by default)",
        };
        command.Options.Add(validate);
        command.Options.Add(emitUnified);
        command.SetAction(result => OpenApiSyncService.SyncOpenApiSpec(
            validate: result.GetValue(validate),
            emitUnifiedPath: result.GetValue(emitUnified)));
    }

    public static void ConfigureGenerateApiDocs(Command command)
    {
        var validate = new Option<bool>("--validate") { Description = "Only report whether docs/api matches docs/openapi; exit 1 when it does not" };
        command.Options.Add(validate);
        command.SetAction(result => ApiDocsGeneratorService.GenerateApiDocs(validate: result.GetValue(validate)));
    }

    public static void ConfigureGenerateSchemaDoc(Command command)
    {
        var validate = new Option<bool>("--validate") { Description = "Only report whether docs/schema matches the EF Core models; exit 1 when it does not" };
        command.Options.Add(validate);
        command.SetAction(result => SchemaDocGeneratorService.GenerateSchemaDocumentation(validate: result.GetValue(validate)));
    }

    public static void ConfigureGenerateCliDocs(Command command)
    {
        var check = new Option<bool>("--check")
        {
            Description = "Only check that docs/cli.md documents every command and that all synthesized doc regions match code metadata",
        };
        var outputDir = new Option<string?>("--output-dir")
        {
            Description = "Write build-time synthesized CLI/CI reference fragments into the given directory without modifying committed docs",
        };
        command.Options.Add(check);
        command.Options.Add(outputDir);
        command.SetAction(result =>
        {
            string repoRoot = QualityGateOrchestrator.FindRepoRoot();
            string? targetDir = result.GetValue(outputDir);
            if (!string.IsNullOrWhiteSpace(targetDir))
            {
                return GateDocs.WriteBuildTime(repoRoot, targetDir);
            }

            if (result.GetValue(check))
            {
                return QualityGates.Find("cli-docs")!.Run(new GateContext(repoRoot)) ? 0 : 1;
            }

            return GateDocs.Write(repoRoot) | CliDocsGeneratorService.GenerateCliDocs(check: false, repoRoot: repoRoot);
        });
    }

    public static void ConfigureGenerateDocIndex(Command command)
    {
        var check = new Option<bool>("--check") { Description = "Only check that category documentation shards and docs/DOCUMENTATION_INDEX.md are complete and sorted without modifying them" };
        command.Options.Add(check);
        command.SetAction(result => DocIndexSyncService.SyncDocIndex(check: result.GetValue(check)));
    }

    public static void ConfigureGenerateDemoManifest(Command command)
    {
        var check = new Option<bool>("--check")
        {
            Description = "Check in-memory parity between demo-seed.json and cadence-realm.json and verify no legacy manifest.js or manifest.d.ts exists",
        };
        command.Options.Add(check);
        command.SetAction(result => DemoManifestGeneratorService.GenerateDemoManifest(validateOnly: result.GetValue(check)));
    }

    public static void ConfigureGenerateRtm(Command command)
    {
        var validate = new Option<bool>("--validate") { Description = "Write nothing; fail if a mapped test failed" };
        var draft = new Option<bool>("--draft") { Description = "Mark tests as unverified when the test report is missing" };
        command.Options.Add(validate);
        command.Options.Add(draft);
        command.SetAction(result => RtmGeneratorService.GenerateRtm(
            draft: result.GetValue(draft), validateOnly: result.GetValue(validate), requireCurrentSnapshot: GxpSnapshotPolicy.IsSnapshotMode()));
    }

    public static void ConfigureComplianceUtility(Command command)
    {
        var sanitize = new Option<bool>("--sanitize") { Description = "Upper-case @req:PRD-... tags in docs/**/*.md" };
        command.Options.Add(sanitize);
        command.SetAction(result => ComplianceUtilityService.ExecuteComplianceUtility(sanitize: result.GetValue(sanitize)));
    }
}
