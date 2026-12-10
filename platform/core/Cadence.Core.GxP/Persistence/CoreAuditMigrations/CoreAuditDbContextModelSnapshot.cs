using System;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

namespace Cadence.Core.GxP.Persistence.CoreAuditMigrations;

[DbContext(typeof(CoreAuditDbContext))]
internal sealed class CoreAuditDbContextModelSnapshot : ModelSnapshot
{
    protected override void BuildModel(ModelBuilder modelBuilder)
    {
        modelBuilder
            .HasDefaultSchema("core")
            .HasAnnotation("ProductVersion", "11.0.0")
            .HasAnnotation("Relational:MaxIdentifierLength", 63);

        NpgsqlModelBuilderExtensions.UseIdentityByDefaultColumns(modelBuilder);

        modelBuilder.Entity("Cadence.Core.Domain.Audit.AuditLogEntry", b =>
        {
            b.Property<Guid>("Id")
                .ValueGeneratedOnAdd()
                .HasColumnType("uuid");

            b.Property<string>("Action")
                .IsRequired()
                .HasColumnType("text");

            b.Property<string>("BlockHash")
                .IsRequired()
                .HasColumnType("text");

            b.Property<string>("ChangesJson")
                .HasColumnType("text");

            b.Property<string>("EntityId")
                .IsRequired()
                .HasColumnType("text");

            b.Property<string>("EntityName")
                .IsRequired()
                .HasColumnType("text");

            b.Property<string>("PredecessorHash")
                .IsRequired()
                .HasColumnType("text");

            b.Property<string>("ReasonForChange")
                .IsRequired()
                .HasColumnType("text");

            b.Property<Guid>("TenantId")
                .HasColumnType("uuid")
                .HasColumnName("tenant_id");

            b.Property<DateTime>("Timestamp")
                .HasColumnType("timestamp with time zone");

            b.Property<string>("UserId")
                .IsRequired()
                .HasColumnType("text");

            b.Property<long>("VersionIndex")
                .HasColumnType("bigint");

            b.HasKey("Id");

            b.HasIndex("TenantId");

            b.HasIndex("TenantId", "EntityName", "PredecessorHash")
                .IsUnique()
                .HasDatabaseName("UX_audit_log_entries_tenant_entity_predecessor");

            b.ToTable("audit_log_entries", "core");
        });
    }
}
