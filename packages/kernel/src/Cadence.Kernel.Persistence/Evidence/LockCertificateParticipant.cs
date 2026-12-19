using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Events;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Persistence.Commands;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Kernel.Persistence.Evidence;

/// <summary>
/// Stages new or revoked <see cref="LockCertificateEntityRecord"/> rows inside <see cref="KernelCommandTransaction"/>
/// when <see cref="LockApplied"/> or <see cref="LockReleased"/> events are raised.
/// </summary>
internal sealed class LockCertificateParticipant : IKernelTransactionCommitParticipant
{
    public int Order => 20;

    public async Task OnAuditAppendedAsync(KernelTransactionAuditContext context, CancellationToken cancellationToken)
    {
        if (!string.Equals(context.Outcome, "Committed", StringComparison.Ordinal))
        {
            return;
        }

        var db = context.Db;
        var execution = context.Execution;
        var command = execution.Command;

        foreach (var (domainEvent, _) in context.Events)
        {
            switch (domainEvent)
            {
                case LockApplied { Certificate: { } cert } applied:
                    {
                        var serialized = DatabaseLockCertificateJson.Serialize(cert) ?? "{}";
                        db.LockCertificates.Add(new LockCertificateEntityRecord
                        {
                            Id = Guid.CreateVersion7(execution.RecordedAt),
                            CertificateId = cert.CertificateId,
                            TenantId = command.TenantId,
                            StudyId = applied.StudyId,
                            StudyCode = cert.StudyCode,
                            LockId = applied.LockId,
                            Milestone = cert.Milestone.ToString(),
                            AttestationId = applied.AttestationId,
                            SignedBy = cert.SignedBy,
                            IssuedAt = cert.IssuedAt,
                            KeyId = cert.KeyId,
                            Algorithm = cert.Algorithm,
                            PayloadSha256 = cert.PayloadSha256,
                            FingerprintSha256 = cert.FingerprintSha256,
                            SignatureBase64 = cert.SignatureBase64,
                            CertificateJson = serialized,
                            Revoked = false,
                            RevokedAt = null,
                            RevokedBy = null,
                        });
                        break;
                    }

                case LockReleased { RevokedCertificateId: { Length: > 0 } certId }:
                    {
                        var existing = await db.LockCertificates
                            .SingleOrDefaultAsync(
                                c => c.TenantId == command.TenantId && c.CertificateId == certId,
                                cancellationToken)
                            .ConfigureAwait(false);
                        if (existing is not null && !existing.Revoked)
                        {
                            existing.Revoked = true;
                            existing.RevokedAt = execution.RecordedAt;
                            existing.RevokedBy = execution.Actor.Id;
                            if (DatabaseLockCertificateJson.Deserialize(existing.CertificateJson) is { } parsed)
                            {
                                existing.CertificateJson = DatabaseLockCertificateJson.Serialize(parsed with
                                {
                                    Revoked = true,
                                    RevokedAt = execution.RecordedAt,
                                    RevokedBy = execution.Actor.Id,
                                }) ?? existing.CertificateJson;
                            }
                        }

                        break;
                    }
            }
        }
    }
}
