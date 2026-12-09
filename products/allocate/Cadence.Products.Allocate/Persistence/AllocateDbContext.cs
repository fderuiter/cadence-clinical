using System;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Allocate.Persistence;

/// <summary>
/// Isolated EF Core <see cref="DbContext"/> for Cadence Allocate owning PostgreSQL schema <c>allocate</c>.
/// </summary>
public sealed partial class AllocateDbContext(DbContextOptions<AllocateDbContext> options)
    : GxPModuleDbContext(options, AllocateSchemaName)
{
    public const string AllocateSchemaName = "allocate";

    private static readonly ClinicalTenantIdConverter TenantConverter = new();
    private static readonly ClinicalStudyIdConverter StudyConverter = new();
    private static readonly ClinicalSiteIdConverter SiteConverter = new();
    private static readonly ClinicalParticipantIdConverter ParticipantConverter = new();

    public DbSet<AllocateRandomizationScheme> RandomizationSchemes => Set<AllocateRandomizationScheme>();

    public DbSet<AllocateTreatmentArm> TreatmentArms => Set<AllocateTreatmentArm>();

    public DbSet<AllocateRandomizationAllocation> RandomizationAllocations => Set<AllocateRandomizationAllocation>();

    public DbSet<AllocateUnblindingEvent> UnblindingEvents => Set<AllocateUnblindingEvent>();

    public DbSet<AllocateUnblindingAttempt> UnblindingAttempts => Set<AllocateUnblindingAttempt>();

    public DbSet<AllocateUnblindingNotification> UnblindingNotifications => Set<AllocateUnblindingNotification>();

    public DbSet<AllocateSupplyKit> SupplyKits => Set<AllocateSupplyKit>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<AllocateRandomizationScheme>(entity =>
        {
            entity.ToTable("allocate_randomization_schemes", AllocateSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.SchemeCode).HasMaxLength(128).IsRequired();
            entity.Property(e => e.AuditBlockHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.SchemeCode }).IsUnique();
        });

        modelBuilder.Entity<AllocateTreatmentArm>(entity =>
        {
            entity.ToTable("allocate_treatment_arms", AllocateSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.SchemeId).HasColumnName("scheme_id").HasColumnType("uuid").IsRequired();
            entity.Property(e => e.ArmCode).HasMaxLength(512).IsRequired();
            entity.Property(e => e.ArmLabel).HasMaxLength(1024).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasOne(e => e.Scheme)
                .WithMany()
                .HasForeignKey(e => e.SchemeId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => new { e.TenantId, e.SchemeId, e.ArmCode }).IsUnique();
        });

        modelBuilder.Entity<AllocateRandomizationAllocation>(entity =>
        {
            entity.ToTable("allocate_randomization_allocations", AllocateSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.SchemeId).HasColumnName("scheme_id").HasColumnType("uuid").IsRequired();
            entity.Property(e => e.TreatmentArmId).HasColumnName("treatment_arm_id").HasColumnType("uuid").IsRequired();
            entity.Property(e => e.ArmCiphertext).HasMaxLength(2048).IsRequired();
            entity.Property(e => e.ParticipantKey).HasColumnName("participant_key").HasColumnType("uuid").HasConversion(ParticipantConverter).IsRequired();
            entity.Property(e => e.StratumKey).HasMaxLength(128).IsRequired();
            entity.Property(e => e.KitReference).HasMaxLength(128).IsRequired();
            entity.Property(e => e.AuditBlockHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasOne(e => e.Scheme)
                .WithMany()
                .HasForeignKey(e => e.SchemeId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.TreatmentArm)
                .WithMany()
                .HasForeignKey(e => e.TreatmentArmId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.ParticipantKey }).IsUnique();
        });

        modelBuilder.Entity<AllocateUnblindingEvent>(entity =>
        {
            entity.ToTable("allocate_unblinding_events", AllocateSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.AllocationId).HasColumnName("allocation_id").HasColumnType("uuid").IsRequired();
            entity.Property(e => e.ParticipantKey).HasColumnName("participant_key").HasColumnType("uuid").HasConversion(ParticipantConverter).IsRequired();
            entity.Property(e => e.SubjectCode).HasMaxLength(255).IsRequired();
            entity.Property(e => e.SignerDisplayName).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ClinicalJustification).HasMaxLength(1024).IsRequired();
            entity.Property(e => e.PolicyVersion).HasMaxLength(128).IsRequired();
            entity.Property(e => e.ApprovalsSummary).HasMaxLength(512).IsRequired();
            entity.Property(e => e.SignatureReceiptId).HasMaxLength(128).IsRequired();
            entity.Property(e => e.SignatureHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.AuditBlockHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.AllocationId, e.UnblindedAtUtc });
        });

        modelBuilder.Entity<AllocateUnblindingAttempt>(entity =>
        {
            entity.ToTable("allocate_unblinding_attempts", AllocateSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.AllocationId).HasColumnName("allocation_id").HasColumnType("uuid");
            entity.Property(e => e.ActorId).HasMaxLength(256).IsRequired();
            entity.Property(e => e.Outcome).HasMaxLength(64).IsRequired();
            entity.Property(e => e.FailureDetail).HasMaxLength(512).IsRequired();
            entity.Property(e => e.StepUpTokenHash).HasMaxLength(128);
            entity.Property(e => e.FailureCode).HasMaxLength(128).IsRequired();
            entity.Property(e => e.AttestationTokenHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.ClinicalJustification).HasMaxLength(1024).IsRequired();
            entity.Property(e => e.PolicyVersion).HasMaxLength(128).IsRequired();
            entity.Property(e => e.AuditBlockHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.AttemptedAtUtc });
            entity.HasIndex(e => new { e.TenantId, e.AllocationId, e.AttemptedAtUtc });
        });

        modelBuilder.Entity<AllocateUnblindingNotification>(entity =>
        {
            entity.ToTable("allocate_unblinding_notifications", AllocateSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.UnblindingEventId).HasColumnName("unblinding_event_id").HasColumnType("uuid").IsRequired();
            entity.Property(e => e.OpaqueReference).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Status).HasMaxLength(32).IsRequired();
            entity.Property(e => e.LastDeliveryAttemptId).HasColumnName("last_delivery_attempt_id").HasColumnType("uuid");
            entity.Property(e => e.LastError).HasMaxLength(512);
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasOne(e => e.UnblindingEvent)
                .WithMany()
                .HasForeignKey(e => e.UnblindingEventId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => new { e.TenantId, e.UnblindingEventId }).IsUnique();
            entity.HasIndex(e => new { e.TenantId, e.Status, e.DueByUtc });
        });

        modelBuilder.Entity<AllocateSupplyKit>(entity =>
        {
            entity.ToTable("allocate_supply_kits", AllocateSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.SiteKey).HasColumnName("site_key").HasColumnType("uuid").HasConversion(SiteConverter).IsRequired();
            entity.Property(e => e.KitReference).HasMaxLength(128).IsRequired();
            entity.Property(e => e.LotNumber).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Status).HasMaxLength(32).IsRequired();
            entity.Property(e => e.DispensedToParticipantKey).HasColumnName("dispensed_to_participant_key").HasColumnType("uuid").HasConversion(ParticipantConverter);
            entity.Property(e => e.AuditBlockHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.KitReference }).IsUnique();
        });

        modelBuilder.ConfigureGxPProductSignatureTokens();
        ConfigureGovernanceAndRtsmEntities(modelBuilder);
        ConfigureDevicesAndCgtEntities(modelBuilder);
        base.OnModelCreating(modelBuilder);
    }
}
