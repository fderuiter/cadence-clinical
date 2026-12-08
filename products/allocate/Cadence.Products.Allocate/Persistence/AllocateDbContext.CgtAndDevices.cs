using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Allocate.Persistence;

public sealed partial class AllocateDbContext
{
    public DbSet<AllocateCgtCustodyChain> CgtChainsOfCustody => Set<AllocateCgtCustodyChain>();

    public DbSet<AllocateCgtMilestoneEvent> CgtMilestoneEvents => Set<AllocateCgtMilestoneEvent>();

    public DbSet<AllocateCgtBedsideVerification> CgtBedsideVerifications => Set<AllocateCgtBedsideVerification>();

    public DbSet<AllocateCgtVialReconciliation> CgtVialReturnReconciliations => Set<AllocateCgtVialReconciliation>();

    public DbSet<AllocateCgtDestructionCertificate> CgtDestructionCertificates => Set<AllocateCgtDestructionCertificate>();

    public DbSet<AllocateDeviceInventoryItem> DeviceInventoryItems => Set<AllocateDeviceInventoryItem>();

    public DbSet<AllocateDeviceDeficiency> DeviceDeficiencies => Set<AllocateDeviceDeficiency>();

    public DbSet<AllocateDeviceQuarantineRecord> DeviceQuarantineRecords => Set<AllocateDeviceQuarantineRecord>();

    private static void ConfigureDevicesAndCgtEntities(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AllocateCgtCustodyChain>(entity =>
        {
            entity.ToTable("cgt_chains_of_custody", AllocateSchemaName);
            ConfigureAuditMetadata(entity);
            entity.Property(e => e.StudyCode).HasMaxLength(255).IsRequired();
            entity.Property(e => e.SiteCode).HasMaxLength(255).IsRequired();
            entity.Property(e => e.SubjectCode).HasMaxLength(255).IsRequired();
            entity.Property(e => e.Din).HasMaxLength(255).IsRequired();
            entity.Property(e => e.BatchId).HasMaxLength(255);
            entity.Property(e => e.CollectionSiteCode).HasMaxLength(255);
            entity.Property(e => e.ManufacturingFacilityId).HasMaxLength(255);
            entity.Property(e => e.Status).HasMaxLength(64).IsRequired();
            entity.Property(e => e.CurrentStage).HasMaxLength(64).IsRequired();
            entity.Property(e => e.UnlockToken).HasMaxLength(512);
            entity.HasIndex(e => new { e.TenantId, e.StudyCode, e.SubjectCode }).IsUnique();
            entity.HasIndex(e => e.Din);
        });

        modelBuilder.Entity<AllocateCgtMilestoneEvent>(entity =>
        {
            entity.ToTable("cgt_milestone_events", AllocateSchemaName);
            ConfigureAuditMetadata(entity);
            entity.Property(e => e.StudyCode).HasMaxLength(255).IsRequired();
            entity.Property(e => e.Stage).HasMaxLength(64).IsRequired();
            entity.Property(e => e.MilestoneType).HasMaxLength(128).IsRequired();
            entity.Property(e => e.LocationName).HasMaxLength(255);
            entity.Property(e => e.FacilityId).HasMaxLength(255);
            entity.Property(e => e.TemperatureStatus).HasMaxLength(64);
            entity.Property(e => e.CustodianId).HasMaxLength(255);
            entity.Property(e => e.CustodianName).HasMaxLength(255);
            entity.Property(e => e.CustodianRole).HasMaxLength(128);
            entity.Property(e => e.Carrier).HasMaxLength(255);
            entity.Property(e => e.TrackingNumber).HasMaxLength(255);
            entity.Property(e => e.SealId).HasMaxLength(255);
            entity.Property(e => e.DryShipperId).HasMaxLength(255);
            entity.Property(e => e.Notes).HasMaxLength(2000);
            entity.HasIndex(e => e.ChainOfCustodyId);
            entity.HasIndex(e => new { e.TenantId, e.StudyCode });
            entity.HasOne<AllocateCgtCustodyChain>().WithMany().HasForeignKey(e => e.ChainOfCustodyId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AllocateCgtBedsideVerification>(entity =>
        {
            entity.ToTable("cgt_bedside_verifications", AllocateSchemaName);
            ConfigureAuditMetadata(entity);
            entity.Property(e => e.StudyCode).HasMaxLength(255).IsRequired();
            entity.Property(e => e.SiteCode).HasMaxLength(255).IsRequired();
            entity.Property(e => e.SubjectCode).HasMaxLength(255).IsRequired();
            entity.Property(e => e.Din).HasMaxLength(255).IsRequired();
            entity.Property(e => e.BatchId).HasMaxLength(255);
            entity.Property(e => e.PatientWristbandId).HasMaxLength(255).IsRequired();
            entity.Property(e => e.PrimaryVerifierId).HasMaxLength(255).IsRequired();
            entity.Property(e => e.PrimaryVerifierName).HasMaxLength(255);
            entity.Property(e => e.PrimaryVerifierRole).HasMaxLength(128);
            entity.Property(e => e.PrimarySignatureToken).HasMaxLength(512).IsRequired();
            entity.Property(e => e.SecondaryVerifierId).HasMaxLength(255).IsRequired();
            entity.Property(e => e.SecondaryVerifierName).HasMaxLength(255);
            entity.Property(e => e.SecondaryVerifierRole).HasMaxLength(128);
            entity.Property(e => e.SecondarySignatureToken).HasMaxLength(512).IsRequired();
            entity.Property(e => e.UnlockToken).HasMaxLength(512).IsRequired();
            entity.Property(e => e.Status).HasMaxLength(64).IsRequired();
            entity.Property(e => e.Notes).HasMaxLength(2000);
            entity.HasIndex(e => new { e.TenantId, e.StudyCode, e.SubjectCode });
            entity.HasIndex(e => e.UnlockToken);
        });

        modelBuilder.Entity<AllocateCgtVialReconciliation>(entity =>
        {
            entity.ToTable("cgt_vial_return_reconciliations", AllocateSchemaName);
            ConfigureAuditMetadata(entity);
            entity.Property(e => e.StudyCode).HasMaxLength(255).IsRequired();
            entity.Property(e => e.SiteCode).HasMaxLength(255).IsRequired();
            entity.Property(e => e.SubjectCode).HasMaxLength(255).IsRequired();
            entity.Property(e => e.KitNumber).HasMaxLength(255).IsRequired();
            entity.Property(e => e.VialIdentifier).HasMaxLength(255).IsRequired();
            entity.Property(e => e.Disposition).HasMaxLength(64).IsRequired();
            entity.Property(e => e.LoggedBy).HasMaxLength(255).IsRequired();
            entity.Property(e => e.CertificateId).HasMaxLength(255);
            entity.Property(e => e.Notes).HasMaxLength(2000);
            entity.HasIndex(e => new { e.TenantId, e.StudyCode });
            entity.HasIndex(e => e.VialIdentifier);
        });

        modelBuilder.Entity<AllocateCgtDestructionCertificate>(entity =>
        {
            entity.ToTable("cgt_destruction_certificates", AllocateSchemaName);
            ConfigureAuditMetadata(entity);
            entity.Property(e => e.CertificateNumber).HasMaxLength(255).IsRequired();
            entity.Property(e => e.StudyCode).HasMaxLength(255).IsRequired();
            entity.Property(e => e.SiteCode).HasMaxLength(255).IsRequired();
            entity.Property(e => e.SubjectCode).HasMaxLength(255);
            entity.Property(e => e.Din).HasMaxLength(255);
            entity.Property(e => e.LotNumber).HasMaxLength(255).IsRequired();
            entity.Property(e => e.KitNumbersJson).IsRequired();
            entity.Property(e => e.VialIdentifiersJson).IsRequired();
            entity.Property(e => e.UnitOfMeasure).HasMaxLength(64).IsRequired();
            entity.Property(e => e.DestructionReason).HasMaxLength(512).IsRequired();
            entity.Property(e => e.DestructionMethod).HasMaxLength(255).IsRequired();
            entity.Property(e => e.DestructionFacility).HasMaxLength(255).IsRequired();
            entity.Property(e => e.Witness1Id).HasMaxLength(255).IsRequired();
            entity.Property(e => e.Witness1Name).HasMaxLength(255);
            entity.Property(e => e.Witness1Role).HasMaxLength(128);
            entity.Property(e => e.Witness1SignatureToken).HasMaxLength(512).IsRequired();
            entity.Property(e => e.Witness2Id).HasMaxLength(255).IsRequired();
            entity.Property(e => e.Witness2Name).HasMaxLength(255);
            entity.Property(e => e.Witness2Role).HasMaxLength(128);
            entity.Property(e => e.Witness2SignatureToken).HasMaxLength(512).IsRequired();
            entity.Property(e => e.CryptographicSeal).HasMaxLength(512).IsRequired();
            entity.Property(e => e.Status).HasMaxLength(64).IsRequired();
            entity.Property(e => e.Notes).HasMaxLength(2000);
            entity.HasIndex(e => new { e.TenantId, e.CertificateNumber }).IsUnique();
            entity.HasIndex(e => new { e.TenantId, e.StudyCode });
            entity.HasOne<AllocateCgtCustodyChain>().WithMany().HasForeignKey(e => e.ChainOfCustodyId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AllocateDeviceInventoryItem>(entity =>
        {
            entity.ToTable("device_inventory_items", AllocateSchemaName);
            ConfigureAuditMetadata(entity);
            entity.Property(e => e.StudyCode).HasMaxLength(128).IsRequired();
            entity.Property(e => e.SiteCode).HasMaxLength(128).IsRequired();
            entity.Property(e => e.DeviceIdentifier).HasMaxLength(256).IsRequired();
            entity.Property(e => e.BrandName).HasMaxLength(256).IsRequired();
            entity.Property(e => e.DeviceModel).HasMaxLength(128);
            entity.Property(e => e.DeviceType).HasMaxLength(64).IsRequired();
            entity.Property(e => e.DeviceClassification).HasMaxLength(64).IsRequired();
            entity.Property(e => e.UdiDi).HasMaxLength(128).IsRequired();
            entity.Property(e => e.UdiPi).HasMaxLength(256);
            entity.Property(e => e.UdiCarrierFormat).HasMaxLength(64).IsRequired();
            entity.Property(e => e.LotNumber).HasMaxLength(128).IsRequired();
            entity.Property(e => e.SerialNumber).HasMaxLength(128);
            entity.Property(e => e.SoftwareVersion).HasMaxLength(64);
            entity.Property(e => e.Status).HasMaxLength(64).IsRequired();
            entity.Property(e => e.AllocatedSubjectCode).HasMaxLength(128);
            entity.Property(e => e.DispensedBy).HasMaxLength(128);
            entity.Property(e => e.QuarantinedBy).HasMaxLength(128);
            entity.Property(e => e.QuarantineReason).HasMaxLength(2048);
            entity.HasIndex(e => new { e.TenantId, e.StudyCode, e.SiteCode });
            entity.HasIndex(e => new { e.TenantId, e.StudyCode, e.Status });
            entity.HasIndex(e => new { e.UdiDi, e.LotNumber });
            entity.HasIndex(e => e.SerialNumber);
        });

        modelBuilder.Entity<AllocateDeviceDeficiency>(entity =>
        {
            entity.ToTable("device_deficiencies", AllocateSchemaName);
            ConfigureAuditMetadata(entity);
            entity.Property(e => e.StudyCode).HasMaxLength(128).IsRequired();
            entity.Property(e => e.SiteCode).HasMaxLength(128).IsRequired();
            entity.Property(e => e.SubjectCode).HasMaxLength(128);
            entity.Property(e => e.DeviceInventoryId).HasMaxLength(128);
            entity.Property(e => e.UdiDi).HasMaxLength(128).IsRequired();
            entity.Property(e => e.LotNumber).HasMaxLength(128).IsRequired();
            entity.Property(e => e.SerialNumber).HasMaxLength(128);
            entity.Property(e => e.DeviceName).HasMaxLength(256).IsRequired();
            entity.Property(e => e.DeficiencyType).HasMaxLength(64).IsRequired();
            entity.Property(e => e.DeficiencyDescription).HasMaxLength(4096).IsRequired();
            entity.Property(e => e.HealthImpact).HasMaxLength(64).IsRequired();
            entity.Property(e => e.ActionTakenDevice).HasMaxLength(64).IsRequired();
            entity.Property(e => e.ReturnTrackingNumber).HasMaxLength(128);
            entity.Property(e => e.RootCauseAnalysis).HasMaxLength(2048);
            entity.Property(e => e.SponsorEvaluation).HasMaxLength(2048);
            entity.Property(e => e.QuarantineScope).HasMaxLength(64).IsRequired();
            entity.Property(e => e.SafetyCaseCode).HasMaxLength(128);
            entity.Property(e => e.SafetyClassification).HasMaxLength(128);
            entity.Property(e => e.InvestigationStatus).HasMaxLength(64).IsRequired();
            entity.HasIndex(e => new { e.TenantId, e.StudyCode, e.SiteCode });
            entity.HasIndex(e => e.SafetyCaseCode);
        });

        modelBuilder.Entity<AllocateDeviceQuarantineRecord>(entity =>
        {
            entity.ToTable("device_quarantine_records", AllocateSchemaName);
            ConfigureAuditMetadata(entity);
            entity.Property(e => e.StudyCode).HasMaxLength(128).IsRequired();
            entity.Property(e => e.SiteCode).HasMaxLength(128).IsRequired();
            entity.Property(e => e.DeficiencyId).HasMaxLength(128);
            entity.Property(e => e.DeviceInventoryId).HasMaxLength(128);
            entity.Property(e => e.Scope).HasMaxLength(64).IsRequired();
            entity.Property(e => e.LotNumber).HasMaxLength(128);
            entity.Property(e => e.SerialNumber).HasMaxLength(128);
            entity.Property(e => e.Reason).HasMaxLength(2048).IsRequired();
            entity.Property(e => e.Status).HasMaxLength(64).IsRequired();
            entity.Property(e => e.QuarantinedBy).HasMaxLength(128).IsRequired();
            entity.Property(e => e.ReleasedBy).HasMaxLength(128);
            entity.Property(e => e.ReleaseJustification).HasMaxLength(2048);
            entity.HasIndex(e => new { e.TenantId, e.StudyCode, e.Status });
            entity.HasIndex(e => e.DeviceInventoryId);
        });
    }
}
