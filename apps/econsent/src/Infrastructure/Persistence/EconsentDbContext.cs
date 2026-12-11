using System;

using Cadence.Apps.Econsent.Domain;
using Cadence.Apps.Econsent.Infrastructure.Persistence.Configurations;
using Cadence.Core.Domain;
using Cadence.Core.Domain.Audit;
using Cadence.Database.Configurations;
using Cadence.Database.Signatures;
using Cadence.Database.Tenancy;
using Cadence.Security.FieldProtection;

using MassTransit;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Cadence.Apps.Econsent.Infrastructure.Persistence;

/// <summary>
/// EF Core 10 DbContext for eConsent microservice persistence gateway. Signer e-mail addresses are encrypted at rest
/// with <paramref name="fieldEncryptor"/> (#4770).
/// </summary>
public sealed class EconsentDbContext(DbContextOptions<EconsentDbContext> options, IFieldEncryptor fieldEncryptor)
    : DbContext(options), IFieldEncryptingDbContext, ITenantScopedDbContext
{
    public Guid? ActiveInMemoryTenantFilter => StandaloneTenantModelExtensions.ResolveInMemoryTenantFilter(this);

    public string? ActiveInMemoryTenantStringFilter => StandaloneTenantModelExtensions.ResolveInMemoryTenantStringFilter(this);
    /// <inheritdoc />
    public IFieldEncryptor FieldEncryptor { get; } = fieldEncryptor;

    public DbSet<ConsentDocument> ConsentDocuments => Set<ConsentDocument>();
    public DbSet<ConsentDocumentRevision> ConsentDocumentRevisions => Set<ConsentDocumentRevision>();
    public DbSet<EtmfArchivalDelivery> EtmfArchivalDeliveries => Set<EtmfArchivalDelivery>();
    public DbSet<SubjectConsent> SubjectConsents => Set<SubjectConsent>();
    public DbSet<ComprehensionCheck> ComprehensionChecks => Set<ComprehensionCheck>();
    public DbSet<ComprehensionResult> ComprehensionResults => Set<ComprehensionResult>();
    public DbSet<ConsentSignature> ConsentSignatures => Set<ConsentSignature>();
    public DbSet<ConsentClause> ConsentClauses => Set<ConsentClause>();
    public DbSet<ConsentTemplate> ConsentTemplates => Set<ConsentTemplate>();
    public DbSet<ConsentAuditLog> ConsentAuditLogs => Set<ConsentAuditLog>();
    public DbSet<ConsentTranslation> ConsentTranslations => Set<ConsentTranslation>();
    public DbSet<GranularConsentOption> GranularConsentOptions => Set<GranularConsentOption>();
    public DbSet<SubjectConsentOptionSelection> SubjectConsentOptionSelections => Set<SubjectConsentOptionSelection>();
    public DbSet<ReconsentRequirement> ReconsentRequirements => Set<ReconsentRequirement>();
    public DbSet<ConsentWithdrawal> ConsentWithdrawals => Set<ConsentWithdrawal>();
    public DbSet<BiometricLivenessVerification> BiometricLivenessVerifications => Set<BiometricLivenessVerification>();
    public DbSet<ReplicatedScopeLock> ReplicatedScopeLocks => Set<ReplicatedScopeLock>();
    public DbSet<AuditLogEntry> AuditLogEntries => Set<AuditLogEntry>();
    public DbSet<TransactionalOutboxMessage> TransactionalOutbox => Set<TransactionalOutboxMessage>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);
        if (optionsBuilder.Options.FindExtension<Microsoft.EntityFrameworkCore.Infrastructure.CoreOptionsExtension>()?.InternalServiceProvider is null)
        {
            optionsBuilder.ReplaceService<IModelCacheKeyFactory, FieldEncryptionModelCacheKeyFactory>();
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        // Used e-signature tokens, single use across instances and restarts (ADR-2515, #5434).
        modelBuilder.ApplyConfiguration(new ConsumedSignatureTokenConfiguration());

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(EconsentDbContext).Assembly);
        modelBuilder.ApplyConfiguration(new ConsentSignatureConfiguration(FieldEncryptor));
        modelBuilder.ApplyConfiguration(new AuditLogEntryConfiguration());
        modelBuilder.ApplyConfiguration(new TransactionalOutboxMessageConfiguration());

        modelBuilder.AddTransactionalOutboxEntities();
        modelBuilder.ConfigureStandaloneTenancy(this);
    }
}
