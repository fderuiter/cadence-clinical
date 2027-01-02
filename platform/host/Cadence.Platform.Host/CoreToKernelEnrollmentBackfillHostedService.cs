using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Persistence;
using Cadence.Database.Tenancy;
using Cadence.Kernel;
using Cadence.Kernel.Execution;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Npgsql;

namespace Cadence.Platform.Host;

/// <summary>
/// Idempotent startup backfill that migrates any legacy <c>core.enrollments</c> records into canonical
/// <c>kernel.enrollments</c> before <c>Cadence.Platform.Host</c> serves traffic under local Kernel persistence
/// (<c>K-TRUTH-1</c>, <c>PLAT-UNIQUE-001</c>, ADR-PLATFORM-20270102-canonical-kernel-first-enrollment-authority).
/// Reads strictly from <c>core</c> under <see cref="ITenantScope"/> and delegates canonical writes to
/// <see cref="IKernelLegacyEnrollmentMigrator"/> strictly within <c>kernel</c> (zero cross-schema SQL joins).
/// </summary>
internal sealed class CoreToKernelEnrollmentBackfillHostedService(
    IServiceScopeFactory scopeFactory,
    IKernelLegacyEnrollmentMigrator migrator,
    ILogger<CoreToKernelEnrollmentBackfillHostedService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        int migrated = await BackfillAsync(cancellationToken).ConfigureAwait(false);
        if (migrated > 0)
        {
            logger.LogInformation(
                "Migrated {MigratedCount} legacy core.enrollments record(s) into canonical kernel.enrollments.",
                migrated);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    internal async Task<int> BackfillAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<TenantId> tenants;
        try
        {
            tenants = await migrator.ListTenantsAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.UndefinedFunction)
        {
            return 0;
        }

        int totalMigrated = 0;
        foreach (TenantId tenant in tenants)
        {
            cancellationToken.ThrowIfCancellationRequested();

            IReadOnlyList<LegacyEnrollmentMigrationRecord> legacyRecords =
                await ReadLegacyTenantEnrollmentsAsync(tenant, cancellationToken).ConfigureAwait(false);
            if (legacyRecords.Count == 0)
            {
                continue;
            }

            totalMigrated += await migrator
                .MigrateTenantEnrollmentsAsync(tenant, legacyRecords, cancellationToken)
                .ConfigureAwait(false);
        }

        return totalMigrated;
    }

    private async Task<IReadOnlyList<LegacyEnrollmentMigrationRecord>> ReadLegacyTenantEnrollmentsAsync(
        TenantId tenant,
        CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        CoreAuthorityDbContext? coreDb = scope.ServiceProvider.GetService<CoreAuthorityDbContext>();
        if (coreDb is null)
        {
            return [];
        }

        using IDisposable? tenantBinding = scope.ServiceProvider.GetService<ITenantScope>()?.Bind(tenant.Value);
        List<CoreEnrollmentRecord> rows;
        try
        {
            rows = await coreDb.Enrollments.AsNoTracking()
                .Where(e => e.TenantId == new Cadence.Core.GxP.Identity.ClinicalTenantId(tenant.Value))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            return [];
        }

        if (rows.Count == 0)
        {
            return [];
        }

        var mapped = new List<LegacyEnrollmentMigrationRecord>(rows.Count);
        foreach (CoreEnrollmentRecord row in rows)
        {
            if (!Enum.TryParse(row.Status, ignoreCase: true, out EnrollmentStatus status))
            {
                logger.LogWarning(
                    "Skipping legacy enrollment {EnrollmentId} for tenant {TenantId}: unrecognized status '{Status}'.",
                    row.EnrollmentId,
                    tenant.Value,
                    row.Status);
                continue;
            }

            mapped.Add(new LegacyEnrollmentMigrationRecord(
                row.EnrollmentId,
                row.TenantId.Value,
                row.StudyId.Value,
                row.SiteId.Value,
                row.ParticipantId.Value,
                row.SubjectCode,
                status,
                row.EnrollmentNumber,
                row.StatusSinceUtc,
                row.CreatedAt,
                row.CreatedBy,
                row.ReasonForChange));
        }

        return mapped;
    }
}
