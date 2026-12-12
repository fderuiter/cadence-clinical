using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Ctms.Domain;
using Cadence.Apps.Ctms.Infrastructure.Kernel;
using Cadence.Database;
using Cadence.Kernel;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

using Npgsql;

namespace Cadence.Apps.Ctms.Application.Services;

public sealed partial class DoaMutationService
{
    private const int MaxAuditDetailsLength = 1000;
    private const int MaxErrorCodeClassificationLength = 64;

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> InMemorySignOffLocks = new(StringComparer.Ordinal);

    private async Task<IAsyncDisposable> AcquireEndorsementSignOffLockAsync(
        TenantId tenantId,
        string endorsementId,
        CancellationToken ct)
    {
        string lockKey = $"ctms-doa-signoff-lock:{tenantId.Value:D}:{endorsementId}";
        if (db.Database.IsNpgsql())
        {
            string? connectionString = db.Database.GetConnectionString();
            if (!string.IsNullOrWhiteSpace(connectionString))
            {
                var conn = new NpgsqlConnection(connectionString);
                try
                {
                    await conn.OpenAsync(ct);
                    await using var lockCmd = conn.CreateCommand();
                    lockCmd.CommandText = "SELECT pg_advisory_lock(hashtextextended(@lockKey, 0));";
                    lockCmd.Parameters.AddWithValue("lockKey", lockKey);
                    await lockCmd.ExecuteNonQueryAsync(ct);
                    return new PostgresAdvisoryLockLease(conn, lockKey);
                }
                catch
                {
                    await conn.DisposeAsync();
                    throw;
                }
            }
        }

        var semaphore = InMemorySignOffLocks.GetOrAdd(lockKey, static _ => new SemaphoreSlim(1, 1));
        await semaphore.WaitAsync(ct);
        return new SemaphoreLockLease(semaphore);
    }

    private async Task ReconcileAndCompensateSignOffFailureAsync(
        TenantId tenantId,
        string? tenantCode,
        Guid kernelGrantId,
        string studyId,
        string siteId,
        string endorsementId,
        long baselineAttempt,
        DateTimeOffset effectiveAt,
        DateTimeOffset recordedAt,
        string actorSubject,
        string actorRole,
        IReadOnlyList<string> actorRoles)
    {
        if (kernelGrantId == Guid.Empty)
        {
            return;
        }

        CtmsDoaTaskEndorsement? persisted;
        try
        {
            // Clear dirty uncommitted mutations before querying committed database state so we reconcile
            // against PostgreSQL rather than stale tracked values.
            db.ChangeTracker.Clear();
            persisted = await db.CtmsDoaTaskEndorsements
                .AsNoTracking()
                .FirstOrDefaultAsync(d => d.Id == endorsementId && !d.IsDeleted, CancellationToken.None);
        }
        catch (Exception reconcileEx)
        {
            // Commit outcome is uncertain (DB unreachable); do NOT revoke or advance SignOffAttempt so a
            // committed endorsement is never left pointing at a revoked grant and an uncommitted attempt
            // can still replay the active grant on retry.
            LogSignOffReconciliationFailed(_logger, reconcileEx, kernelGrantId, endorsementId, studyId, siteId);
            return;
        }

        if (persisted is null)
        {
            // Reconciliation query succeeded and confirmed the endorsement was hard- or soft-deleted
            // between grant issuance and persistence; compensate so no unadopted active grant remains.
            await TryCompensateKernelGrantAsync(
                tenantId,
                tenantCode,
                kernelGrantId,
                studyId,
                siteId,
                endorsementId,
                effectiveAt,
                recordedAt,
                actorSubject,
                actorRole,
                actorRoles);
            return;
        }

        if (persisted.SignedOff && persisted.KernelGrantId == kernelGrantId)
        {
            // Either our own commit succeeded before we observed an error, or a concurrent same-version
            // sign-off won and adopted this exact grant. Never revoke an adopted grant.
            LogSignOffGrantAlreadyAdopted(_logger, kernelGrantId, endorsementId, studyId, siteId);
            return;
        }

        if (!persisted.SignedOff && persisted.SignOffAttempt != baselineAttempt)
        {
            // Another request already compensated and fenced this sign-off attempt.
            return;
        }

        bool compensationConfirmed = await TryCompensateKernelGrantAsync(
            tenantId,
            tenantCode,
            kernelGrantId,
            studyId,
            siteId,
            endorsementId,
            effectiveAt,
            recordedAt,
            actorSubject,
            actorRole,
            actorRoles);

        if (compensationConfirmed && !persisted.SignedOff)
        {
            await TryAdvanceSignOffAttemptAsync(endorsementId, baselineAttempt, kernelGrantId, studyId, siteId);
        }
    }

    private async Task<bool> TryCompensateKernelGrantAsync(
        TenantId tenantId,
        string? tenantCode,
        Guid kernelGrantId,
        string studyId,
        string siteId,
        string endorsementId,
        DateTimeOffset effectiveAt,
        DateTimeOffset recordedAt,
        string actorSubject,
        string actorRole,
        IReadOnlyList<string> actorRoles)
    {
        try
        {
            await _kernelTrust.RevokeSiteGrantAsync(
                tenantId,
                tenantCode,
                kernelGrantId,
                studyId,
                siteId,
                effectiveAt,
                actorSubject,
                actorRoles,
                $"Compensating revoke after CTMS DoA sign-off persistence failure for endorsement {endorsementId}.",
                $"ctms-doa-signoff-compensate:{endorsementId}:{kernelGrantId:D}",
                CancellationToken.None);
            return true;
        }
        catch (Exception ex)
        {
            // Best-effort compensation: log and audit the orphaned grant for inspection and manual remediation
            // while preserving the primary persistence error.
            LogCompensatingRevokeFailed(_logger, ex, kernelGrantId, endorsementId, studyId, siteId);
            await TryAuditCompensatingRevokeFailureAsync(
                kernelGrantId,
                studyId,
                siteId,
                endorsementId,
                recordedAt,
                actorSubject,
                actorRole,
                ex);
            return false;
        }
    }

    private async Task<bool> CanRecoverFromRevokedIdempotencyConflictAsync(
        CtmsKernelTrustException ex,
        TenantId tenantId,
        string? tenantCode,
        CtmsDoaTaskEndorsement endorsement,
        DateTimeOffset validFrom,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (ex.StatusCode != System.Net.HttpStatusCode.Conflict
            || !string.Equals(ex.ErrorCode, "K.Command.IdempotencyConflict", StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            var siteGrants = await _kernelTrust.ListSiteGrantsAsync(
                tenantId,
                tenantCode,
                endorsement.StudyId.Raw,
                endorsement.SiteId.Raw,
                validAt: null,
                knownAt: null,
                includeInactive: true,
                ct);

            var staffGrants = siteGrants
                .Where(g => string.Equals(g.GranteeId, endorsement.StaffUserId, StringComparison.OrdinalIgnoreCase))
                .ToList();

            bool hasActiveGrant = staffGrants.Any(g => !g.Revoked && (g.InEffect || g.ValidFrom > now || validFrom > now && !g.Revoked));
            bool hasRevokedGrant = staffGrants.Any(g => g.Revoked);
            return !hasActiveGrant && hasRevokedGrant;
        }
        catch
        {
            return false;
        }
    }

    private async Task AdvanceSignOffAttemptForRecoveryAsync(
        CtmsDoaTaskEndorsement endorsement,
        long baselineAttempt,
        CancellationToken ct)
    {
        if (db.Database.IsRelational())
        {
            int updated = await db.CtmsDoaTaskEndorsements
                .Where(d => d.Id == endorsement.Id
                    && !d.IsDeleted
                    && !d.SignedOff
                    && d.SignOffAttempt == baselineAttempt)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(d => d.SignOffAttempt, baselineAttempt + 1),
                    ct);
            if (updated != 1)
            {
                throw new DbUpdateConcurrencyException(
                    $"Delegation '{endorsement.Id}' changed concurrently while advancing sign-off attempt {baselineAttempt}.");
            }
        }
        else
        {
            endorsement.SignOffAttempt = baselineAttempt + 1;
            await db.PersistAuditedChangesAsync(_ => Task.FromResult(0), ct);
        }

        endorsement.SignOffAttempt = baselineAttempt + 1;
        var attemptEntry = db.Entry(endorsement).Property(x => x.SignOffAttempt);
        attemptEntry.OriginalValue = baselineAttempt + 1;
        attemptEntry.IsModified = false;
    }

    private async Task TryAdvanceSignOffAttemptAsync(
        string endorsementId,
        long baselineAttempt,
        Guid kernelGrantId,
        string studyId,
        string siteId)
    {
        try
        {
            if (db.Database.IsRelational())
            {
                await db.CtmsDoaTaskEndorsements
                    .Where(d => d.Id == endorsementId
                        && !d.IsDeleted
                        && !d.SignedOff
                        && d.SignOffAttempt == baselineAttempt)
                    .ExecuteUpdateAsync(
                        setters => setters.SetProperty(d => d.SignOffAttempt, baselineAttempt + 1),
                        CancellationToken.None);
            }
            else
            {
                db.ChangeTracker.Clear();
                var fresh = await db.CtmsDoaTaskEndorsements
                    .FirstOrDefaultAsync(d => d.Id == endorsementId && !d.IsDeleted, CancellationToken.None);
                if (fresh is not null && !fresh.SignedOff && fresh.SignOffAttempt == baselineAttempt)
                {
                    fresh.SignOffAttempt = baselineAttempt + 1;
                    await db.PersistAuditedChangesAsync(_ => Task.FromResult(0), CancellationToken.None);
                }
            }
        }
        catch (Exception advanceEx)
        {
            LogSignOffAttemptAdvanceFailed(_logger, advanceEx, kernelGrantId, endorsementId, baselineAttempt, studyId, siteId);
        }
    }

    private async Task TryAuditCompensatingRevokeFailureAsync(
        Guid kernelGrantId,
        string studyId,
        string siteId,
        string endorsementId,
        DateTimeOffset recordedAt,
        string actorSubject,
        string actorRole,
        Exception compensationError)
    {
        try
        {
            // Discard uncommitted failed sign-off mutations so only the compensation-failure audit row is persisted.
            db.ChangeTracker.Clear();
            string classification = FormatBoundedErrorClassification(compensationError);
            string details = BuildBoundedCompensationAuditDetails(
                kernelGrantId,
                endorsementId,
                studyId,
                siteId,
                classification);
            db.CtmsAuditLogs.Add(new CtmsAuditLog
            {
                Timestamp = recordedAt,
                UserId = actorSubject,
                UserRole = actorRole,
                Action = "DOA_SIGN_OFF_COMPENSATION_FAILED",
                Details = details,
                StudyId = studyId,
                SiteId = siteId,
                ReasonForChange = $"Compensating revoke failed for endorsement {endorsementId} (grant {kernelGrantId:D}); manual revocation required.",
                CreatedAt = recordedAt.UtcDateTime,
                CreatedBy = actorSubject,
                VersionIndex = 1,
            });
            await db.PersistAuditedChangesAsync(_ => Task.FromResult(0), CancellationToken.None);
        }
        catch (Exception auditEx)
        {
            LogCompensatingRevokeAuditFailed(_logger, auditEx, kernelGrantId, endorsementId, studyId, siteId);
        }
    }

    private static string FormatBoundedErrorClassification(Exception error)
    {
        string typeName = error.GetType().Name;
        if (error is CtmsKernelTrustException trustEx)
        {
            string statusPart = $"HTTP {(int)trustEx.StatusCode} ({trustEx.StatusCode})";
            if (!string.IsNullOrWhiteSpace(trustEx.ErrorCode))
            {
                string safeCode = trustEx.ErrorCode.Trim().Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", string.Empty, StringComparison.Ordinal);
                if (safeCode.Length > MaxErrorCodeClassificationLength)
                {
                    safeCode = safeCode[..MaxErrorCodeClassificationLength];
                }

                return $"{typeName} [{statusPart}, code={safeCode}]";
            }

            return $"{typeName} [{statusPart}]";
        }

        if (error is HttpRequestException httpEx && httpEx.StatusCode.HasValue)
        {
            return $"{typeName} [HTTP {(int)httpEx.StatusCode.Value} ({httpEx.StatusCode.Value})]";
        }

        return typeName;
    }

    private static string BuildBoundedCompensationAuditDetails(
        Guid kernelGrantId,
        string endorsementId,
        string studyId,
        string siteId,
        string errorClassification)
    {
        string core = $"Compensating Kernel grant revocation failed for endorsement {endorsementId} (orphaned kernel grant {kernelGrantId:D}). Manual revocation is required. Error: {errorClassification}.";
        string full = $"{core} Scope: study {studyId}, site {siteId}.";
        return full.Length <= MaxAuditDetailsLength ? full : full[..MaxAuditDetailsLength];
    }

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "Could not reconcile CTMS DoA sign-off persistence outcome; skipping compensating Kernel revoke to avoid revoking a potentially committed grant. KernelGrantId={KernelGrantId} EndorsementId={EndorsementId} StudyId={StudyId} SiteId={SiteId}.")]
    private static partial void LogSignOffReconciliationFailed(
        ILogger logger,
        Exception ex,
        Guid kernelGrantId,
        string endorsementId,
        string studyId,
        string siteId);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "CTMS DoA sign-off persistence threw an error, but reconciliation confirmed the endorsement is already signed off with KernelGrantId={KernelGrantId}; keeping grant active. EndorsementId={EndorsementId} StudyId={StudyId} SiteId={SiteId}.")]
    private static partial void LogSignOffGrantAlreadyAdopted(
        ILogger logger,
        Guid kernelGrantId,
        string endorsementId,
        string studyId,
        string siteId);

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "Compensating Kernel grant revocation failed after CTMS DoA sign-off persistence failure. Orphaned KernelGrantId={KernelGrantId} EndorsementId={EndorsementId} StudyId={StudyId} SiteId={SiteId}. Manual revocation is required.")]
    private static partial void LogCompensatingRevokeFailed(
        ILogger logger,
        Exception ex,
        Guid kernelGrantId,
        string endorsementId,
        string studyId,
        string siteId);

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "Failed to advance SignOffAttempt from {BaselineAttempt} after confirmed compensating revoke of KernelGrantId={KernelGrantId} for EndorsementId={EndorsementId} StudyId={StudyId} SiteId={SiteId}.")]
    private static partial void LogSignOffAttemptAdvanceFailed(
        ILogger logger,
        Exception ex,
        Guid kernelGrantId,
        string endorsementId,
        long baselineAttempt,
        string studyId,
        string siteId);

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "Failed to persist DOA_SIGN_OFF_COMPENSATION_FAILED audit row for orphaned KernelGrantId={KernelGrantId} EndorsementId={EndorsementId} StudyId={StudyId} SiteId={SiteId}.")]
    private static partial void LogCompensatingRevokeAuditFailed(
        ILogger logger,
        Exception ex,
        Guid kernelGrantId,
        string endorsementId,
        string studyId,
        string siteId);

    private sealed class PostgresAdvisoryLockLease(NpgsqlConnection connection, string lockKey) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try
            {
                if (connection.State == ConnectionState.Open)
                {
                    await using var unlockCmd = connection.CreateCommand();
                    unlockCmd.CommandText = "SELECT pg_advisory_unlock(hashtextextended(@lockKey, 0));";
                    unlockCmd.Parameters.AddWithValue("lockKey", lockKey);
                    await unlockCmd.ExecuteNonQueryAsync(CancellationToken.None);
                }
            }
            catch
            {
                // Connection disposal below guarantees PostgreSQL releases the session advisory lock.
            }
            finally
            {
                await connection.DisposeAsync();
            }
        }
    }

    private sealed class SemaphoreLockLease(SemaphoreSlim semaphore) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            semaphore.Release();
            return ValueTask.CompletedTask;
        }
    }
}
