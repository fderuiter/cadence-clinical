using System;
using System.Collections.Generic;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Products.Atlas.Compliance;
using Cadence.Products.Atlas.Contracts;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Atlas.Persistence;

/// <summary>
/// Isolated EF Core <see cref="DbContext"/> for Cadence Atlas owning PostgreSQL schema <c>atlas</c>.
/// </summary>
public sealed class AtlasDbContext(DbContextOptions<AtlasDbContext> options)
    : GxPModuleDbContext(options, AtlasSchemaName)
{
    public const string AtlasSchemaName = "atlas";

    private static readonly ClinicalTenantIdConverter TenantConverter = new();
    private static readonly ClinicalStudyIdConverter StudyConverter = new();
    private static readonly ClinicalSiteIdConverter SiteConverter = new();

    public DbSet<AtlasSiteGreenlightRecord> SiteGreenlightRecords => Set<AtlasSiteGreenlightRecord>();

    public DbSet<AtlasDoaAssignmentRecord> DoaAssignmentRecords => Set<AtlasDoaAssignmentRecord>();

    public DbSet<AtlasMonitoringVisitRecord> MonitoringVisitRecords => Set<AtlasMonitoringVisitRecord>();

    public DbSet<AtlasEssentialDocumentRecord> EssentialDocumentRecords => Set<AtlasEssentialDocumentRecord>();

    public DbSet<AtlasEssentialDocumentBlobRecord> EssentialDocumentBlobs => Set<AtlasEssentialDocumentBlobRecord>();

    public DbSet<SiteComplianceCache> SiteComplianceCaches => Set<SiteComplianceCache>();

    public DbSet<SiteActivationPeriod> SiteActivationPeriods => Set<SiteActivationPeriod>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<AtlasSiteGreenlightRecord>(entity =>
        {
            entity.ToTable("atlas_site_greenlight_records", AtlasSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.SiteKey).HasColumnName("site_key").HasColumnType("uuid").HasConversion(SiteConverter).IsRequired();
            entity.Property(e => e.CountryCode).HasMaxLength(16).IsRequired();
            entity.Property(e => e.StudyCode).HasMaxLength(255);
            entity.Property(e => e.SiteCode).HasMaxLength(255);
            entity.Property(e => e.Status).HasMaxLength(32).IsRequired();
            entity.Property(e => e.GreenlightToken).HasMaxLength(2048);
            entity.Property(e => e.CertifiedBy).HasMaxLength(256);
            entity.Property(e => e.CertifiedAtUtc);
            entity.Property(e => e.SignatureReceiptId).HasMaxLength(128);
            entity.Property(e => e.IsOverridden).IsRequired().HasDefaultValue(false);
            entity.Property(e => e.OverrideJustification).HasMaxLength(1000);
            entity.Property(e => e.AuditBlockHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.SiteKey }).IsUnique();
            entity.HasIndex(e => new { e.TenantId, e.StudyCode, e.SiteCode });
        });

        modelBuilder.Entity<AtlasDoaAssignmentRecord>(entity =>
        {
            entity.ToTable("atlas_doa_assignment_records", AtlasSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.SiteKey).HasColumnName("site_key").HasColumnType("uuid").HasConversion(SiteConverter).IsRequired();
            entity.Property(e => e.AssigneeActorId).HasMaxLength(256).IsRequired();
            entity.Property(e => e.Capability).HasMaxLength(128).IsRequired();
            entity.Property(e => e.ScopeKey).HasMaxLength(128);
            entity.Property(e => e.KernelGrantId).HasColumnName("kernel_grant_id").HasColumnType("uuid");
            entity.Property(e => e.Status).HasMaxLength(32).IsRequired();
            entity.Property(e => e.SignatureReceiptId).HasMaxLength(128).IsRequired();
            entity.Property(e => e.AuditBlockHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.SiteKey, e.AssigneeActorId, e.Capability });
            entity.HasIndex(e => new { e.TenantId, e.KernelGrantId });
        });

        modelBuilder.Entity<AtlasMonitoringVisitRecord>(entity =>
        {
            entity.ToTable("atlas_monitoring_visit_records", AtlasSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.SiteKey).HasColumnName("site_key").HasColumnType("uuid").HasConversion(SiteConverter).IsRequired();
            entity.Property(e => e.VisitType).HasMaxLength(32).IsRequired();
            entity.Property(e => e.MonitorActorId).HasMaxLength(256).IsRequired();
            entity.Property(e => e.Status).HasMaxLength(32).IsRequired();
            entity.Property(e => e.FindingsJson).IsRequired();
            entity.Property(e => e.AuditBlockHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.SiteKey });
        });

        modelBuilder.Entity<AtlasEssentialDocumentRecord>(entity =>
        {
            entity.ToTable("atlas_essential_document_records", AtlasSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.SiteKey).HasColumnName("site_key").HasColumnType("uuid").HasConversion(SiteConverter).IsRequired();
            entity.Property(e => e.TmfZoneCode).HasMaxLength(64).IsRequired();
            entity.Property(e => e.TmfZone).IsRequired().HasDefaultValue(1);
            entity.Property(e => e.TmfSection).HasMaxLength(32).IsRequired().HasDefaultValue("01.01");
            entity.Property(e => e.ArtifactName).HasMaxLength(256).IsRequired().HasDefaultValue(string.Empty);
            entity.Property(e => e.Status).HasMaxLength(32).IsRequired().HasDefaultValue("DRAFT");
            entity.Property(e => e.Title).HasMaxLength(256).IsRequired();
            entity.Property(e => e.FileName).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ContentType).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Sha256Digest).HasMaxLength(128).IsRequired();
            entity.Property(e => e.StorageKey).HasMaxLength(256).IsRequired();
            entity.Property(e => e.AuditBlockHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Signer).HasMaxLength(256);
            entity.Property(e => e.SignedAtUtc);
            entity.Property(e => e.SignatureReceiptId).HasMaxLength(128);
            entity.Property(e => e.SignatureManifestation).HasMaxLength(1024);
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.SiteKey, e.TmfZoneCode });
        });

        modelBuilder.Entity<AtlasEssentialDocumentBlobRecord>(entity =>
        {
            entity.ToTable("atlas_essential_document_blobs", AtlasSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.DocumentId).HasColumnName("document_id").HasColumnType("uuid").IsRequired();
            entity.Property(e => e.StorageKey).HasColumnName("storage_key").HasMaxLength(256).IsRequired();
            entity.Property(e => e.ContentType).HasMaxLength(128).IsRequired();
            entity.Property(e => e.SizeBytes).IsRequired();
            entity.Property(e => e.Sha256Digest).HasMaxLength(128).IsRequired();
            entity.Property(e => e.ContentBytes).HasColumnType("bytea").IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasOne<AtlasEssentialDocumentRecord>()
                .WithMany()
                .HasForeignKey(e => e.DocumentId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => new { e.TenantId, e.StorageKey }).IsUnique();
            entity.HasIndex(e => new { e.TenantId, e.DocumentId });
        });

        modelBuilder.Entity<SiteComplianceCache>(entity =>
        {
            entity.ToTable("site_compliance_caches", AtlasSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyCode).HasConversion(c => c.Value, v => new AtlasStudyCode(v)).HasMaxLength(255).IsRequired();
            entity.Property(e => e.SiteCode).HasConversion(c => c.Value, v => new AtlasSiteCode(v)).HasMaxLength(255).IsRequired();
            entity.Property(e => e.Milestone).HasMaxLength(255).IsRequired();
            entity.Property(e => e.IsActivated).IsRequired().HasDefaultValue(false);
            entity.Property(e => e.ActivatedAt);
            entity.Property(e => e.ActivatedBy).HasMaxLength(255);
            entity.Ignore(e => e.MissingDocuments);
            entity.PrimitiveCollection<List<string>>("_missingDocuments")
                .UsePropertyAccessMode(PropertyAccessMode.Field)
                .HasColumnName("missing_documents")
                .HasColumnType("text[]");
            entity.Property(e => e.Version).IsConcurrencyToken(false);
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.StudyCode, e.SiteCode, e.Milestone }).IsUnique();
        });

        modelBuilder.Entity<SiteActivationPeriod>(entity =>
        {
            entity.ToTable("site_activation_periods", AtlasSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.SiteComplianceCacheId).IsRequired();
            entity.Property(e => e.StudyCode).HasConversion(c => c.Value, v => new AtlasStudyCode(v)).HasMaxLength(255).IsRequired();
            entity.Property(e => e.SiteCode).HasConversion(c => c.Value, v => new AtlasSiteCode(v)).HasMaxLength(255).IsRequired();
            entity.Property(e => e.Milestone).HasMaxLength(255).IsRequired();
            entity.PrimitiveCollection(e => e.MissingDocuments)
                .HasColumnName("missing_documents")
                .HasColumnType("text[]");
            entity.Property(e => e.IsActivated).IsRequired().HasDefaultValue(false);
            entity.Property(e => e.ActivatedAt);
            entity.Property(e => e.ActivatedBy).HasMaxLength(255);
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(1000).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasOne<SiteComplianceCache>()
                .WithMany()
                .HasForeignKey(e => e.SiteComplianceCacheId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => e.SiteComplianceCacheId);
            entity.HasIndex(e => new { e.TenantId, e.StudyCode, e.SiteCode, e.Milestone });
            AtlasBitemporalPeriodHelper.ConfigureBitemporal(entity, this);
        });

        modelBuilder.ConfigureGxPProductSignatureTokens();

        base.OnModelCreating(modelBuilder);
    }
}
