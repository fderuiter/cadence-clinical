using System;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Products.Lens.CentralLabs;
using Cadence.Products.Lens.Imaging;
using Cadence.Products.Lens.ReferenceRanges;
using Cadence.Products.Lens.ReferenceRanges.Import;
using Cadence.Products.Lens.Telemetry;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Products.Lens.Persistence;

/// <summary>Owns the Lens workflow and audit tables in the dedicated Lens schema.</summary>
public sealed class LensDbContext(DbContextOptions<LensDbContext> options)
    : GxPModuleDbContext(options, LensSchemaName)
{
    /// <summary>Lens PostgreSQL schema.</summary>
    public const string LensSchemaName = "lens";

    internal DbSet<LensReferenceRange> ReferenceRanges => Set<LensReferenceRange>();

    internal DbSet<LensLabFlagEvidence> LabFlags => Set<LensLabFlagEvidence>();

    internal DbSet<LensImagingReviewEvidence> ImagingReviews => Set<LensImagingReviewEvidence>();

    internal DbSet<LensTelemetryEvidence> Telemetry => Set<LensTelemetryEvidence>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        MapRecord(modelBuilder.Entity<LensReferenceRange>(), "reference_ranges");
        MapRecord(modelBuilder.Entity<LensLabImportJob>(), "lab_import_jobs");
        MapRecord(modelBuilder.Entity<LensLabFlagEvidence>(), "lab_flags");
        MapRecord(modelBuilder.Entity<LensImagingReviewEvidence>(), "imaging_reviews");
        MapRecord(modelBuilder.Entity<LensTelemetryEvidence>(), "telemetry_evidence");
        base.OnModelCreating(modelBuilder);
    }

    private static void MapRecord<TEntity>(EntityTypeBuilder<TEntity> entity, string table)
        where TEntity : class, ILensRecord
    {
        entity.ToTable(table, LensSchemaName);
        entity.HasKey(e => e.Id);
        entity.Property(e => e.TenantId).HasColumnName("tenant_id");
        entity.Property(e => e.StudyKey).HasColumnName("study_key").HasConversion<ClinicalStudyIdConverter>();
        entity.Property(e => e.SiteKey).HasColumnName("site_key").HasConversion<ClinicalSiteIdConverter>();
        entity.Property(e => e.PayloadJson).HasColumnType("jsonb").IsRequired();
        entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.SiteKey });
    }
}

internal interface ILensRecord : IGxPAuditable
{
    new DateTime CreatedAt { get; set; }

    new string CreatedBy { get; set; }

    new string ReasonForChange { get; set; }

    new long VersionIndex { get; set; }

    Guid Id { get; set; }

    ClinicalTenantId TenantId { get; set; }

    ClinicalStudyId StudyKey { get; set; }

    ClinicalSiteId? SiteKey { get; set; }

    string PayloadJson { get; set; }
}
