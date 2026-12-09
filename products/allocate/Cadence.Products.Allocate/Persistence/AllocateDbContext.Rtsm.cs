using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Products.Allocate.Persistence;

public sealed partial class AllocateDbContext
{
    public DbSet<AllocateSchemeVersion> SchemeVersions => Set<AllocateSchemeVersion>();

    public DbSet<AllocateListSlot> ListSlots => Set<AllocateListSlot>();

    public DbSet<AllocateSubjectAllocation> SubjectAllocations => Set<AllocateSubjectAllocation>();

    public DbSet<AllocateIpKitItem> IpKitInventoryItems => Set<AllocateIpKitItem>();

    public DbSet<AllocateIpKitBatch> IpKitReconciliationBatches => Set<AllocateIpKitBatch>();

    public DbSet<AllocateIpKitCertificate> IpKitReconciliationCertificates => Set<AllocateIpKitCertificate>();

    private static void ConfigureAuditMetadata<TEntity>(EntityTypeBuilder<TEntity> entity)
        where TEntity : class, IGxPAuditable
    {
        entity.HasKey("Id");
        entity.Property<ClinicalTenantId>("TenantId")
            .HasColumnName("tenant_id")
            .HasColumnType("uuid")
            .HasConversion(TenantConverter)
            .IsRequired();
        entity.Property(e => e.CreatedBy).HasMaxLength(255).IsRequired();
        entity.Property(e => e.ReasonForChange).HasMaxLength(1000).IsRequired();
        entity.Property(e => e.VersionIndex).IsConcurrencyToken();
    }

    private static void ConfigureGovernanceAndRtsmEntities(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AllocateSchemeVersion>(entity =>
        {
            entity.ToTable("randomization_schemes", AllocateSchemaName);
            ConfigureAuditMetadata(entity);
            entity.Property(e => e.StudyCode).HasMaxLength(255).IsRequired();
            entity.Property(e => e.Method).HasConversion<string>().HasMaxLength(32).IsRequired();
            entity.Property(e => e.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
            entity.Property(e => e.ArmsJson).HasColumnType("jsonb").IsRequired();
            entity.Property(e => e.StratificationFactorsJson).HasColumnType("jsonb").IsRequired();
            entity.Property(e => e.BlockSizesJson).HasColumnType("jsonb").IsRequired();
            entity.Property(e => e.ConfigurationHash).HasMaxLength(64).IsRequired();
            entity.Property(e => e.DraftedBy).HasMaxLength(255).IsRequired();
            entity.Property(e => e.ApprovedBy).HasMaxLength(255);
            entity.Property(e => e.ApprovalReason).HasMaxLength(1000);
            entity.HasIndex(e => new { e.TenantId, e.StudyCode, e.Version }).IsUnique();
            entity.HasIndex(e => new { e.TenantId, e.StudyCode })
                .IsUnique()
                .HasFilter("\"Status\" = 'Approved'")
                .HasDatabaseName("IX_randomization_schemes_TenantId_StudyCode_Approved");
        });

        modelBuilder.Entity<AllocateListSlot>(entity =>
        {
            entity.ToTable("randomization_list_slots", AllocateSchemaName);
            ConfigureAuditMetadata(entity);
            entity.Property(e => e.StratumKey).HasMaxLength(1024).IsRequired();
            entity.Property(e => e.ArmCiphertext).IsRequired();
            entity.HasIndex(e => new { e.SchemeId, e.StratumKey, e.Sequence }).IsUnique();
            entity.HasIndex(e => e.AllocationId).IsUnique().HasFilter("\"AllocationId\" IS NOT NULL");
            entity.HasOne<AllocateSchemeVersion>().WithMany().HasForeignKey(e => e.SchemeId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AllocateSubjectAllocation>(entity =>
        {
            entity.ToTable("randomization_allocations", AllocateSchemaName);
            ConfigureAuditMetadata(entity);
            entity.Property(e => e.StudyCode).HasMaxLength(255).IsRequired();
            entity.Property(e => e.SiteCode).HasMaxLength(255);
            entity.Property(e => e.SubjectCode).HasMaxLength(255).IsRequired();
            entity.Property(e => e.StratumKey).HasMaxLength(1024).IsRequired();
            entity.Property(e => e.StratificationFactorsJson).HasColumnType("jsonb").IsRequired();
            entity.Property(e => e.ArmCiphertext).IsRequired();
            entity.Property(e => e.KitNumber).HasMaxLength(255);
            entity.Property(e => e.AllocatedBy).HasMaxLength(255).IsRequired();
            entity.HasIndex(e => new { e.TenantId, e.StudyCode, e.SubjectCode }).IsUnique();
            entity.HasIndex(e => new { e.SchemeId, e.StratumKey, e.Sequence }).IsUnique();
            entity.HasIndex(e => new { e.TenantId, e.StudyCode, e.AllocatedAt });
            entity.HasOne<AllocateSchemeVersion>().WithMany().HasForeignKey(e => e.SchemeId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AllocateIpKitItem>(entity =>
        {
            entity.ToTable("ip_kit_inventory_items", AllocateSchemaName);
            ConfigureAuditMetadata(entity);
            entity.Property(e => e.KitNumber).HasMaxLength(255).IsRequired();
            entity.Property(e => e.StudyCode).HasMaxLength(255).IsRequired();
            entity.Property(e => e.SiteCode).HasMaxLength(255).IsRequired();
            entity.Property(e => e.LotNumber).HasMaxLength(255).IsRequired();
            entity.Property(e => e.Status).HasMaxLength(100).IsRequired();
            entity.Property(e => e.TreatmentArm).HasMaxLength(1024);
            entity.Property(e => e.DispositionReason).HasMaxLength(255);
            entity.Property(e => e.LastReconciledBatchId).HasMaxLength(255);
            entity.Property(e => e.LastReconciledBy).HasMaxLength(255);
            entity.Property(e => e.AssignedSubjectCode).HasMaxLength(255);
            entity.HasIndex(e => new { e.TenantId, e.StudyCode, e.SiteCode, e.KitNumber }).IsUnique();
            entity.HasIndex(e => e.AssignedRandomizationId).IsUnique().HasFilter("\"AssignedRandomizationId\" IS NOT NULL");
        });

        modelBuilder.Entity<AllocateIpKitBatch>(entity =>
        {
            entity.ToTable("ip_kit_reconciliation_batches", AllocateSchemaName);
            ConfigureAuditMetadata(entity);
            entity.Property(e => e.BatchNumber).HasMaxLength(255).IsRequired();
            entity.Property(e => e.StudyCode).HasMaxLength(255).IsRequired();
            entity.Property(e => e.SiteCode).HasMaxLength(255).IsRequired();
            entity.Property(e => e.ProcessedBy).HasMaxLength(255).IsRequired();
            entity.Property(e => e.CertificateId).HasMaxLength(255).IsRequired();
            entity.Property(e => e.Notes).HasMaxLength(2000);
            entity.Property(e => e.ItemsJson).IsRequired();
            entity.HasIndex(e => new { e.TenantId, e.BatchNumber }).IsUnique();
        });

        modelBuilder.Entity<AllocateIpKitCertificate>(entity =>
        {
            entity.ToTable("ip_kit_reconciliation_certificates", AllocateSchemaName);
            ConfigureAuditMetadata(entity);
            entity.Property(e => e.CertificateId).HasMaxLength(255).IsRequired();
            entity.Property(e => e.BatchId).HasMaxLength(255).IsRequired();
            entity.Property(e => e.BatchNumber).HasMaxLength(255).IsRequired();
            entity.Property(e => e.StudyCode).HasMaxLength(255).IsRequired();
            entity.Property(e => e.SiteCode).HasMaxLength(255).IsRequired();
            entity.Property(e => e.IssuedBy).HasMaxLength(255).IsRequired();
            entity.Property(e => e.KitNumbersJson).IsRequired();
            entity.Property(e => e.SummaryJson).IsRequired();
            entity.Property(e => e.DigitalSignature).HasMaxLength(500).IsRequired();
            entity.HasIndex(e => new { e.TenantId, e.CertificateId }).IsUnique();
        });
    }
}
