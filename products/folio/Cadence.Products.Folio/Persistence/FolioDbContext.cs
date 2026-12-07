using System;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Products.Folio.Coding;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Folio.Persistence;

/// <summary>
/// Isolated EF Core <see cref="DbContext"/> for Cadence Folio owning PostgreSQL schema <c>folio</c>.
/// </summary>
public sealed class FolioDbContext(DbContextOptions<FolioDbContext> options)
    : GxPModuleDbContext(options, FolioSchemaName)
{
    public const string FolioSchemaName = "folio";

    private static readonly ClinicalTenantIdConverter TenantConverter = new();
    private static readonly ClinicalStudyIdConverter StudyConverter = new();
    private static readonly ClinicalSiteIdConverter SiteConverter = new();
    private static readonly ClinicalParticipantIdConverter ParticipantConverter = new();

    public DbSet<FolioFormRecord> FormRecords => Set<FolioFormRecord>();

    public DbSet<FolioEditCheckResult> EditCheckResults => Set<FolioEditCheckResult>();

    public DbSet<FolioQueryRecord> QueryRecords => Set<FolioQueryRecord>();

    public DbSet<FolioSdvVerification> SdvVerifications => Set<FolioSdvVerification>();

    public DbSet<FolioESourceAttestation> ESourceAttestations => Set<FolioESourceAttestation>();

    public DbSet<BulkSynonymImportJob> BulkSynonymImportJobs => Set<BulkSynonymImportJob>();

    public DbSet<SynonymRule> SynonymRules => Set<SynonymRule>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<FolioFormRecord>(entity =>
        {
            entity.ToTable("folio_form_records", FolioSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.SiteKey).HasColumnName("site_key").HasColumnType("uuid").HasConversion(SiteConverter).IsRequired();
            entity.Property(e => e.ParticipantKey).HasColumnName("participant_key").HasColumnType("uuid").HasConversion(ParticipantConverter).IsRequired();
            entity.Property(e => e.VisitCode).HasMaxLength(64).IsRequired();
            entity.Property(e => e.FormCode).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Status).HasMaxLength(32).IsRequired();
            entity.Property(e => e.ObservationsJson).IsRequired();
            entity.Property(e => e.SignatureReceiptId).HasMaxLength(128);
            entity.Property(e => e.AuditBlockHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.ParticipantKey, e.VisitCode, e.FormCode }).IsUnique();
        });

        modelBuilder.Entity<FolioEditCheckResult>(entity =>
        {
            entity.ToTable("folio_edit_check_results", FolioSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.FormId).HasColumnName("form_id").HasColumnType("uuid").IsRequired();
            entity.Property(e => e.RuleCode).HasMaxLength(128).IsRequired();
            entity.Property(e => e.FieldCode).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Severity).HasMaxLength(32).IsRequired();
            entity.Property(e => e.Message).HasMaxLength(1024).IsRequired();
            entity.Property(e => e.AuditBlockHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasOne(e => e.Form).WithMany().HasForeignKey(e => e.FormId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.FormId, e.EvaluatedAtUtc });
        });

        modelBuilder.Entity<FolioQueryRecord>(entity =>
        {
            entity.ToTable("folio_query_records", FolioSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.FormId).HasColumnName("form_id").HasColumnType("uuid").IsRequired();
            entity.Property(e => e.FieldCode).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Status).HasMaxLength(32).IsRequired();
            entity.Property(e => e.QuestionText).HasMaxLength(1024).IsRequired();
            entity.Property(e => e.ResponseText).HasMaxLength(1024);
            entity.Property(e => e.ResolutionNote).HasMaxLength(1024);
            entity.Property(e => e.AuditBlockHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasOne(e => e.Form).WithMany().HasForeignKey(e => e.FormId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.Status });
        });

        modelBuilder.Entity<FolioSdvVerification>(entity =>
        {
            entity.ToTable("folio_sdv_verifications", FolioSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.FormId).HasColumnName("form_id").HasColumnType("uuid").IsRequired();
            entity.Property(e => e.SourceReference).HasMaxLength(256).IsRequired();
            entity.Property(e => e.VerificationOutcome).HasMaxLength(64).IsRequired();
            entity.Property(e => e.VerifiedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.AuditBlockHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasOne(e => e.Form).WithMany().HasForeignKey(e => e.FormId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.FormId });
        });

        modelBuilder.Entity<FolioESourceAttestation>(entity =>
        {
            entity.ToTable("folio_esource_attestations", FolioSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.FormId).HasColumnName("form_id").HasColumnType("uuid").IsRequired();
            entity.Property(e => e.SourceSystem).HasMaxLength(128).IsRequired();
            entity.Property(e => e.ExternalRecordId).HasMaxLength(256).IsRequired();
            entity.Property(e => e.PayloadSha256).HasMaxLength(128).IsRequired();
            entity.Property(e => e.SignatureReceiptId).HasMaxLength(128).IsRequired();
            entity.Property(e => e.AuditBlockHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasOne(e => e.Form).WithMany().HasForeignKey(e => e.FormId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.SourceSystem, e.ExternalRecordId }).IsUnique();
        });

        modelBuilder.Entity<BulkSynonymImportJob>(entity =>
        {
            entity.ToTable("bulk_synonym_import_jobs", FolioSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.Scope).HasMaxLength(32).IsRequired();
            entity.Property(e => e.StudyKey).HasMaxLength(255);
            entity.Property(e => e.FileName).HasMaxLength(255).IsRequired();
            entity.Property(e => e.FileHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Status).HasMaxLength(32).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.CreatedAt });
        });

        modelBuilder.Entity<SynonymRule>(entity =>
        {
            entity.ToTable("synonym_rules", FolioSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.Scope).HasMaxLength(32).IsRequired();
            entity.Property(e => e.StudyKey).HasMaxLength(255);
            entity.Property(e => e.VerbatimText).HasMaxLength(512).IsRequired();
            entity.Property(e => e.DictionaryType).HasMaxLength(32).IsRequired();
            entity.Property(e => e.DictionaryVersion).HasMaxLength(64).IsRequired();
            entity.Property(e => e.TargetCode).HasMaxLength(128).IsRequired();
            entity.Property(e => e.TargetTerm).HasMaxLength(512).IsRequired();
            entity.Property(e => e.TargetLevel).HasMaxLength(32);
            entity.Property(e => e.Status).HasMaxLength(32).IsRequired();
            entity.Property(e => e.ImportJobId).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasOne<BulkSynonymImportJob>().WithMany().HasForeignKey(e => e.ImportJobId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => e.ImportJobId);
            entity.HasIndex(e => new { e.TenantId, e.Scope, e.StudyKey, e.Status });
        });

        base.OnModelCreating(modelBuilder);
    }
}
