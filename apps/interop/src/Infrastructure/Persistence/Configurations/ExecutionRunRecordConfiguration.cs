using Cadence.Apps.Interop.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Apps.Interop.Infrastructure.Persistence.Configurations;

public class ExecutionRunRecordConfiguration : IEntityTypeConfiguration<ExecutionRunRecord>
{
    public void Configure(EntityTypeBuilder<ExecutionRunRecord> builder)
    {
        builder.ToTable("sce_execution_runs");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasMaxLength(36);
        builder.Property(x => x.RunId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.RunId).IsUnique();
        builder.Property(x => x.StudyId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.StudyId);
        builder.Property(x => x.ProgramId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.ProgramId);
        builder.Property(x => x.SnapshotId).HasMaxLength(255).IsRequired();
        builder.HasIndex(x => x.SnapshotId);
        builder.Property(x => x.Language).HasMaxLength(50).IsRequired();
        builder.Property(x => x.ScriptCodeDigest).HasMaxLength(64).IsRequired();
        builder.Property(x => x.LockfileDigest).HasMaxLength(64).IsRequired();
        builder.Property(x => x.ContainerImageDigest).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Status).HasMaxLength(50).IsRequired();
        builder.Property(x => x.OutputArtifactsJson).HasColumnType("jsonb");
        builder.Property(x => x.SignatureBlockJson).HasColumnType("jsonb");
        builder.Property(x => x.ManifestSha256Seal).HasMaxLength(64).IsRequired();
        builder.Property(x => x.ExecutedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ReasonForChange).HasMaxLength(1000).IsRequired();
    }
}
