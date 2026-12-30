using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Persistence.Commands;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Kernel.Persistence.Configurations;

internal sealed class ProvenanceActivityConfiguration : IEntityTypeConfiguration<ProvenanceActivityRecord>
{
    public void Configure(EntityTypeBuilder<ProvenanceActivityRecord> builder)
    {
        builder.ToTable("provenance_activities");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.CommandType).HasMaxLength(200).IsRequired();
        builder.Property(x => x.ActorId).HasMaxLength(256).IsRequired();
        builder.Property(x => x.ActorKind).HasConversion<string>().HasMaxLength(32);
        builder.Property(x => x.RequestedBy).HasMaxLength(256);
        builder.Property(x => x.DelegatedClientId).HasMaxLength(256);
        builder.Property(x => x.OccurredValid);
        builder.Property(x => x.ReasonForChange).HasMaxLength(2000).IsRequired();
        builder.Property(x => x.IdempotencyKey).HasMaxLength(200).IsRequired();
        builder.Property(x => x.Outcome).HasMaxLength(32).IsRequired();
        builder.Property(x => x.AggregateType).HasMaxLength(200);
        builder.Property(x => x.AggregateId).HasMaxLength(200);
        builder.Property(x => x.AggregateVersion);
        builder.Property(x => x.Authorization).HasColumnType("jsonb");
        builder.HasIndex(x => new { x.TenantId, x.RecordedAt });
        builder.HasIndex(x => new { x.TenantId, x.ProposalId }).HasFilter("proposal_id IS NOT NULL");
        builder.HasIndex(x => x.CorrelationId);
    }
}

internal sealed class DomainEventConfiguration : IEntityTypeConfiguration<DomainEventRecord>
{
    public void Configure(EntityTypeBuilder<DomainEventRecord> builder)
    {
        builder.ToTable("domain_events");
        builder.HasKey(x => x.EventId);
        builder.Property(x => x.Type).HasMaxLength(200).IsRequired();
        builder.Property(x => x.ActorId).HasMaxLength(256).IsRequired();
        builder.Property(x => x.Payload).HasColumnType("jsonb").IsRequired();
        builder.HasIndex(x => new { x.TenantId, x.Recorded });
        builder.HasIndex(x => x.ActivityId);
    }
}

internal sealed class AuditEntryConfiguration : IEntityTypeConfiguration<AuditEntryRecord>
{
    public void Configure(EntityTypeBuilder<AuditEntryRecord> builder)
    {
        builder.ToTable("audit_entries");
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.TenantId, x.Sequence }).IsUnique();
        builder.Property(x => x.OccurredValid);
        builder.Property(x => x.ActorId).HasMaxLength(256).IsRequired();
        builder.Property(x => x.DelegatedClientId).HasMaxLength(256);
        builder.Property(x => x.Action).HasMaxLength(64).IsRequired();
        builder.Property(x => x.Outcome).HasMaxLength(32).IsRequired().HasDefaultValue("Committed");
        builder.Property(x => x.AggregateType).HasMaxLength(200);
        builder.Property(x => x.AggregateId).HasMaxLength(200);
        builder.Property(x => x.ReasonForChange).HasMaxLength(2000).IsRequired();

        // text, not jsonb: the hash covers these exact bytes, and jsonb would re-normalise them.
        builder.Property(x => x.Changes).HasColumnType("text").IsRequired();
        builder.Property(x => x.PredecessorHash).HasMaxLength(64).IsRequired();
        builder.Property(x => x.HashVersion).HasMaxLength(64).IsRequired().HasDefaultValue(KernelAuditHash.EnvelopeV1);
        builder.Property(x => x.Hash).HasMaxLength(64).IsRequired();
        builder.HasIndex(x => x.ActivityId);
        builder.HasIndex(x => new { x.TenantId, x.RecordedAt, x.Sequence });
        builder.HasIndex(x => new { x.TenantId, x.AggregateType, x.AggregateId, x.Sequence });
    }
}

internal sealed class AuditChainHeadConfiguration : IEntityTypeConfiguration<AuditChainHead>
{
    public void Configure(EntityTypeBuilder<AuditChainHead> builder)
    {
        builder.ToTable("audit_chain_heads");
        builder.HasKey(x => x.TenantId);
        builder.Property(x => x.LastHash).HasMaxLength(64).IsRequired();
    }
}

internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessageRecord>
{
    public void Configure(EntityTypeBuilder<OutboxMessageRecord> builder)
    {
        builder.ToTable("outbox_messages");
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => x.EventId).IsUnique();
        builder.Property(x => x.StreamKey).HasMaxLength(256).IsRequired().HasDefaultValue(string.Empty);
        builder.Property(x => x.Type).HasMaxLength(200).IsRequired();
        builder.Property(x => x.Envelope).HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.LastError).HasMaxLength(2000);
        builder.Property(x => x.TraceParent).HasMaxLength(128);
        builder.Property(x => x.TraceState).HasMaxLength(512);
        builder.HasIndex(x => x.EnqueuedAt).HasFilter("dispatched_at IS NULL");

        // Serves the relay's per-tenant and per-stream ordering checks over undelivered messages.
        builder.HasIndex(x => new { x.TenantId, x.EnqueuedAt }).HasFilter("dispatched_at IS NULL");
        builder.HasIndex(x => new { x.TenantId, x.StreamKey, x.EnqueuedAt }).HasFilter("dispatched_at IS NULL");

        // Serves activity-stream projection look-back scans and historical rebuild cursor advancement (ADR-2485).
        // Built CONCURRENTLY so clinical command transactions appending to outbox_messages are not blocked.
        builder.HasIndex(x => new { x.TenantId, x.EnqueuedAt, x.Id }).IsCreatedConcurrently();
    }
}

internal sealed class OutboxQuarantineMessageConfiguration : IEntityTypeConfiguration<OutboxQuarantineMessageRecord>
{
    public void Configure(EntityTypeBuilder<OutboxQuarantineMessageRecord> builder)
    {
        builder.ToTable("outbox_quarantine_messages");
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.TenantId, x.OutboxMessageId }).IsUnique().HasFilter("requeued_at IS NULL");
        builder.HasIndex(x => new { x.TenantId, x.StreamKey, x.QuarantinedAt });
        builder.Property(x => x.StreamKey).HasMaxLength(256).IsRequired();
        builder.Property(x => x.Type).HasMaxLength(200).IsRequired();
        builder.Property(x => x.Envelope).HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.Reason).HasMaxLength(128).IsRequired();
        builder.Property(x => x.LastError).HasMaxLength(2000);
        builder.Property(x => x.RequeuedBy).HasMaxLength(256);
        builder.Property(x => x.RequeueReason).HasMaxLength(1000);
        builder.Property(x => x.TraceParent).HasMaxLength(128);
        builder.Property(x => x.TraceState).HasMaxLength(512);
    }
}

internal sealed class LockCertificateConfiguration : IEntityTypeConfiguration<LockCertificateEntityRecord>
{
    public void Configure(EntityTypeBuilder<LockCertificateEntityRecord> builder)
    {
        builder.ToTable("lock_certificates");
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.TenantId, x.CertificateId }).IsUnique();
        builder.HasIndex(x => new { x.TenantId, x.LockId }).IsUnique();
        builder.HasIndex(x => new { x.TenantId, x.StudyId, x.IssuedAt });
        builder.Property(x => x.CertificateId).HasMaxLength(128).IsRequired();
        builder.Property(x => x.StudyCode).HasMaxLength(128).IsRequired();
        builder.Property(x => x.Milestone).HasMaxLength(64).IsRequired();
        builder.Property(x => x.SignedBy).HasMaxLength(256).IsRequired();
        builder.Property(x => x.KeyId).HasMaxLength(128).IsRequired();
        builder.Property(x => x.Algorithm).HasMaxLength(64).IsRequired();
        builder.Property(x => x.PayloadSha256).HasMaxLength(64).IsRequired();
        builder.Property(x => x.FingerprintSha256).HasMaxLength(64).IsRequired();
        builder.Property(x => x.SignatureBase64).HasMaxLength(2048).IsRequired();
        builder.Property(x => x.CertificateJson).HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.RevokedBy).HasMaxLength(256);
    }
}

internal sealed class AuditChainSealConfiguration : IEntityTypeConfiguration<AuditChainSeal>
{
    public void Configure(EntityTypeBuilder<AuditChainSeal> builder)
    {
        builder.ToTable("audit_chain_seals");
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.TenantId, x.ChainId, x.Sequence }).IsUnique();
        builder.Property(x => x.Hash).HasMaxLength(64).IsRequired();
        builder.Property(x => x.SealedBy).HasMaxLength(256).IsRequired();
        builder.Property(x => x.ChainId).HasColumnName("chain_id").HasMaxLength(128).IsRequired();
        builder.Property(x => x.CutoffAtUtc).HasColumnName("cutoff_at_utc");
        builder.Property(x => x.KeyId).HasColumnName("key_id").HasMaxLength(128);
        builder.Property(x => x.Algorithm).HasColumnName("algorithm").HasMaxLength(64);
        builder.Property(x => x.EnvelopeVersion).HasColumnName("envelope_version").HasMaxLength(64);
        builder.Property(x => x.SignatureBase64).HasColumnName("signature_base64").HasMaxLength(2048);
    }
}

internal sealed class IdempotencyRecordConfiguration : IEntityTypeConfiguration<IdempotencyRecord>
{
    public void Configure(EntityTypeBuilder<IdempotencyRecord> builder)
    {
        builder.ToTable("idempotency_records");
        builder.HasKey(x => new { x.TenantId, x.SponsorId, x.StudyId, x.DelegatedClientId, x.CommandType, x.IdempotencyKey });
        builder.Property(x => x.SponsorId).ValueGeneratedNever().HasDefaultValue(Guid.Empty);
        builder.Property(x => x.StudyId).ValueGeneratedNever().HasDefaultValue(Guid.Empty);
        builder.Property(x => x.DelegatedClientId).HasMaxLength(256).ValueGeneratedNever().HasDefaultValue(string.Empty).IsRequired();
        builder.Property(x => x.IdempotencyKey).HasMaxLength(200);
        builder.Property(x => x.CommandType).HasMaxLength(200).IsRequired();
        builder.Property(x => x.RequestHash).HasMaxLength(64).IsRequired();
        builder.Property(x => x.DigestVersion).HasDefaultValue(IdempotencyDigestVersions.LegacyV0);
        builder.Property(x => x.ResultJson).HasColumnType("text").IsRequired();
    }
}

internal sealed class BiostatExportAuditLogConfiguration : IEntityTypeConfiguration<BiostatExportAuditLog>
{
    public void Configure(EntityTypeBuilder<BiostatExportAuditLog> builder)
    {
        builder.ToTable("biostat_export_audit_logs");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.UserId).HasMaxLength(256).IsRequired();
        builder.Property(x => x.Action).HasMaxLength(64).IsRequired();
        builder.Property(x => x.Outcome).HasMaxLength(32).IsRequired();
        builder.Property(x => x.Format).HasMaxLength(64).IsRequired();
        builder.Property(x => x.LockFilter).HasMaxLength(64);
        builder.Property(x => x.DetailsJson).HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.Sha256Hash).HasMaxLength(64).IsRequired();
        builder.HasIndex(x => new { x.TenantId, x.StudyId, x.Timestamp });
        builder.HasIndex(x => new { x.TenantId, x.Timestamp });
        builder.HasIndex(x => x.ActivityId);
    }
}

internal sealed class RecoveryEpochConfiguration : IEntityTypeConfiguration<RecoveryEpochRecord>
{
    public void Configure(EntityTypeBuilder<RecoveryEpochRecord> builder)
    {
        builder.ToTable("recovery_epochs");
        builder.HasKey(x => x.EpochNumber);
        builder.Property(x => x.EpochNumber).ValueGeneratedNever();
        builder.Property(x => x.CandidateDigest).HasMaxLength(128).IsRequired();
        builder.Property(x => x.ActivatedBy).HasMaxLength(256).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(2000).IsRequired();
        builder.HasIndex(x => x.BackupId);
        builder.HasIndex(x => x.CertificateId).IsUnique();
    }
}

internal sealed class ProductWriteReceiptConfiguration : IEntityTypeConfiguration<ProductWriteReceiptRecord>
{
    public void Configure(EntityTypeBuilder<ProductWriteReceiptRecord> builder)
    {
        builder.ToTable("product_write_receipts");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.SchemaName).HasMaxLength(64).IsRequired();
        builder.Property(x => x.EntityName).HasMaxLength(256).IsRequired();
        builder.Property(x => x.EntityId).HasMaxLength(256).IsRequired();
        builder.Property(x => x.Action).HasMaxLength(64).IsRequired();
        builder.Property(x => x.BlockHash).HasMaxLength(64).IsRequired();
        builder.HasIndex(x => new { x.TenantId, x.SchemaName, x.EntityName, x.EntityId, x.VersionIndex, x.BlockHash })
            .IsUnique()
            .HasDatabaseName("UX_product_write_receipts_natural_key");
        builder.HasIndex(x => new { x.TenantId, x.RecordedAtUtc, x.SchemaName });
    }
}
