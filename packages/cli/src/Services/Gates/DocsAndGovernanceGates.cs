using System.Collections.Generic;

using Cadence.Cli.Services.Runners;
using Cadence.ToolingCore.Services;

namespace Cadence.Cli.Services.Gates;

/// <summary>Documentation, ADR, architecture-drift, environment, README, and CODEOWNERS quality gates (gates 15–23).</summary>
public static class DocsAndGovernanceGates
{
    public static IReadOnlyList<QualityGate> All { get; } =
    [
        new("cli-docs", ["validate-cli-docs"],
            "`docs/cli.md` documents every command in `Program.cs` and `PortCheckerService` ports, and all synthesized doc regions match code metadata",
            ctx => ContractAndDocsGateRunner.CheckCliDocs(ctx.RepoRoot)),
        new("adrs", ["validate-adrs"], "ADR schema, unique IDs, alphabetical sorting across `docs/adr/<domain>/index.md` and `docs/adr/legacy-index.md`, and an ADR for architectural changes",
            ctx => AdrValidatorService.ValidateAdrs(checkGitDiff: true, repoRoot: ctx.RepoRoot, preCommit: ctx.PreCommit, baseRef: ctx.BaseRef, pushBefore: ctx.PushBefore, eventName: ctx.EventName, gitRef: ctx.GitRef, indexReader: ctx.IndexReader))
        {
            PreCommit = PreCommitMode.Quick,
            PreCommitNote = "checks staged files for architectural changes, accepting ADRs already added on the branch",
        },
        new("arch-drift", ["validate-architecture-drift"],
            "Fail-closed parity of `docker/docker-compose.yml`, `ServiceTopology`, Vite ports, `core` hosts, EF Core module schemas, `RequireElectronicSignature` endpoints, durable signature token stores, and `GxPAuditInterceptor` hosts across `ARCHITECTURE.md`, `docs/OPERATIONAL_DATABASE.md`, and `docs/SDLC/Signature_Token_Cryptographic_Contract.md`",
            ctx => ArchitectureDriftValidatorService.ValidateArchitectureDrift(ctx.RepoRoot) == 0),
        new("sanitizer", ["path-requirement-sanitizer"],
            "Requirement tags in Markdown are upper case (`@req:PRD-…`); fixes them in normal mode and reports errors read-only during pre-commit",
            ctx => ComplianceUtilityService.CheckRequirementTags(ctx.RepoRoot, ctx.Files, ctx.PreCommit, ctx.IndexReader) == 0)
        {
            TakesFiles = true,
            PreCommit = PreCommitMode.Quick,
            PreCommitNote = "reports lowercase `@req:prd-…` tags in staged Markdown blobs without rewriting working-tree files",
        },
        new("markdown", ["validate-markdown"],
            "Markdown structure, links, and paths into .NET test project folders (`tests/Cadence.*`) that no longer exist",
            ctx => MarkdownValidatorService.ValidateMarkdown(ctx.Files, ctx.RepoRoot, ctx.PreCommit, ctx.IndexReader) == 0)
        { TakesFiles = true },
        new("env-vars", ["validate-environment-variables"],
            "Parity of environment variables across `apps/`, `packages/`, `platform/`, and `products/` source code and `docs/env/*.json` shards (or `.env.example` and `docs/ENVIRONMENT_VARIABLES.md`), plus existence of every cited repository path (hermetic staged-blob reads in pre-commit)",
            ctx => EnvVarExtractorService.ExtractAndValidateEnvVars(checkOnly: true, repoRoot: ctx.RepoRoot, preCommit: ctx.PreCommit, indexReader: ctx.IndexReader) == 0),
        new("dev-env", ["validate-dev-environment", "dev-environment"],
            "Service ports, Vite ports, database schemas, `core` profile hosts, and standalone startup keys in `docs/LOCAL_DEV_ENVIRONMENT.md` match `ServiceTopology`, the gateway, and the Aspire AppHost",
            ctx => DevEnvironmentValidatorService.ValidateDevEnvironment(ctx.RepoRoot) == 0),
        new("readmes", ["validate-readmes"], "Each directory under `apps/` and `packages/` has a README with a title",
            ctx => ReadmeValidatorService.ValidateReadmes(ctx.RepoRoot) == 0),
        new("codeowners", ["validate-codeowners"], "Path pattern existence and owner handle syntax in `.github/CODEOWNERS`",
            ctx => CodeownersValidatorService.ValidateCodeowners(ctx.RepoRoot) == 0),
    ];
}
