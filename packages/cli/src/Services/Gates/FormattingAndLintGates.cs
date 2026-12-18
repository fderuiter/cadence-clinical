using System.Collections.Generic;

using Cadence.Cli.Services.Runners;
using Cadence.ToolingCore.Services;

namespace Cadence.Cli.Services.Gates;

/// <summary>Formatting, linting, hygiene, secrets-baseline normalization, and duplication quality gates (gates 1–14).</summary>
public static class FormattingAndLintGates
{
    public static IReadOnlyList<QualityGate> All { get; } =
    [
        new("dotnet-format", [], "Whitespace formatting against `.editorconfig` (`dotnet format whitespace`)",
            ctx => DotnetFormatGateRunner.CheckDotnetFormat(ctx, "whitespace"))
        {
            TakesFiles = true,
            PreCommit = PreCommitMode.Quick,
            PreCommitNote = "checks staged C# blobs; fails closed when `dotnet` is missing",
        },
        new("dotnet-format-style", [], "Roslyn code-style rules (`dotnet format style`)",
            ctx => DotnetFormatGateRunner.CheckDotnetFormat(ctx, "style"))
        {
            TakesFiles = true,
            PreCommit = PreCommitMode.Quick,
            PreCommitNote = "checks staged C# files and fails closed when `dotnet` is missing or unstaged edits overlap MSBuild inputs",
        },
        new("prettier", [], "Prettier formatting across JS, TS (`.js`, `.jsx`, `.mjs`, `.cjs`, `.ts`, `.tsx`, `.mts`, `.cts`), Vue, CSS, JSON, Markdown and YAML files",
            ctx => FrontendQualityGateService.CheckPrettier(ctx.RepoRoot, ctx.TargetFiles, ctx.PreCommit, ctx.IndexReader) == 0)
        {
            TakesFiles = true,
            PreCommit = PreCommitMode.Quick,
            PreCommitNote = "streams staged JS, TS (`.js`, `.jsx`, `.mjs`, `.cjs`, `.ts`, `.tsx`, `.mts`, `.cts`), Vue, CSS, JSON, Markdown and YAML blobs over stdin; fails closed when `pnpm` or `node_modules` is missing",
        },
        new("eslint", [], "Frontend ESLint and duplicate store identifier checks across tracked JS, TS (`.js`, `.jsx`, `.mjs`, `.cjs`, `.ts`, `.tsx`, `.mts`, `.cts`), Vue, and CSS files via root eslint.config.mjs",
            ctx => FrontendQualityGateService.CheckEslint(ctx.RepoRoot, ctx.TargetFiles, ctx.PreCommit, ctx.IndexReader) == 0)
        {
            TakesFiles = true,
            PreCommit = PreCommitMode.Quick,
            PreCommitNote = "lints staged JS, TS (`.js`, `.jsx`, `.mjs`, `.cjs`, `.ts`, `.tsx`, `.mts`, `.cts`), Vue and CSS blobs over stdin; fails closed when `pnpm` or `node_modules` is missing",
        },
        new("typecheck", ["validate-typecheck"],
            "Workspace TypeScript and Vue SFC typecheck (`pnpm -r typecheck` via `vue-tsc` and `tsc`)",
            ctx => FrontendQualityGateService.CheckTypecheck(ctx.RepoRoot, ctx.TargetFiles, ctx.PreCommit, ctx.IndexReader) == 0)
        {
            TakesFiles = true,
            PreCommit = PreCommitMode.Quick,
            PreCommitNote = "runs `pnpm -r typecheck` when staged JS, TS (`.js`, `.jsx`, `.mjs`, `.cjs`, `.ts`, `.tsx`, `.mts`, `.cts`), Vue, JSON or YAML files are present; fails closed when `pnpm` or `node_modules` is missing",
        },
        new("actionlint", ["validate-workflows"],
            "GitHub Actions workflow and composite-action static analysis via `actionlint` from `.cadence/bin` or `PATH` (fails closed when missing)",
            ctx => CliLinterGateService.RunActionlint(ctx.RepoRoot, ctx.TargetFiles, ctx.PreCommit, ctx.IndexReader) == 0)
        {
            TakesFiles = true,
            PreCommit = PreCommitMode.Quick,
            PreCommitNote = "validates staged `.github/workflows` and `.github/actions` blobs; fails closed when `actionlint` is missing",
        },
        new("hadolint", ["hadolint-docker", "validate-dockerfiles"],
            "Dockerfile best-practice and syntax linting (`hadolint --failure-threshold warning`) from `.cadence/bin` or `PATH` (fails closed when missing)",
            ctx => CliLinterGateService.RunHadolint(ctx.RepoRoot, ctx.TargetFiles, ctx.PreCommit, ctx.IndexReader) == 0)
        {
            TakesFiles = true,
            PreCommit = PreCommitMode.Quick,
            PreCommitNote = "lints staged `Dockerfile*` blobs; fails closed when `hadolint` is missing",
        },
        new("shellcheck", ["lint-shell", "validate-shell"],
            "POSIX and Bash script static analysis (`shellcheck -x`) across `*.sh` and `.githooks/*` from `.cadence/bin` or `PATH` (fails closed when missing)",
            ctx => CliLinterGateService.RunShellcheck(ctx.RepoRoot, ctx.TargetFiles, ctx.PreCommit, ctx.IndexReader) == 0)
        {
            TakesFiles = true,
            PreCommit = PreCommitMode.Quick,
            PreCommitNote = "lints staged `*.sh` and `.githooks/*` blobs with `-x`; fails closed when `shellcheck` is missing",
        },
        new("yaml", ["check-yaml", "validate-yaml"],
            "YAML 1.2 syntax, indentation, quoted scalars, flow brackets and duplicate mapping keys",
            ctx => YamlSyntaxValidatorService.ValidateYaml(ctx.TargetFiles, ctx.RepoRoot, ctx.PreCommit, ctx.IndexReader) == 0)
        { TakesFiles = true },
        new("trailing-whitespace", ["check-trailing-whitespace"],
            "No trailing spaces or tabs at the end of lines in text files",
            ctx => FileHygieneValidatorService.ValidateTrailingWhitespace(ctx.TargetFiles, ctx.RepoRoot, ctx.PreCommit, ctx.IndexReader) == 0)
        { TakesFiles = true },
        new("end-of-file", ["end-of-file-fixer", "eof-newline"],
            "Non-empty UTF-8 text files end with a newline character",
            ctx => FileHygieneValidatorService.ValidateEndOfFileNewline(ctx.TargetFiles, ctx.RepoRoot, ctx.PreCommit, ctx.IndexReader) == 0)
        { TakesFiles = true },
        new("no-emojis", ["check-no-emojis", "validate-no-emojis"],
            "Zero Unicode emoji, regional indicator flag, or keycap glyphs across `packages/ui`, `apps/web`, `apps/subject-portal`, `packages/demo-fixtures`, and `docs/.vitepress/theme` (ADR-2679)",
            ctx => EmojiValidatorService.Validate(ctx.RepoRoot, ctx.TargetFiles, ctx.PreCommit, ctx.IndexReader))
        { TakesFiles = true },
        new("clean-secrets", ["clean-secrets-baseline"],
            "Verifies `baselines/secrets/config.json` and `baselines/secrets/*.secrets.baseline.json` shards are valid, normalized JSON with the canonical exclusion filter without mutating them",
            ctx => SecretsBaselineCleanerService.CleanSecretsBaseline(repoRoot: ctx.RepoRoot, check: true, preCommit: ctx.PreCommit, indexReader: ctx.IndexReader) == 0)
        {
            PreCommit = PreCommitMode.Quick,
            PreCommitNote = "validates staged `baselines/secrets/` JSON shards without mutating the working tree",
        },
        new("duplication", ["detect-code-duplication"],
            "Duplicated code blocks over 15 normalized lines across `.cs`, `.js`, `.jsx`, `.mjs`, `.cjs`, `.ts`, `.tsx`, `.mts`, `.cts`, `.vue` and `.css` files (including intra-file clones in JS, TS, and Vue), ratcheted by `.duplication-baseline.txt`",
            ctx => DuplicationDetectorService.DetectDuplication(ctx.Files, ctx.RepoRoot, ctx.PreCommit, ctx.IndexReader) == 0)
        { TakesFiles = true },
    ];
}
