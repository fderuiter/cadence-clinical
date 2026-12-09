using Cadence.Kernel;
using Cadence.Kernel.Modules;
using Cadence.Modules.Intelligence.Grounding.PlanStore;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Modules.Intelligence.Infrastructure.Persistence;

/// <summary>Maps <see cref="AgentPlan"/> to <c>intelligence.agent_plans</c>, under forced tenant Row-Level Security.</summary>
internal sealed class AgentPlanConfiguration : IEntityTypeConfiguration<AgentPlan>
{
    /// <summary>The stored plans' table.</summary>
    public const string Table = "agent_plans";

    public void Configure(EntityTypeBuilder<AgentPlan> plan)
    {
        plan.ToTable(Table);
        plan.HasKey(p => p.Id);
        plan.Ignore(p => p.ArtifactVersionId);
        plan.Property(p => p.Id).HasColumnName("artifact_version_id").ValueGeneratedNever();
        plan.Property(p => p.TenantId).HasColumnName("tenant_id").HasConversion(t => t.Value, v => new TenantId(v));
        plan.Property(p => p.StudyId).HasColumnName("study_id").HasConversion(s => s.Value, v => StudyId.FromGuid(v));
        plan.Property(p => p.RunId).HasColumnName("run_id");

        // bytea, never text or jsonb: the bytes must read back exactly as they were hashed.
        plan.Property(p => p.Content).HasColumnName("content").HasColumnType("bytea").IsRequired();
        plan.Property(p => p.SizeBytes).HasColumnName("size_bytes");
        plan.Property(p => p.ContentHash).HasColumnName("content_hash").HasMaxLength(Cadence.Kernel.Trust.ContentHash.Length).IsRequired();
        plan.Property(p => p.MediaType).HasColumnName("media_type").HasMaxLength(255).IsRequired();
        plan.Property(p => p.StoredAt).HasColumnName("stored_at");
        plan.HasCommandAuditColumns();
        plan.Property(p => p.CreatedAt).HasColumnName("created_at");
        plan.Property(p => p.CreatedBy).HasColumnName("created_by");
        plan.Property(p => p.ReasonForChange).HasColumnName("reason_for_change");
        plan.Property(p => p.VersionIndex).HasColumnName("version_index");
        plan.HasIndex(p => new { p.TenantId, p.StudyId, p.StoredAt }).HasDatabaseName("ix_agent_plans_study");
        plan.HasIndex(p => new { p.TenantId, p.RunId }).HasDatabaseName("ix_agent_plans_run");
    }
}
