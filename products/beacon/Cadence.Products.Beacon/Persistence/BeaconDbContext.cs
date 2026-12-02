using System;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Beacon.Persistence;

/// <summary>
/// Isolated EF Core <see cref="DbContext"/> for Cadence Beacon owning PostgreSQL schema <c>beacon</c>.
/// </summary>
public sealed class BeaconDbContext(DbContextOptions<BeaconDbContext> options)
    : GxPModuleDbContext(options, BeaconSchemaName)
{
    public const string BeaconSchemaName = "beacon";

    private static readonly ClinicalTenantIdConverter TenantConverter = new();
    private static readonly ClinicalStudyIdConverter StudyConverter = new();
    private static readonly ClinicalSiteIdConverter SiteConverter = new();
    private static readonly ClinicalParticipantIdConverter ParticipantConverter = new();

    public DbSet<BeaconConsentRecord> ConsentRecords => Set<BeaconConsentRecord>();

    public DbSet<BeaconOfflineSubmissionReceipt> OfflineSubmissionReceipts => Set<BeaconOfflineSubmissionReceipt>();

    public DbSet<BeaconReconsentRequirement> ReconsentRequirements => Set<BeaconReconsentRequirement>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<BeaconConsentRecord>(entity =>
        {
            entity.ToTable("beacon_consent_records", BeaconSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.SiteKey).HasColumnName("site_key").HasColumnType("uuid").HasConversion(SiteConverter).IsRequired();
            entity.Property(e => e.ParticipantKey).HasColumnName("participant_key").HasColumnType("uuid").HasConversion(ParticipantConverter).IsRequired();
            entity.Property(e => e.TemplateCode).HasMaxLength(128).IsRequired();
            entity.Property(e => e.ConsentRevision).HasMaxLength(64).IsRequired();
            entity.Property(e => e.Locale).HasMaxLength(32).IsRequired();
            entity.Property(e => e.LivenessTokenHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.DocumentDigestSha256).HasMaxLength(128).IsRequired();
            entity.Property(e => e.SignatureReceiptId).HasMaxLength(128).IsRequired();
            entity.Property(e => e.AuditBlockHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Status).HasMaxLength(32).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.ParticipantKey });
        });

        modelBuilder.Entity<BeaconOfflineSubmissionReceipt>(entity =>
        {
            entity.ToTable("beacon_offline_submission_receipts", BeaconSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.ParticipantKey).HasColumnName("participant_key").HasColumnType("uuid").HasConversion(ParticipantConverter).IsRequired();
            entity.Property(e => e.IdempotencyKey).HasMaxLength(128).IsRequired();
            entity.Property(e => e.ConsentRevision).HasMaxLength(64).IsRequired();
            entity.Property(e => e.PayloadHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Locale).HasMaxLength(32).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.ParticipantKey, e.IdempotencyKey }).IsUnique();
        });

        modelBuilder.Entity<BeaconReconsentRequirement>(entity =>
        {
            entity.ToTable("beacon_reconsent_requirements", BeaconSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.ParticipantKey).HasColumnName("participant_key").HasColumnType("uuid").HasConversion(ParticipantConverter).IsRequired();
            entity.Property(e => e.TemplateCode).HasMaxLength(128).IsRequired();
            entity.Property(e => e.RequiredRevision).HasMaxLength(64).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.ParticipantKey, e.RequiredRevision }).IsUnique();
        });

        base.OnModelCreating(modelBuilder);
    }
}
