using System;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Assure.Persistence;

/// <summary>
/// Isolated EF Core <see cref="DbContext"/> for Cadence Assure owning PostgreSQL schema <c>assure</c>.
/// </summary>
public sealed class AssureDbContext(DbContextOptions<AssureDbContext> options)
    : GxPModuleDbContext(options, AssureSchemaName)
{
    public const string AssureSchemaName = "assure";

    private static readonly ClinicalTenantIdConverter TenantConverter = new();
    private static readonly ClinicalStudyIdConverter StudyConverter = new();

    public DbSet<AssureCtqFactor> CtqFactors => Set<AssureCtqFactor>();

    public DbSet<AssureCapaRecord> CapaRecords => Set<AssureCapaRecord>();

    public DbSet<AssureLockReadinessSnapshot> LockReadinessSnapshots => Set<AssureLockReadinessSnapshot>();

    public DbSet<AssureIdempotencyRecord> IdempotencyRecords => Set<AssureIdempotencyRecord>();

    public DbSet<AssureKriPolicy> KriPolicies => Set<AssureKriPolicy>();

    public DbSet<AssureKriMeasureMapping> KriMeasureMappings => Set<AssureKriMeasureMapping>();

    public DbSet<AssureKriSignalEvaluation> KriSignalEvaluations => Set<AssureKriSignalEvaluation>();

    public DbSet<AssureKriSignalReview> KriSignalReviews => Set<AssureKriSignalReview>();

    public DbSet<AssureReleaseDisposition> ReleaseDispositions => Set<AssureReleaseDisposition>();

    public DbSet<AssureInspectionBinder> InspectionBinders => Set<AssureInspectionBinder>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        ConfigureQualityEntities(modelBuilder);
        ConfigureKriAndDispositionEntities(modelBuilder);
        ConfigureInspectionBinderEntity(modelBuilder);
        modelBuilder.ConfigureGxPProductSignatureTokens();

        base.OnModelCreating(modelBuilder);
    }

    private static void ConfigureQualityEntities(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AssureCtqFactor>(entity =>
        {
            entity.ToTable("assure_ctq_factors", AssureSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.FactorCode).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Title).HasMaxLength(256).IsRequired();
            entity.Property(e => e.RiskLevel).HasMaxLength(32).IsRequired();
            entity.Property(e => e.ToleranceLimit).HasMaxLength(512).IsRequired();
            entity.Property(e => e.AuditBlockHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.FactorCode }).IsUnique();
        });

        modelBuilder.Entity<AssureCapaRecord>(entity =>
        {
            entity.ToTable("assure_capa_records", AssureSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.CtqFactorId).HasColumnName("ctq_factor_id").HasColumnType("uuid").IsRequired();
            entity.Property(e => e.CapaCode).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Severity).HasMaxLength(32).IsRequired();
            entity.Property(e => e.Status).HasMaxLength(32).IsRequired();
            entity.Property(e => e.Summary).HasMaxLength(1024).IsRequired();
            entity.Property(e => e.AuditBlockHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasOne(e => e.CtqFactor)
                .WithMany()
                .HasForeignKey(e => e.CtqFactorId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.CapaCode }).IsUnique();
        });

        modelBuilder.Entity<AssureLockReadinessSnapshot>(entity =>
        {
            entity.ToTable("assure_lock_readiness_snapshots", AssureSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.BlockersJson).IsRequired();
            entity.Property(e => e.AuditBlockHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.EvaluatedAtUtc });
        });

        modelBuilder.Entity<AssureIdempotencyRecord>(entity =>
        {
            entity.ToTable("assure_idempotency_records", AssureSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.EndpointKey).HasMaxLength(128).IsRequired();
            entity.Property(e => e.IdempotencyKey).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ResponseBodyJson).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.EndpointKey, e.IdempotencyKey }).IsUnique();
        });
    }

    private static void ConfigureKriAndDispositionEntities(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AssureKriPolicy>(entity =>
        {
            entity.ToTable("assure_kri_policies", AssureSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.PolicyCode).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Title).HasMaxLength(256).IsRequired();
            entity.Property(e => e.MeasureType).HasMaxLength(64).IsRequired();
            entity.Property(e => e.DenominatorUnit).HasMaxLength(64).IsRequired();
            entity.Property(e => e.GroupingLevel).HasMaxLength(64).IsRequired();
            entity.Property(e => e.ComparisonMethod).HasMaxLength(64).IsRequired();
            entity.Property(e => e.AuditBlockHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.PolicyCode }).IsUnique();
        });

        modelBuilder.Entity<AssureKriMeasureMapping>(entity =>
        {
            entity.ToTable("assure_kri_measure_mappings", AssureSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.PolicyId).HasColumnName("policy_id").HasColumnType("uuid").IsRequired();
            entity.Property(e => e.MappingCode).HasMaxLength(128).IsRequired();
            entity.Property(e => e.InputDomain).HasMaxLength(64).IsRequired();
            entity.Property(e => e.ParticipantIdField).HasMaxLength(128).IsRequired();
            entity.Property(e => e.GroupField).HasMaxLength(128).IsRequired();
            entity.Property(e => e.NumeratorExpression).HasMaxLength(256).IsRequired();
            entity.Property(e => e.DenominatorExpression).HasMaxLength(256).IsRequired();
            entity.Property(e => e.FieldTransformationsJson).IsRequired();
            entity.Property(e => e.AuditBlockHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasOne(e => e.Policy)
                .WithMany()
                .HasForeignKey(e => e.PolicyId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.MappingCode }).IsUnique();
        });

        modelBuilder.Entity<AssureKriSignalEvaluation>(entity =>
        {
            entity.ToTable("assure_kri_signal_evaluations", AssureSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.PolicyId).HasColumnName("policy_id").HasColumnType("uuid").IsRequired();
            entity.Property(e => e.SnapshotLabel).HasMaxLength(128).IsRequired();
            entity.Property(e => e.GroupResultsJson).IsRequired();
            entity.Property(e => e.AuditBlockHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasOne(e => e.Policy)
                .WithMany()
                .HasForeignKey(e => e.PolicyId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.PolicyId, e.EvaluatedAtUtc });
        });

        modelBuilder.Entity<AssureKriSignalReview>(entity =>
        {
            entity.ToTable("assure_kri_signal_reviews", AssureSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.EvaluationId).HasColumnName("evaluation_id").HasColumnType("uuid").IsRequired();
            entity.Property(e => e.GroupCode).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Decision).HasMaxLength(64).IsRequired();
            entity.Property(e => e.Rationale).HasMaxLength(1024).IsRequired();
            entity.Property(e => e.LinkedCapaId).HasColumnName("linked_capa_id").HasColumnType("uuid");
            entity.Property(e => e.ReviewedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.AuditBlockHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasOne(e => e.Evaluation)
                .WithMany()
                .HasForeignKey(e => e.EvaluationId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.LinkedCapa)
                .WithMany()
                .HasForeignKey(e => e.LinkedCapaId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.EvaluationId });
        });

        modelBuilder.Entity<AssureReleaseDisposition>(entity =>
        {
            entity.ToTable("assure_release_dispositions", AssureSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.UseRevision).HasMaxLength(128).IsRequired();
            entity.Property(e => e.RiskLevel).HasMaxLength(32).IsRequired();
            entity.Property(e => e.DispositionStatus).HasMaxLength(64).IsRequired();
            entity.Property(e => e.ControlEvidenceSummary).HasMaxLength(1024);
            entity.Property(e => e.ResidualRiskRationale).HasMaxLength(1024).IsRequired();
            entity.Property(e => e.HoldOrPendingBasis).HasMaxLength(1024);
            entity.Property(e => e.LinkedEvidenceJson).IsRequired();
            entity.Property(e => e.ApproverDisplayName).HasMaxLength(256).IsRequired();
            entity.Property(e => e.SignatureReceiptId).HasMaxLength(128);
            entity.Property(e => e.AuditBlockHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.UseRevision, e.DecidedAtUtc });
        });
    }

    private static void ConfigureInspectionBinderEntity(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AssureInspectionBinder>(entity =>
        {
            entity.ToTable("inspection_binders", AssureSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.BinderCode).HasMaxLength(64).IsRequired();
            entity.Property(e => e.StudyCode).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Format).HasMaxLength(32).IsRequired();
            entity.Property(e => e.MerkleRootSha256).HasMaxLength(128).IsRequired();
            entity.Property(e => e.BinderDigestSha256).HasMaxLength(128).IsRequired();
            entity.Property(e => e.PdfContentBytes).IsRequired();
            entity.Property(e => e.MerkleProofsJson).IsRequired();
            entity.Property(e => e.LockCertificateRef).HasMaxLength(256);
            entity.Property(e => e.CasebookDigestsJson).IsRequired();
            entity.Property(e => e.CsaManifestJson).IsRequired();
            entity.Property(e => e.ManifestDigestSha256).HasMaxLength(128);
            entity.Property(e => e.SignerActorId).HasMaxLength(256).IsRequired();
            entity.Property(e => e.SignerDisplayName).HasMaxLength(256).IsRequired();
            entity.Property(e => e.SignatureReceiptId).HasMaxLength(128).IsRequired();
            entity.Property(e => e.SignatureHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.SignatureKeyId).HasMaxLength(64);
            entity.Property(e => e.SignatureTokenId).HasMaxLength(128);
            entity.Property(e => e.AuditBlockHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.BinderCode }).IsUnique();
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.AssembledAtUtc });
        });
    }
}
