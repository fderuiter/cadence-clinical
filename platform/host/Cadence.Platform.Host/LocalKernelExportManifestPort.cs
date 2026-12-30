using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Database.Tenancy;
using Cadence.Kernel;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;

namespace Cadence.Platform.Host;

/// <summary>
/// In-process <see cref="IGxPKernelExportManifestPort"/> backed by co-located Clinical Kernel
/// <see cref="IKernelExportReader"/>. Computes deterministic, blinded per-enrollment casebook SHA-256
/// digests at a pinned bitemporal cut without exposing unblinded treatment arm values.
/// </summary>
internal sealed class LocalKernelExportManifestPort(
    IKernelExportReader exportReader,
    ICurrentTenantAccessor tenantAccessor,
    IClock clock) : IGxPKernelExportManifestPort
{
    public async Task<IReadOnlyList<string>> GetStudyCasebookDigestsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        DateTimeOffset? cutAtUtc = null,
        CancellationToken cancellationToken = default)
    {
        if (tenantKey.IsEmpty || studyKey.IsEmpty)
        {
            return [];
        }

        Guid? currentTenant = await tenantAccessor.GetCurrentTenantIdAsync(cancellationToken).ConfigureAwait(false);
        if (currentTenant is not { } tenantGuid || tenantGuid == Guid.Empty || tenantGuid != tenantKey.Value)
        {
            return [];
        }

        try
        {
            TenantId tenant = new(tenantGuid);
            StudyId studyId = StudyId.FromGuid(studyKey.Value);
            DateTimeOffset effectiveCut = (cutAtUtc ?? clock.UtcNow).ToUniversalTime();

            StudyExportSnapshot? snapshot = await exportReader
                .ReadStudySnapshotAsync(tenant, studyId, effectiveCut, effectiveCut, cancellationToken)
                .ConfigureAwait(false);
            if (snapshot is null || snapshot.Enrollments.Count == 0)
            {
                return [];
            }

            var observationsByEnrollment = snapshot.Observations
                .GroupBy(static o => o.EnrollmentId)
                .ToDictionary(static g => g.Key, static g => g.ToList());

            var digests = new List<string>(snapshot.Enrollments.Count);
            foreach (ExportEnrollmentSnapshot enrollment in snapshot.Enrollments
                         .OrderBy(static e => e.SiteCode, StringComparer.Ordinal)
                         .ThenBy(static e => e.SubjectCode, StringComparer.Ordinal)
                         .ThenBy(static e => e.EnrollmentId.Value))
            {
                var sb = new StringBuilder();
                sb.Append(snapshot.StudyId.Value.ToString("D", CultureInfo.InvariantCulture));
                sb.Append('|').Append(enrollment.EnrollmentId.Value.ToString("D", CultureInfo.InvariantCulture));
                sb.Append('|').Append(enrollment.SiteCode);
                sb.Append('|').Append(enrollment.SubjectCode);
                sb.Append('|').Append(enrollment.StatusAtCut);
                sb.Append('|').Append(effectiveCut.ToString("O", CultureInfo.InvariantCulture));

                if (observationsByEnrollment.TryGetValue(enrollment.EnrollmentId, out List<ExportObservationSnapshot>? obsList))
                {
                    foreach (ExportObservationSnapshot obs in obsList
                                 .OrderBy(static o => o.CollectionInstanceId?.Value ?? Guid.Empty)
                                 .ThenBy(static o => o.ObservationId.Value))
                    {
                        // Preserve blinding invariant: never hash raw unblinded treatment arm values.
                        string safeValue = obs.IsBlindedTreatment
                            ? "[BLINDED]"
                            : JsonSerializer.Serialize(obs.CurrentRevision.Value);
                        sb.Append('\n')
                            .Append(obs.ObservationId.Value.ToString("D", CultureInfo.InvariantCulture))
                            .Append('|').Append(obs.CurrentRevision.Number)
                            .Append('|').Append(obs.ItemId)
                            .Append('|').Append(safeValue);
                    }
                }

                string sha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
                digests.Add($"{NodeRef.For(enrollment.EnrollmentId)}:{sha256}");
            }

            return digests;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return [];
        }
    }
}
