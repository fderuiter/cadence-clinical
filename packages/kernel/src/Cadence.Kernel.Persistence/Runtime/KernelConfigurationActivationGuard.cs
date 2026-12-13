using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.Runtime;
using Cadence.Kernel.Time;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Cadence.Kernel.Persistence.Runtime;

/// <summary>
/// Default <see cref="ISecretBindingReachabilityChecker"/> verifying secret references against host configuration
/// without exposing or logging raw secret material (<c>CORE-FEAT-751</c>).
/// </summary>
public sealed class ConfigurationSecretBindingReachabilityChecker(
    IConfiguration? configuration = null) : ISecretBindingReachabilityChecker
{
    /// <inheritdoc />
    public Task<SecretBindingCheckResult> CheckAsync(
        SecretBindingReference binding,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(binding);

        if (string.IsNullOrWhiteSpace(binding.Key) || string.IsNullOrWhiteSpace(binding.ReferenceUri))
        {
            return Task.FromResult(new SecretBindingCheckResult(
                binding.Key ?? string.Empty,
                IsReachable: false,
                Reason: "Secret binding key or reference URI is missing."));
        }

        string lookupKey = binding.Key;
        if (binding.ReferenceUri.StartsWith("env://", StringComparison.OrdinalIgnoreCase))
        {
            lookupKey = binding.ReferenceUri["env://".Length..];
        }
        else if (binding.ReferenceUri.StartsWith("config://", StringComparison.OrdinalIgnoreCase))
        {
            lookupKey = binding.ReferenceUri["config://".Length..];
        }

        string? resolved = configuration?[lookupKey]
            ?? configuration?[binding.Key]
            ?? Environment.GetEnvironmentVariable(lookupKey);
        if (string.IsNullOrWhiteSpace(resolved))
        {
            return Task.FromResult(new SecretBindingCheckResult(
                binding.Key,
                IsReachable: false,
                Reason: $"Secret binding '{binding.Key}' could not be resolved from provider '{binding.Provider}'."));
        }

        return Task.FromResult(new SecretBindingCheckResult(
            binding.Key,
            IsReachable: true,
            Reason: $"Secret binding '{binding.Key}' is reachable."));
    }
}

/// <summary>
/// PostgreSQL-backed <see cref="IConfigurationActivationGuard"/> validating schema compatibility and secret-reference
/// reachability before atomically activating a candidate configuration revision (<c>CORE-FEAT-751</c>).
/// Invalid or unresolved bindings fail closed, retain the last approved revision, and append an immutable audit row.
/// </summary>
internal sealed partial class KernelConfigurationActivationGuard(
    KernelTenantDbContextFactory contextFactory,
    ISecretBindingReachabilityChecker secretChecker,
    IClock clock) : IConfigurationActivationGuard
{
    private static readonly HashSet<string> SupportedSchemaVersions = new(StringComparer.OrdinalIgnoreCase)
    {
        "1.0",
        "1.1",
        "2.0",
    };

    public async Task<ConfigurationActivationResult> ActivateAsync(
        TenantId tenantId,
        ConfigurationRevisionCandidate candidate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        if (tenantId.IsEmpty)
        {
            throw new ArgumentException("TenantId is required.", nameof(tenantId));
        }

        string env = string.IsNullOrWhiteSpace(candidate.EnvironmentName)
            ? "unspecified"
            : candidate.EnvironmentName.Trim();
        string revisionId = candidate.RevisionId?.Trim() ?? string.Empty;
        string actorId = string.IsNullOrWhiteSpace(candidate.SubmittedBy) ? "unknown" : candidate.SubmittedBy.Trim();

        (ConfigurationActivationStatus status, string reason, List<string> failedBindings) =
            await ValidateCandidateAsync(candidate, cancellationToken).ConfigureAwait(false);

        await using KernelDbContext db = contextFactory.Create(tenantId);
        await using Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction =
            await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        string lockKey = $"kernel.config_activation:{tenantId.Value:D}:{env}";
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0))",
            cancellationToken).ConfigureAwait(false);

        var priorActive = await db.ConfigurationRevisions.AsNoTracking()
            .Where(r => r.TenantId == tenantId
                && r.EnvironmentName == env
                && r.Status == nameof(ConfigurationActivationStatus.Activated))
            .OrderByDescending(r => r.Sequence)
            .Select(r => new { r.RecordId, r.RevisionId })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        string? priorActiveRevisionId = priorActive?.RevisionId;

        var auditRecordId = Guid.NewGuid();
        var recordedAtUtc = clock.UtcNow;
        var entity = new ConfigurationRevisionEntityRecord
        {
            RecordId = auditRecordId,
            TenantId = tenantId,
            RevisionId = string.IsNullOrWhiteSpace(revisionId) ? "invalid-revision" : revisionId,
            EnvironmentName = env,
            SchemaVersion = candidate.SchemaVersion?.Trim() ?? string.Empty,
            ContentSha256 = candidate.ContentSha256?.Trim() ?? string.Empty,
            Status = status.ToString(),
            PreviousRecordId = priorActive?.RecordId,
            PreviousRevisionId = priorActiveRevisionId,
            ActorId = actorId,
            Reason = reason,
            RecordedAtUtc = recordedAtUtc,
        };

        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO kernel.configuration_revisions (
                record_id, tenant_id, revision_id, environment_name, schema_version,
                content_sha256, status, previous_record_id, previous_revision_id, actor_id, reason, recorded_at_utc)
            VALUES (
                {entity.RecordId}, {entity.TenantId.Value}, {entity.RevisionId}, {entity.EnvironmentName}, {entity.SchemaVersion},
                {entity.ContentSha256}, {entity.Status}, {entity.PreviousRecordId}, {entity.PreviousRevisionId}, {entity.ActorId}, {entity.Reason}, {entity.RecordedAtUtc})
            """,
            cancellationToken).ConfigureAwait(false);

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        bool succeeded = status == ConfigurationActivationStatus.Activated;
        string? effectiveRevisionId = succeeded ? entity.RevisionId : priorActiveRevisionId;

        return new ConfigurationActivationResult(
            Succeeded: succeeded,
            Status: status,
            ActiveRevisionId: effectiveRevisionId,
            CandidateRevisionId: entity.RevisionId,
            Reason: reason,
            FailedBindings: failedBindings,
            AuditRecordId: auditRecordId);
    }

    public async Task<ConfigurationRevisionRecord?> GetActiveRevisionAsync(
        TenantId tenantId,
        string environmentName,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(environmentName);
        await using KernelDbContext db = contextFactory.Create(tenantId);
        var entity = await db.ConfigurationRevisions.AsNoTracking()
            .Where(r => r.TenantId == tenantId
                && r.EnvironmentName == environmentName.Trim()
                && r.Status == nameof(ConfigurationActivationStatus.Activated))
            .OrderByDescending(r => r.Sequence)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        return entity is null ? null : Map(entity);
    }

    public async Task<IReadOnlyList<ConfigurationRevisionRecord>> ListHistoryAsync(
        TenantId tenantId,
        string environmentName,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(environmentName);
        await using KernelDbContext db = contextFactory.Create(tenantId);
        var rows = await db.ConfigurationRevisions.AsNoTracking()
            .Where(r => r.TenantId == tenantId && r.EnvironmentName == environmentName.Trim())
            .OrderByDescending(r => r.Sequence)
            .Take(200)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows.Select(Map).ToList();
    }

    private async Task<(ConfigurationActivationStatus Status, string Reason, List<string> FailedBindings)> ValidateCandidateAsync(
        ConfigurationRevisionCandidate candidate,
        CancellationToken cancellationToken)
    {
        List<string> failedBindings = [];

        if (string.IsNullOrWhiteSpace(candidate.RevisionId)
            || string.IsNullOrWhiteSpace(candidate.EnvironmentName)
            || !Sha256HexRegex().IsMatch(candidate.ContentSha256 ?? string.Empty))
        {
            return (
                ConfigurationActivationStatus.RejectedInvalidCandidate,
                "Candidate configuration requires a non-empty revision ID, environment name, and valid SHA-256 content digest.",
                failedBindings);
        }

        if (string.IsNullOrWhiteSpace(candidate.SchemaVersion)
            || !SupportedSchemaVersions.Contains(candidate.SchemaVersion.Trim()))
        {
            return (
                ConfigurationActivationStatus.RejectedCompatibility,
                $"Configuration schema version '{candidate.SchemaVersion}' is incompatible with this runtime.",
                failedBindings);
        }

        foreach (SecretBindingReference binding in candidate.SecretBindings)
        {
            SecretBindingCheckResult check = await secretChecker.CheckAsync(binding, cancellationToken).ConfigureAwait(false);
            if (!check.IsReachable && binding.Required)
            {
                failedBindings.Add(binding.Key);
            }
        }

        if (failedBindings.Count > 0)
        {
            return (
                ConfigurationActivationStatus.RejectedUnresolvedSecret,
                $"Rejected configuration activation: {failedBindings.Count} required secret binding(s) unresolved ({string.Join(", ", failedBindings)}).",
                failedBindings);
        }

        string reason = string.IsNullOrWhiteSpace(candidate.ChangeReason)
            ? "Approved configuration revision passed schema compatibility and secret reachability checks."
            : candidate.ChangeReason.Trim();
        return (ConfigurationActivationStatus.Activated, reason, failedBindings);
    }

    private static ConfigurationRevisionRecord Map(ConfigurationRevisionEntityRecord e) =>
        new(
            e.RecordId,
            e.TenantId,
            e.RevisionId,
            e.EnvironmentName,
            e.SchemaVersion,
            e.ContentSha256,
            Enum.TryParse<ConfigurationActivationStatus>(e.Status, out var status)
                ? status
                : ConfigurationActivationStatus.RejectedInvalidCandidate,
            e.PreviousRevisionId,
            e.ActorId,
            e.Reason,
            e.RecordedAtUtc);

    [GeneratedRegex(@"^(?:sha256:)?[0-9a-fA-F]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex Sha256HexRegex();
}
