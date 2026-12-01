using System;

using Cadence.Apps.Safety.Domain;
using Cadence.Core.Domain;
using Cadence.Core.Domain.Audit;
using Cadence.Database.Configurations;
using Cadence.Database.Signatures;
using Cadence.Database.Tenancy;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Apps.Safety.Infrastructure.Persistence;

/// <summary>
/// EF Core 10 DbContext for Safety microservice persistence gateway.
/// </summary>
public sealed class SafetyDbContext(DbContextOptions<SafetyDbContext> options) : DbContext(options), ITenantScopedDbContext
{
    public Guid? ActiveInMemoryTenantFilter => StandaloneTenantModelExtensions.ResolveInMemoryTenantFilter(this);

    public string? ActiveInMemoryTenantStringFilter => StandaloneTenantModelExtensions.ResolveInMemoryTenantStringFilter(this);

    public DbSet<IcsrReportingEvaluation> SafetyReportingEvaluations => Set<IcsrReportingEvaluation>();
    public DbSet<SafetyCaseIcsr> SafetyCases => Set<SafetyCaseIcsr>();
    public DbSet<ExportJob> SafetyExportJobs => Set<ExportJob>();
    public DbSet<SaeReconciliationRun> SaeReconciliationRuns => Set<SaeReconciliationRun>();
    public DbSet<SaeDiscrepancy> SaeDiscrepancies => Set<SaeDiscrepancy>();
    public DbSet<SaeReconciliationJob> SaeReconciliationJobs => Set<SaeReconciliationJob>();
    public DbSet<SafetyNarrative> SafetyNarratives => Set<SafetyNarrative>();
    public DbSet<SafetyNarrativeRevision> SafetyNarrativeRevisions => Set<SafetyNarrativeRevision>();
    public DbSet<SafetyAuditLog> SafetyAuditLogs => Set<SafetyAuditLog>();
    public DbSet<As2Transmission> SafetyAs2Transmissions => Set<As2Transmission>();
    public DbSet<As2TransmissionAuditLog> SafetyAs2TransmissionAuditLogs => Set<As2TransmissionAuditLog>();
    public DbSet<SafetySignalDetectionRun> SafetySignalDetectionRuns => Set<SafetySignalDetectionRun>();
    public DbSet<SafetySignalAlert> SafetySignalAlerts => Set<SafetySignalAlert>();
    public DbSet<PeriodicSafetyReportRecord> PeriodicSafetyReports => Set<PeriodicSafetyReportRecord>();
    public DbSet<PeriodicSafetyReportRevision> PeriodicSafetyReportRevisions => Set<PeriodicSafetyReportRevision>();
    public DbSet<DeviceSafetyInvestigation> DeviceSafetyInvestigations => Set<DeviceSafetyInvestigation>();
    public DbSet<AuditLogEntry> AuditLogEntries => Set<AuditLogEntry>();
    public DbSet<TransactionalOutboxMessage> TransactionalOutbox => Set<TransactionalOutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        // Used e-signature tokens, single use across instances and restarts (ADR-2515, #5434, #5462).
        modelBuilder.ApplyConfiguration(new ConsumedSignatureTokenConfiguration());

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(SafetyDbContext).Assembly);
        modelBuilder.ApplyConfiguration(new AuditLogEntryConfiguration());
        modelBuilder.ApplyConfiguration(new TransactionalOutboxMessageConfiguration());
        modelBuilder.ConfigureStandaloneTenancy(this);
    }
}
