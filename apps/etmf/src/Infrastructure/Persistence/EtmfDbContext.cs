using System;

using Cadence.Apps.Etmf.Domain;
using Cadence.Core.Domain;
using Cadence.Core.Domain.Audit;
using Cadence.Database.Configurations;
using Cadence.Database.Signatures;
using Cadence.Database.Tenancy;

using MassTransit;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Apps.Etmf.Infrastructure.Persistence;

/// <summary>
/// EF Core 10 DbContext for eTMF microservice persistence gateway.
/// </summary>
public sealed class EtmfDbContext(DbContextOptions<EtmfDbContext> options) : DbContext(options), ITenantScopedDbContext
{
    /// <summary>Until when a claimed outbox message belongs to one worker; null when nobody holds it.</summary>
    public const string OutboxLeaseExpiresAt = "LeaseExpiresAt";

    /// <summary>The earliest retry of an outbox message whose last delivery failed; null when it is due.</summary>
    public const string OutboxNextAttemptAt = "NextAttemptAt";

    public Guid? ActiveInMemoryTenantFilter => StandaloneTenantModelExtensions.ResolveInMemoryTenantFilter(this);

    public string? ActiveInMemoryTenantStringFilter => StandaloneTenantModelExtensions.ResolveInMemoryTenantStringFilter(this);

    public DbSet<TmfDocument> TmfDocuments => Set<TmfDocument>();
    public DbSet<TmfDocumentRevision> TmfDocumentRevisions => Set<TmfDocumentRevision>();
    public DbSet<TmfExpectedDocument> TmfExpectedDocuments => Set<TmfExpectedDocument>();
    public DbSet<TmfAuditLedgerSeal> TmfAuditLedgerSeals => Set<TmfAuditLedgerSeal>();
    public DbSet<TmfAuditLog> TmfAuditLogs => Set<TmfAuditLog>();
    public DbSet<TmfDocumentExpirationAlertState> TmfDocumentExpirationAlertStates => Set<TmfDocumentExpirationAlertState>();
    public DbSet<TmfDocumentQcTransition> TmfDocumentQcTransitions => Set<TmfDocumentQcTransition>();
    public DbSet<TmfExportJob> TmfExportJobs => Set<TmfExportJob>();
    public DbSet<AuditLogEntry> AuditLogEntries => Set<AuditLogEntry>();
    public DbSet<TransactionalOutboxMessage> TransactionalOutbox => Set<TransactionalOutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(EtmfDbContext).Assembly);
        modelBuilder.ApplyConfiguration(new AuditLogEntryConfiguration());
        modelBuilder.ApplyConfiguration(new TransactionalOutboxMessageConfiguration());
        modelBuilder.ApplyConfiguration(new ConsumedSignatureTokenConfiguration());

        modelBuilder.AddTransactionalOutboxEntities();
        modelBuilder.ConfigureStandaloneTenancy(this);

        modelBuilder.Entity<TmfExportJob>()
            .HasIndex(StandaloneTenantModelExtensions.TenantPropertyName, nameof(TmfExportJob.CreatedAt))
            .HasDatabaseName("IX_tmf_export_jobs_queued_tenant_created")
            .HasFilter("\"Status\" = 'QUEUED'");

        // Shadow properties: the message type and its base mapping are shared with every other service's outbox.
        modelBuilder.Entity<TransactionalOutboxMessage>(outbox =>
        {
            outbox.Property<DateTimeOffset?>(OutboxLeaseExpiresAt);
            outbox.Property<DateTimeOffset?>(OutboxNextAttemptAt);
            outbox.HasIndex(StandaloneTenantModelExtensions.TenantPropertyName, nameof(TransactionalOutboxMessage.CreatedAt))
                .HasDatabaseName("IX_transactional_outbox_pending_tenant_created")
                .HasFilter("\"DispatchedAt\" IS NULL");
        });
    }
}
