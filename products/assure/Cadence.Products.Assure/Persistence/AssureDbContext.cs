using System;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;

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

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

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

        base.OnModelCreating(modelBuilder);
    }
}
