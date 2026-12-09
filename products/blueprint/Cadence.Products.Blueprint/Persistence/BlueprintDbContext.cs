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
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.ProtocolVersion });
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
