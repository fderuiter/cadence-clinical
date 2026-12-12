using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Kernel.Persistence.Governance;

internal sealed class LegalHoldEventConfiguration : IEntityTypeConfiguration<LegalHoldEventRecord>
{
    public void Configure(EntityTypeBuilder<LegalHoldEventRecord> builder)
    {
        builder.ToTable("legal_holds");
        builder.HasKey(x => x.EventId);
        builder.Property(x => x.EventId).HasColumnName("event_id").ValueGeneratedNever();
        builder.Property(x => x.HoldId).HasColumnName("hold_id").IsRequired();
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.Scope).HasColumnName("scope").HasMaxLength(32).IsRequired();
        builder.Property(x => x.ScopeKey).HasColumnName("scope_key").HasMaxLength(256).IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(32).IsRequired();
        builder.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(2000).IsRequired();
        builder.Property(x => x.ActorId).HasColumnName("actor_id").HasMaxLength(256).IsRequired();
        builder.Property(x => x.RecordedAtUtc).HasColumnName("recorded_at_utc").IsRequired();

        builder.HasIndex(x => new { x.TenantId, x.HoldId, x.Status }).IsUnique();
        builder.HasIndex(x => new { x.TenantId, x.Scope, x.ScopeKey });
        builder.HasIndex(x => new { x.TenantId, x.RecordedAtUtc });
    }
}

internal sealed class DispositionDecisionConfiguration : IEntityTypeConfiguration<DispositionDecisionEntityRecord>
{
    public void Configure(EntityTypeBuilder<DispositionDecisionEntityRecord> builder)
    {
        builder.ToTable("disposition_decisions");
        builder.HasKey(x => x.DecisionId);
        builder.Property(x => x.DecisionId).HasColumnName("decision_id").ValueGeneratedNever();
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.Scope).HasColumnName("scope").HasMaxLength(32).IsRequired();
        builder.Property(x => x.ScopeKey).HasColumnName("scope_key").HasMaxLength(256).IsRequired();
        builder.Property(x => x.RecordClass).HasColumnName("record_class").HasMaxLength(128).IsRequired();
        builder.Property(x => x.Operation).HasColumnName("operation").HasMaxLength(128).IsRequired();
        builder.Property(x => x.Decision).HasColumnName("decision").HasMaxLength(32).IsRequired();
        builder.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(2000).IsRequired();
        builder.Property(x => x.ActorId).HasColumnName("actor_id").HasMaxLength(256).IsRequired();
        builder.Property(x => x.DecidedAtUtc).HasColumnName("decided_at_utc").IsRequired();
        builder.Property(x => x.HoldSummaryJson).HasColumnName("hold_summary_json").HasColumnType("jsonb");

        builder.HasIndex(x => new { x.TenantId, x.DecidedAtUtc });
        builder.HasIndex(x => new { x.TenantId, x.RecordClass, x.ScopeKey });
    }
}
