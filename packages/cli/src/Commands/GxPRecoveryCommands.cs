using System;
using System.Collections.Generic;
using System.CommandLine;
using System.CommandLine.Parsing;
using System.Linq;

using Cadence.Cli.Services.Recovery;

namespace Cadence.Cli.Commands;

/// <summary>
/// Native AOT <c>cadence gxp recovery</c> command group configuration (<c>CORE-FEAT-753</c>, <c>CORE-FEAT-754</c>,
/// <c>CORE-FEAT-755</c>): logical snapshot capture, isolated candidate reconciliation, and epoch activation.
/// </summary>
public static class GxPRecoveryCommands
{
    public const int ExitSuccess = GxPRecoveryCommandRunner.ExitSuccess;
    public const int ExitError = GxPRecoveryCommandRunner.ExitError;
    public const int ExitUnauthorized = GxPRecoveryCommandRunner.ExitUnauthorized;
    public const int ExitIneligibleOrBlocked = GxPRecoveryCommandRunner.ExitIneligibleOrBlocked;

    public static void ConfigureCapture(Command command)
    {
        var connection = CreateOption<string?>("--connection", "PostgreSQL 18 connection string (defaults to ConnectionStrings__cadence or POSTGRES_CONNECTION_STRING)");
        var outputDir = CreateRequiredOption<string>("--output-dir", "Directory where backup-manifest.json, SHA256SUMS, and snapshot artifacts are written");
        var tenants = CreateRequiredMultiOption("--tenant", "Tenant UUID(s) included in the backup scope (repeatable)");
        var authorizedTenants = CreateMultiOption("--authorized-tenant", "Tenant UUID(s) the caller is authorized for (defaults to --tenant)");
        var actor = CreateOption<string>("--actor", "Accountable operator actor ID", defaultValue: "recovery-operator@cadence.local"); // deid-ignore
        var capabilities = CreateMultiOption("--capability", "Granted recovery capability(ies) (defaults to recovery.capture)");
        var reason = CreateOption<string>("--reason", "GxP reason for change", defaultValue: "Consistent GxP logical snapshot backup capture");
        var signingKey = CreateOption<string?>("--signing-key", "HMAC-SHA256 signing key (or set CADENCE_RECOVERY_SIGNING_KEY)");
        var includeBlinded = new Option<bool>("--include-blinded") { Description = "Request blinded scope metadata (requires --allow-blinded)" };
        var allowBlinded = new Option<bool>("--allow-blinded") { Description = "Grant caller explicit blinding authority" };
        var logicalOnly = new Option<bool>("--logical-only") { Description = "Capture logical snapshot digests without invoking pg_dump" };
        var pgDump = CreateOption<string?>("--pg-dump", "Path to pg_dump executable (defaults to pg_dump on PATH)");
        var json = new Option<bool>("--json") { Description = "Emit structured JSON output to stdout" };

        command.Options.Add(connection);
        command.Options.Add(outputDir);
        command.Options.Add(tenants);
        command.Options.Add(authorizedTenants);
        command.Options.Add(actor);
        command.Options.Add(capabilities);
        command.Options.Add(reason);
        command.Options.Add(signingKey);
        command.Options.Add(includeBlinded);
        command.Options.Add(allowBlinded);
        command.Options.Add(logicalOnly);
        command.Options.Add(pgDump);
        command.Options.Add(json);

        command.SetAction(result =>
        {
            var opts = new CaptureCommandOptions(
                ConnectionString: result.GetValue(connection),
                OutputDirectory: result.GetValue(outputDir)!,
                TenantIds: result.GetValue(tenants) ?? [],
                AuthorizedTenantIds: result.GetValue(authorizedTenants) ?? [],
                ActorId: result.GetValue(actor)!,
                Capabilities: result.GetValue(capabilities) ?? [],
                ReasonForChange: result.GetValue(reason)!,
                SigningKey: result.GetValue(signingKey),
                IncludeBlindedRecords: result.GetValue(includeBlinded),
                CanAccessBlindedScope: result.GetValue(allowBlinded),
                LogicalOnly: result.GetValue(logicalOnly),
                PgDumpExecutable: result.GetValue(pgDump),
                EmitJson: result.GetValue(json));

            return GxPRecoveryCommandRunner.ExecuteCaptureAsync(opts, Console.Out, Console.Error).GetAwaiter().GetResult();
        });
    }

    public static void ConfigureReconcile(Command command)
    {
        var manifest = CreateRequiredOption<string>("--manifest", "Path to backup-manifest.json produced by capture");
        var artifactDir = CreateOption<string?>("--artifact-dir", "Directory containing exported backup artifacts (defaults to manifest directory)");
        var candidateConnection = CreateRequiredOption<string>("--candidate-connection", "Isolated PostgreSQL 18 candidate database connection string");
        var primaryConnection = CreateOption<string?>("--primary-connection", "Optional primary database connection string used to enforce candidate isolation");
        var outputDir = CreateRequiredOption<string>("--output-dir", "Directory where reconciliation-report.json, reconciliation-report.md, and reconciliation-certificate.json are written");
        var authorizedTenants = CreateMultiOption("--authorized-tenant", "Tenant UUID(s) the caller is authorized for (defaults to manifest scope)");
        var actor = CreateOption<string>("--actor", "Accountable operator actor ID", defaultValue: "recovery-operator@cadence.local"); // deid-ignore
        var capabilities = CreateMultiOption("--capability", "Granted recovery capability(ies) (defaults to recovery.reconcile)");
        var signingKey = CreateOption<string?>("--signing-key", "HMAC-SHA256 signing key (or set CADENCE_RECOVERY_SIGNING_KEY)");
        var allowBlinded = new Option<bool>("--allow-blinded") { Description = "Grant caller explicit blinding authority" };
        var skipRestore = new Option<bool>("--skip-restore") { Description = "Skip pg_restore when candidate database is already restored" };
        var allowUnsealed = new Option<bool>("--allow-unsealed") { Description = "Allow reconciliation when audit chain head is not yet sealed (not recommended for production)" };
        var pgRestore = CreateOption<string?>("--pg-restore", "Path to pg_restore executable (defaults to pg_restore on PATH)");
        var json = new Option<bool>("--json") { Description = "Emit structured JSON output to stdout" };

        command.Options.Add(manifest);
        command.Options.Add(artifactDir);
        command.Options.Add(candidateConnection);
        command.Options.Add(primaryConnection);
        command.Options.Add(outputDir);
        command.Options.Add(authorizedTenants);
        command.Options.Add(actor);
        command.Options.Add(capabilities);
        command.Options.Add(signingKey);
        command.Options.Add(allowBlinded);
        command.Options.Add(skipRestore);
        command.Options.Add(allowUnsealed);
        command.Options.Add(pgRestore);
        command.Options.Add(json);

        command.SetAction(result =>
        {
            var opts = new ReconcileCommandOptions(
                ManifestPath: result.GetValue(manifest)!,
                ArtifactDirectory: result.GetValue(artifactDir),
                CandidateConnectionString: result.GetValue(candidateConnection)!,
                PrimaryConnectionString: result.GetValue(primaryConnection),
                OutputDirectory: result.GetValue(outputDir)!,
                AuthorizedTenantIds: result.GetValue(authorizedTenants) ?? [],
                ActorId: result.GetValue(actor)!,
                Capabilities: result.GetValue(capabilities) ?? [],
                SigningKey: result.GetValue(signingKey),
                CanAccessBlindedScope: result.GetValue(allowBlinded),
                SkipRestore: result.GetValue(skipRestore),
                RequireAllChainsSealed: !result.GetValue(allowUnsealed),
                PgRestoreExecutable: result.GetValue(pgRestore),
                EmitJson: result.GetValue(json));

            return GxPRecoveryCommandRunner.ExecuteReconcileAsync(opts, Console.Out, Console.Error).GetAwaiter().GetResult();
        });
    }

    public static void ConfigureActivate(Command command)
    {
        var connection = CreateOption<string?>("--connection", "Target PostgreSQL 18 database connection string (defaults to ConnectionStrings__cadence or POSTGRES_CONNECTION_STRING)");
        var certificate = CreateRequiredOption<string>("--certificate", "Path to signed reconciliation-certificate.json");
        var tenants = CreateRequiredMultiOption("--tenant", "Tenant UUID(s) included in activation scope (repeatable)");
        var authorizedTenants = CreateMultiOption("--authorized-tenant", "Tenant UUID(s) the caller is authorized for (defaults to --tenant)");
        var actor = CreateOption<string>("--actor", "Accountable recovery approver actor ID", defaultValue: "recovery-approver@cadence.local"); // deid-ignore
        var capabilities = CreateMultiOption("--capability", "Granted recovery capability(ies) (defaults to recovery.activate)");
        var reason = CreateRequiredOption<string>("--reason", "GxP reason for recovery activation");
        var signingKey = CreateOption<string?>("--signing-key", "HMAC-SHA256 signing key (or set CADENCE_RECOVERY_SIGNING_KEY)");
        var outputFile = CreateOption<string?>("--output", "Optional file path to write the structured JSON activation outcome");
        var json = new Option<bool>("--json") { Description = "Emit structured JSON output to stdout" };

        command.Options.Add(connection);
        command.Options.Add(certificate);
        command.Options.Add(tenants);
        command.Options.Add(authorizedTenants);
        command.Options.Add(actor);
        command.Options.Add(capabilities);
        command.Options.Add(reason);
        command.Options.Add(signingKey);
        command.Options.Add(outputFile);
        command.Options.Add(json);

        command.SetAction(result =>
        {
            var opts = new ActivateCommandOptions(
                ConnectionString: result.GetValue(connection),
                CertificatePath: result.GetValue(certificate)!,
                TenantIds: result.GetValue(tenants) ?? [],
                AuthorizedTenantIds: result.GetValue(authorizedTenants) ?? [],
                ActorId: result.GetValue(actor)!,
                Capabilities: result.GetValue(capabilities) ?? [],
                ReasonForChange: result.GetValue(reason)!,
                SigningKey: result.GetValue(signingKey),
                OutputFile: result.GetValue(outputFile),
                EmitJson: result.GetValue(json));

            return GxPRecoveryCommandRunner.ExecuteActivateAsync(opts, Console.Out, Console.Error).GetAwaiter().GetResult();
        });
    }

    private static Option<T> CreateOption<T>(string name, string description, T? defaultValue = default)
    {
        var option = defaultValue is not null
            ? new Option<T>(name) { Description = description, DefaultValueFactory = _ => defaultValue }
            : new Option<T>(name) { Description = description };
        option.Validators.Add(ValidateNonOptionToken);
        return option;
    }

    private static Option<T> CreateRequiredOption<T>(string name, string description)
    {
        var option = new Option<T>(name) { Description = description, Required = true };
        option.Validators.Add(ValidateNonOptionToken);
        return option;
    }

    private static Option<string[]> CreateMultiOption(string name, string description)
    {
        var option = new Option<string[]>(name) { Description = description, AllowMultipleArgumentsPerToken = false };
        option.Validators.Add(ValidateNonOptionToken);
        return option;
    }

    private static Option<string[]> CreateRequiredMultiOption(string name, string description)
    {
        var option = new Option<string[]>(name) { Description = description, Required = true, AllowMultipleArgumentsPerToken = false };
        option.Validators.Add(ValidateNonOptionToken);
        return option;
    }

    private static void ValidateNonOptionToken(OptionResult result)
    {
        foreach (var token in result.Tokens.Select(t => t.Value))
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                result.AddError($"Option '{result.Option.Name}' requires a non-empty value.");
            }
            else if (token.StartsWith('-'))
            {
                result.AddError($"Unrecognized option '{token}'.");
            }
        }
    }
}

public sealed record CaptureCommandOptions(
    string? ConnectionString,
    string OutputDirectory,
    IReadOnlyList<string> TenantIds,
    IReadOnlyList<string> AuthorizedTenantIds,
    string ActorId,
    IReadOnlyList<string> Capabilities,
    string ReasonForChange,
    string? SigningKey,
    bool IncludeBlindedRecords,
    bool CanAccessBlindedScope,
    bool LogicalOnly,
    string? PgDumpExecutable,
    bool EmitJson);

public sealed record ReconcileCommandOptions(
    string ManifestPath,
    string? ArtifactDirectory,
    string CandidateConnectionString,
    string? PrimaryConnectionString,
    string OutputDirectory,
    IReadOnlyList<string> AuthorizedTenantIds,
    string ActorId,
    IReadOnlyList<string> Capabilities,
    string? SigningKey,
    bool CanAccessBlindedScope,
    bool SkipRestore,
    bool RequireAllChainsSealed,
    string? PgRestoreExecutable,
    bool EmitJson);

public sealed record ActivateCommandOptions(
    string? ConnectionString,
    string CertificatePath,
    IReadOnlyList<string> TenantIds,
    IReadOnlyList<string> AuthorizedTenantIds,
    string ActorId,
    IReadOnlyList<string> Capabilities,
    string ReasonForChange,
    string? SigningKey,
    string? OutputFile,
    bool EmitJson);
