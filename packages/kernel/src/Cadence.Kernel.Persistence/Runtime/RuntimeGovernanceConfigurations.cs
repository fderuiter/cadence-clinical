using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Kernel.Persistence.Runtime;

internal sealed class ConfigurationRevisionConfiguration : IEntityTypeConfiguration<ConfigurationRevisionEntityRecord>
{
    public void Configure(EntityTypeBuilder<ConfigurationRevisionEntityRecord> builder)
    {
        builder.ToTable("configuration_revisions");
        builder.HasKey(x => x.RecordId);
        builder.Property(x => x.Sequence).HasColumnName("sequence").ValueGeneratedOnAdd();
        builder.Property(x => x.RecordId).HasColumnName("record_id").ValueGeneratedNever();
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.RevisionId).HasColumnName("revision_id").HasMaxLength(128).IsRequired();
        builder.Property(x => x.EnvironmentName).HasColumnName("environment_name").HasMaxLength(64).IsRequired();
        builder.Property(x => x.SchemaVersion).HasColumnName("schema_version").HasMaxLength(64).IsRequired();
        builder.Property(x => x.ContentSha256).HasColumnName("content_sha256").HasMaxLength(128).IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(64).IsRequired();
        builder.Property(x => x.PreviousRecordId).HasColumnName("previous_record_id");
        builder.Property(x => x.PreviousRevisionId).HasColumnName("previous_revision_id").HasMaxLength(128);
        builder.Property(x => x.ActorId).HasColumnName("actor_id").HasMaxLength(256).IsRequired();
        builder.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(2000).IsRequired();
        builder.Property(x => x.RecordedAtUtc).HasColumnName("recorded_at_utc").IsRequired();

        builder.HasIndex(x => new { x.TenantId, x.EnvironmentName, x.Sequence });
        builder.HasIndex(x => new { x.TenantId, x.EnvironmentName, x.Status, x.Sequence });
        builder.HasIndex(x => new { x.TenantId, x.EnvironmentName })
            .HasDatabaseName("UX_configuration_revisions_activated_root")
            .IsUnique()
            .HasFilter("status = 'Activated' AND previous_record_id IS NULL");
        builder.HasIndex(x => new { x.TenantId, x.EnvironmentName, x.PreviousRecordId })
            .HasDatabaseName("UX_configuration_revisions_activated_predecessor")
            .IsUnique()
            .HasFilter("status = 'Activated' AND previous_record_id IS NOT NULL");
    }
}

internal sealed class ReleasePromotionConfiguration : IEntityTypeConfiguration<ReleasePromotionEntityRecord>
{
    public void Configure(EntityTypeBuilder<ReleasePromotionEntityRecord> builder)
    {
        builder.ToTable("release_promotions");
        builder.HasKey(x => x.PromotionId);
        builder.Property(x => x.PromotionId).HasColumnName("promotion_id").ValueGeneratedNever();
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.ReleaseTag).HasColumnName("release_tag").HasMaxLength(64).IsRequired();
        builder.Property(x => x.ImageDigestSha256).HasColumnName("image_digest_sha256").HasMaxLength(128).IsRequired();
        builder.Property(x => x.ConfigRevisionId).HasColumnName("config_revision_id").HasMaxLength(128).IsRequired();
        builder.Property(x => x.ConfigRevisionSha256).HasColumnName("config_revision_sha256").HasMaxLength(128).IsRequired();
        builder.Property(x => x.TargetEnvironment).HasColumnName("target_environment").HasMaxLength(64).IsRequired();
        builder.Property(x => x.MinCompatibleReaderVersion).HasColumnName("min_compatible_reader_version").HasMaxLength(64).IsRequired();
        builder.Property(x => x.MaxWriterVersion).HasColumnName("max_writer_version").HasMaxLength(64).IsRequired();
        builder.Property(x => x.AcceptedStateFormat).HasColumnName("accepted_state_format").HasMaxLength(128).IsRequired();
        builder.Property(x => x.QualificationId).HasColumnName("qualification_id").HasMaxLength(128).IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(64).IsRequired();
        builder.Property(x => x.ActorId).HasColumnName("actor_id").HasMaxLength(256).IsRequired();
        builder.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(2000).IsRequired();
        builder.Property(x => x.RecordedAtUtc).HasColumnName("recorded_at_utc").IsRequired();

        builder.HasIndex(x => new { x.TenantId, x.TargetEnvironment, x.RecordedAtUtc });
        builder.HasIndex(x => new { x.TenantId, x.TargetEnvironment, x.Status, x.RecordedAtUtc });
    }
}

internal sealed class OperationalIncidentConfiguration : IEntityTypeConfiguration<OperationalIncidentEntityRecord>
{
    public void Configure(EntityTypeBuilder<OperationalIncidentEntityRecord> builder)
    {
        builder.ToTable("operational_incidents");
        builder.HasKey(x => x.IncidentId);
        builder.Property(x => x.IncidentId).HasColumnName("incident_id").ValueGeneratedNever();
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.CorrelationId).HasColumnName("correlation_id").HasMaxLength(128).IsRequired();
        builder.Property(x => x.AffectedFamily).HasColumnName("affected_family").HasMaxLength(64).IsRequired();
        builder.Property(x => x.Severity).HasColumnName("severity").HasMaxLength(32).IsRequired();
        builder.Property(x => x.Category).HasColumnName("category").HasMaxLength(128).IsRequired();
        builder.Property(x => x.Summary).HasColumnName("summary").HasMaxLength(1000).IsRequired();
        builder.Property(x => x.ScopeKey).HasColumnName("scope_key").HasMaxLength(256);
        builder.Property(x => x.OccurredAtUtc).HasColumnName("occurred_at_utc").IsRequired();
        builder.Property(x => x.ResolvedAtUtc).HasColumnName("resolved_at_utc");

        builder.HasIndex(x => new { x.TenantId, x.OccurredAtUtc });
        builder.HasIndex(x => new { x.TenantId, x.AffectedFamily, x.OccurredAtUtc });
        builder.HasIndex(x => new { x.TenantId, x.ScopeKey, x.OccurredAtUtc });
    }
}

internal sealed class OperationFamilyLatchEventConfiguration : IEntityTypeConfiguration<OperationFamilyLatchEventRecord>
{
    public void Configure(EntityTypeBuilder<OperationFamilyLatchEventRecord> builder)
    {
        builder.ToTable("operation_family_latch_events");
        builder.HasKey(x => x.Sequence);
        builder.Property(x => x.Sequence).HasColumnName("sequence").ValueGeneratedOnAdd();
        builder.Property(x => x.Family).HasColumnName("family").HasMaxLength(64).IsRequired();
        builder.Property(x => x.RequiresRequalification).HasColumnName("requires_requalification").IsRequired();
        builder.Property(x => x.ActorId).HasColumnName("actor_id").HasMaxLength(256).IsRequired();
        builder.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(2000).IsRequired();
        builder.Property(x => x.SourceHost).HasColumnName("source_host").HasMaxLength(128).IsRequired();
        builder.Property(x => x.RecordedAtUtc).HasColumnName("recorded_at_utc").IsRequired();

        builder.HasIndex(x => new { x.Family, x.Sequence });
    }
}
