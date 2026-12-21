using System;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Blueprint.Persistence;

/// <summary>
/// Isolated EF Core <see cref="DbContext"/> for Cadence Blueprint owning PostgreSQL schema <c>blueprint</c>.
/// </summary>
public sealed class BlueprintDbContext(DbContextOptions<BlueprintDbContext> options)
    : GxPModuleDbContext(options, BlueprintSchemaName)
{
    public const string BlueprintSchemaName = "blueprint";

    private static readonly ClinicalTenantIdConverter TenantConverter = new();
    private static readonly ClinicalStudyIdConverter StudyConverter = new();

    public DbSet<BlueprintProtocolBuild> ProtocolBuilds => Set<BlueprintProtocolBuild>();

    public DbSet<BlueprintCompilationArtifactRecord> CompilationArtifacts => Set<BlueprintCompilationArtifactRecord>();

    public DbSet<BlueprintAmendmentImpact> AmendmentImpacts => Set<BlueprintAmendmentImpact>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<BlueprintProtocolBuild>(entity =>
        {
            entity.ToTable("blueprint_protocol_builds", BlueprintSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.ProtocolVersion).HasMaxLength(64).IsRequired();
            entity.Property(e => e.BuildFingerprint).HasMaxLength(128).IsRequired();
            entity.Property(e => e.AuditBlockHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.CompiledFormId).HasMaxLength(256);
            entity.Property(e => e.CompiledFormHash).HasMaxLength(128);
            entity.Property(e => e.KernelProtocolVersionId).HasColumnType("uuid");
            entity.Property(e => e.PromotedBy).HasMaxLength(256);
            entity.Property(e => e.PromotionSignatureTokenId).HasMaxLength(128);
            entity.Property(e => e.PromotionAuditBlockHash).HasMaxLength(128);
            entity.Property(e => e.CanonicalUsdmSha256).HasMaxLength(64);
            entity.Property(e => e.OpenRosaSha256).HasMaxLength(64);
            entity.Property(e => e.DdfIrSha256).HasMaxLength(64);
            entity.Property(e => e.OdmXmlSha256).HasMaxLength(64);
            entity.Property(e => e.StagedTerminologySha256).HasMaxLength(64);
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.ProtocolVersion });
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.KernelProtocolVersionId });
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.ProtocolVersion, e.CompiledAtUtc });
        });

        modelBuilder.Entity<BlueprintCompilationArtifactRecord>(entity =>
        {
            entity.ToTable("blueprint_compilation_artifacts", BlueprintSchemaName);
            entity.HasKey(e => e.BuildId);
            entity.Property(e => e.BuildId).HasColumnType("uuid");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.CanonicalUsdmJson).HasColumnType("text").IsRequired();
            entity.Property(e => e.OpenRosaXml).HasColumnType("text");
            entity.Property(e => e.DdfIrJson).HasColumnType("text");
            entity.Property(e => e.OdmXml).HasColumnType("text");
            entity.Property(e => e.ImportNotesJson).HasColumnType("text").HasDefaultValue("[]").IsRequired();
            entity.Property(e => e.StagedConceptsJson).HasColumnType("text").HasDefaultValue("[]").IsRequired();
            entity.Property(e => e.StagedTerminologyJson).HasColumnType("text").HasDefaultValue("[]").IsRequired();
            entity.Property(e => e.CreatedAt).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasOne<BlueprintProtocolBuild>()
                .WithOne()
                .HasForeignKey<BlueprintCompilationArtifactRecord>(e => e.BuildId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => new { e.TenantId, e.StudyKey });
        });

        modelBuilder.Entity<BlueprintAmendmentImpact>(entity =>
        {
            entity.ToTable("blueprint_amendment_impacts", BlueprintSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.BaselineVersion).HasMaxLength(64).IsRequired();
            entity.Property(e => e.TargetVersion).HasMaxLength(64).IsRequired();
            entity.Property(e => e.AffectedVisitsJson).IsRequired();
            entity.Property(e => e.AffectedFormsJson).IsRequired();
            entity.Property(e => e.AffectedEditChecksJson).IsRequired();
            entity.Property(e => e.RegressedRuleIdsJson).IsRequired();
            entity.Property(e => e.AuditBlockHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.SimulationResultHash).HasMaxLength(128);
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.BaselineVersion, e.TargetVersion });
        });

        base.OnModelCreating(modelBuilder);
    }
}
