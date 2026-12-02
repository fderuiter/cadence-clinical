using System;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;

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
            entity.Property(e => e.Status).HasMaxLength(32).IsRequired();
            entity.Property(e => e.AuditBlockHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.SiteKey }).IsUnique();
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
            entity.Property(e => e.Status).HasMaxLength(32).IsRequired();
            entity.Property(e => e.SignatureReceiptId).HasMaxLength(128).IsRequired();
            entity.Property(e => e.AuditBlockHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.SiteKey, e.AssigneeActorId, e.Capability });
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
            entity.Property(e => e.Title).HasMaxLength(256).IsRequired();
            entity.Property(e => e.FileName).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ContentType).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Sha256Digest).HasMaxLength(128).IsRequired();
            entity.Property(e => e.StorageKey).HasMaxLength(256).IsRequired();
            entity.Property(e => e.AuditBlockHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.SiteKey, e.TmfZoneCode });
        });

        base.OnModelCreating(modelBuilder);
    }
}
