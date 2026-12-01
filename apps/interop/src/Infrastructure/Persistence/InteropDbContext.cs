using System;

using Cadence.Apps.Interop.Domain;
using Cadence.Core.Domain;
using Cadence.Core.Domain.Audit;
using Cadence.Database.Configurations;
using Cadence.Database.Signatures;
using Cadence.Database.Tenancy;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Apps.Interop.Infrastructure.Persistence;

/// <summary>
/// EF Core 10 DbContext for Interop microservice persistence gateway.
/// </summary>
public sealed class InteropDbContext(DbContextOptions<InteropDbContext> options) : DbContext(options), ITenantScopedDbContext
{
    public Guid? ActiveInMemoryTenantFilter => StandaloneTenantModelExtensions.ResolveInMemoryTenantFilter(this);

    public string? ActiveInMemoryTenantStringFilter => StandaloneTenantModelExtensions.ResolveInMemoryTenantStringFilter(this);
    public DbSet<EproSubmission> EproSubmissions => Set<EproSubmission>();
    public DbSet<InteropAuditLog> InteropAuditLogs => Set<InteropAuditLog>();
    public DbSet<Instrument> Instruments => Set<Instrument>();
    public DbSet<SubjectAssignment> SubjectAssignments => Set<SubjectAssignment>();
    public DbSet<SubjectNotification> SubjectNotifications => Set<SubjectNotification>();
    public DbSet<EproSubmissionDefeated> EproSubmissionDefeateds => Set<EproSubmissionDefeated>();
    public DbSet<ClinicalQuery> ClinicalQueries => Set<ClinicalQuery>();
    public DbSet<EproSubmissionQuarantine> EproSubmissionQuarantines => Set<EproSubmissionQuarantine>();
    public DbSet<EhrEndpointRecord> EhrEndpointRecords => Set<EhrEndpointRecord>();
    public DbSet<EhrReconciliationCandidateRecord> EhrReconciliationCandidateRecords => Set<EhrReconciliationCandidateRecord>();
    public DbSet<DeviceRegistrationRecord> DeviceRegistrationRecords => Set<DeviceRegistrationRecord>();
    public DbSet<SensorTelemetryStreamRecord> SensorTelemetryStreamRecords => Set<SensorTelemetryStreamRecord>();
    public DbSet<SensorDailySummaryRecord> SensorDailySummaryRecords => Set<SensorDailySummaryRecord>();
    public DbSet<SensorSafetyAlertRecord> SensorSafetyAlertRecords => Set<SensorSafetyAlertRecord>();
    public DbSet<AuditLogEntry> AuditLogEntries => Set<AuditLogEntry>();
    public DbSet<StatisticalProgram> StatisticalPrograms => Set<StatisticalProgram>();
    public DbSet<DatabaseLockAuthToken> DatabaseLockAuthTokens => Set<DatabaseLockAuthToken>();
    public DbSet<ReplicatedStudyLock> ReplicatedStudyLocks => Set<ReplicatedStudyLock>();
    public DbSet<ExecutionRunRecord> ExecutionRunRecords => Set<ExecutionRunRecord>();
    public DbSet<BiostatExportAuditLog> BiostatExportAuditLogs => Set<BiostatExportAuditLog>();
    public DbSet<TransactionalOutboxMessage> TransactionalOutbox => Set<TransactionalOutboxMessage>();
    public DbSet<ConsumedSignatureToken> ConsumedSignatureTokens => Set<ConsumedSignatureToken>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(InteropDbContext).Assembly);
        modelBuilder.ApplyConfiguration(new AuditLogEntryConfiguration());
        modelBuilder.ApplyConfiguration(new TransactionalOutboxMessageConfiguration());
        modelBuilder.ApplyConfiguration(new ConsumedSignatureTokenConfiguration());
        modelBuilder.ConfigureStandaloneTenancy(this);
    }
}
