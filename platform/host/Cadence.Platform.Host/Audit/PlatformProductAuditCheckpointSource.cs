using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Time;
using Cadence.Kernel;
using Cadence.Kernel.Evidence;

namespace Cadence.Platform.Host.Audit;

/// <summary>
/// Host-wired <see cref="IAuditCheckpointChainSource"/> that inspects every self-registered
/// <see cref="IGxPProductAuditVerifier"/> (<c>allocate</c>, <c>assure</c>, <c>atlas</c>, <c>beacon</c>,
/// <c>blueprint</c>, <c>core</c>, <c>folio</c>, <c>lens</c>, <c>vigil</c>) in deterministic ordinal order
/// with zero cross-schema SQL joins and strict <c>allocate</c> blinding redaction (<c>PLAT-FEAT-703</c> Req 5,
/// <c>PLAT-UNIQUE-002</c>).
/// </summary>
internal sealed class PlatformProductAuditCheckpointSource(
    IEnumerable<IGxPProductAuditVerifier> schemaVerifiers,
    IGxPClock clock) : IAuditCheckpointChainSource
{
    private readonly IGxPProductAuditVerifier[] _schemaVerifiers =
        (schemaVerifiers ?? throw new ArgumentNullException(nameof(schemaVerifiers)))
            .OrderBy(static v => v.SchemaName, StringComparer.Ordinal)
            .ToArray();

    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));

    public async Task<IReadOnlyList<AuditCheckpointChainSnapshot>> InspectTenantChainsAsync(
        TenantId tenant,
        CancellationToken cancellationToken = default)
    {
        if (tenant.IsEmpty || _schemaVerifiers.Length == 0)
        {
            return [];
        }

        var clinicalTenant = new ClinicalTenantId(tenant.Value);
        var snapshots = new List<AuditCheckpointChainSnapshot>(_schemaVerifiers.Length);

        foreach (IGxPProductAuditVerifier verifier in _schemaVerifiers)
        {
            GxPSchemaAuditVerificationResult result = await verifier
                .VerifySchemaAsync(clinicalTenant, entityName: null, cancellationToken)
                .ConfigureAwait(false);

            bool isIntact = result.Verified
                && !string.Equals(result.Status, GxPAuditVerificationStatus.Tampered, StringComparison.Ordinal);

            string? problem = isIntact
                ? null
                : SanitizeProblem(verifier.SchemaName, result.FailureReason);

            string chainId = $"{verifier.SchemaName.Trim().ToLowerInvariant()}.audit.{tenant.Value:D}";
            snapshots.Add(new AuditCheckpointChainSnapshot(
                chainId,
                verifier.SchemaName,
                result.VerifiedCount,
                result.SchemaMerkleRootSha256,
                _clock.UtcNow,
                isIntact,
                problem));
        }

        return snapshots;
    }

    private static string SanitizeProblem(string schemaName, string? failureReason) =>
        string.Equals(schemaName, "allocate", StringComparison.OrdinalIgnoreCase)
            ? "Blinded allocate audit chain integrity verification failed."
            : failureReason ?? $"Audit chain verification failed in schema '{schemaName}'.";
}
