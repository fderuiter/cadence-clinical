using System;

using Cadence.Core.Domain;
using Cadence.Core.Domain.Audit;
using Cadence.Core.GxP.Identity;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Cadence.Core.GxP.Persistence;

/// <summary>
/// Durable authority grant/revocation record stored in <c>core.authority_grants</c> with forced PostgreSQL Tenant RLS
/// and 21 CFR Part 11 <see cref="IGxPAuditable"/> attribution (CORE-NFR-703).
/// </summary>
public sealed class CoreAuthorityGrantRecord : IGxPAuditable
{
    /// <summary>Unique grant record identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>Owning tenant identifier enforced by PostgreSQL Tenant RLS.</summary>
    public ClinicalTenantId TenantId { get; set; }

    /// <summary>Normalized lowercase actor identifier.</summary>
    public string ActorId { get; set; } = string.Empty;

    /// <summary>Normalized lowercase GxP capability token.</summary>
    public string Capability { get; set; } = string.Empty;

    /// <summary>Normalized lowercase scope key, or empty string for tenant-wide grants.</summary>
    public string ScopeKey { get; set; } = string.Empty;

    /// <summary>True when active/granted; false when explicitly revoked.</summary>
    public bool IsActive { get; set; }

    /// <summary>UTC timestamp of the last grant or revocation mutation.</summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }

    /// <inheritdoc />
    public DateTime CreatedAt { get; set; }

    /// <inheritdoc />
    public string CreatedBy { get; set; } = string.Empty;

    /// <inheritdoc />
    public string ReasonForChange { get; set; } = string.Empty;

    /// <inheritdoc />
    public long VersionIndex { get; set; }
}

/// <summary>
/// Durable Core participant enrollment record stored in <c>core.enrollments</c> with forced PostgreSQL Tenant RLS
/// and 21 CFR Part 11 <see cref="IGxPAuditable"/> attribution (CORE-NFR-703).
/// </summary>
public sealed class CoreEnrollmentRecord : IGxPAuditable
{
    /// <summary>Unique enrollment identifier.</summary>
    public Guid EnrollmentId { get; set; }

    /// <summary>Owning tenant identifier enforced by PostgreSQL Tenant RLS.</summary>
    public ClinicalTenantId TenantId { get; set; }

    /// <summary>Owning study identifier.</summary>
    public ClinicalStudyId StudyId { get; set; }

    /// <summary>Owning clinical site identifier.</summary>
    public ClinicalSiteId SiteId { get; set; }

    /// <summary>Pseudonymous participant identifier.</summary>
    public ClinicalParticipantId ParticipantId { get; set; }

    /// <summary>Display subject code.</summary>
    public string SubjectCode { get; set; } = string.Empty;

    /// <summary>Case-folded normalized subject code for study-scoped uniqueness.</summary>
    public string SubjectCodeNormalized { get; set; } = string.Empty;

    /// <summary>Current canonical lifecycle status name.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>Gap-free study enrollment number assigned upon entering Enrolled status.</summary>
    public int? EnrollmentNumber { get; set; }

    /// <summary>Effective UTC timestamp of the current lifecycle status.</summary>
    public DateTimeOffset StatusSinceUtc { get; set; }

    /// <summary>Merkle audit chain block hash of the latest state transition.</summary>
    public string AuditBlockHash { get; set; } = string.Empty;

    /// <inheritdoc />
    public long VersionIndex { get; set; }

    /// <inheritdoc />
    public DateTime CreatedAt { get; set; }

    /// <inheritdoc />
    public string CreatedBy { get; set; } = string.Empty;

    /// <inheritdoc />
    public string ReasonForChange { get; set; } = string.Empty;

    /// <summary>UTC creation timestamp.</summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>UTC last update timestamp.</summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// Per-study gap-free enrollment sequence counter stored in <c>core.study_enrollment_sequences</c>
/// with forced PostgreSQL Tenant RLS and <see cref="IGxPAuditable"/> attribution.
/// </summary>
public sealed class CoreStudyEnrollmentSequenceRecord : IGxPAuditable
{
    /// <summary>Owning tenant identifier enforced by PostgreSQL Tenant RLS.</summary>
    public ClinicalTenantId TenantId { get; set; }

    /// <summary>Owning study identifier.</summary>
    public ClinicalStudyId StudyId { get; set; }

    /// <summary>Last assigned sequential enrollment number for this study.</summary>
    public int LastNumber { get; set; }

    /// <inheritdoc />
    public DateTime CreatedAt { get; set; }

    /// <inheritdoc />
    public string CreatedBy { get; set; } = string.Empty;

    /// <inheritdoc />
    public string ReasonForChange { get; set; } = string.Empty;

    /// <inheritdoc />
    public long VersionIndex { get; set; }
}

/// <summary>
/// Core-owned <see cref="GxPModuleDbContext"/> holding durable Delegation of Authority grants/revocations
/// (<c>core.authority_grants</c>) and durable participant enrollments (<c>core.enrollments</c>,
/// <c>core.study_enrollment_sequences</c>) with forced PostgreSQL Tenant RLS (CORE-NFR-703).
/// </summary>
/// <param name="options">EF Core database context options.</param>
public sealed class CoreAuthorityDbContext(DbContextOptions<CoreAuthorityDbContext> options)
    : GxPModuleDbContext(options, CoreSchemaName)
{
    /// <summary>Dedicated PostgreSQL schema owning Core platform authority and enrollment records.</summary>
    public const string CoreSchemaName = CoreSignatureTokenDbContext.CoreSchemaName;

    /// <summary>Dedicated migrations history table in schema <c>core</c> avoiding collisions with signature and audit migrations.</summary>
    public const string MigrationsHistoryTableName = "__EFMigrationsHistory_CoreAuthority";

    /// <summary>Durable GxP authority grants and explicit revocations.</summary>
    public DbSet<CoreAuthorityGrantRecord> AuthorityGrants => Set<CoreAuthorityGrantRecord>();

    /// <summary>Durable Core participant enrollment lifecycle records.</summary>
    public DbSet<CoreEnrollmentRecord> Enrollments => Set<CoreEnrollmentRecord>();

    /// <summary>Gap-free study enrollment sequence counters.</summary>
    public DbSet<CoreStudyEnrollmentSequenceRecord> StudyEnrollmentSequences => Set<CoreStudyEnrollmentSequenceRecord>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<AuditLogEntry>(entity =>
        {
            entity.ToTable("authority_audit_log_entries");
            entity.HasIndex("TenantId", nameof(AuditLogEntry.EntityName), nameof(AuditLogEntry.PredecessorHash))
                .IsUnique()
                .HasDatabaseName("UX_authority_audit_log_entries_tenant_entity_predecessor");
        });

        modelBuilder.Entity<CoreAuthorityGrantRecord>(entity =>
        {
            entity.ToTable("authority_grants");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId)
                .HasColumnName("tenant_id")
                .HasColumnType("uuid")
                .HasConversion(id => id.Value, g => new ClinicalTenantId(g))
                .IsRequired();
            entity.Property(e => e.ActorId).HasColumnName("actor_id").HasMaxLength(256).IsRequired();
            entity.Property(e => e.Capability).HasColumnName("capability").HasMaxLength(256).IsRequired();
            entity.Property(e => e.ScopeKey).HasColumnName("scope_key").HasMaxLength(256).IsRequired();
            entity.Property(e => e.IsActive).HasColumnName("is_active").IsRequired();
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();
            entity.Property(e => e.CreatedAt).HasColumnName("created_at").IsRequired();
            entity.Property(e => e.CreatedBy).HasColumnName("created_by").HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasColumnName("reason_for_change").HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).HasColumnName("version_index").IsConcurrencyToken().IsRequired();
            entity.HasIndex(e => e.TenantId).HasDatabaseName("IX_authority_grants_tenant_id");
            entity.HasIndex(e => new { e.TenantId, e.ActorId, e.Capability, e.ScopeKey })
                .IsUnique()
                .HasDatabaseName("UX_authority_grants_tenant_actor_capability_scope");
        });

        modelBuilder.Entity<CoreEnrollmentRecord>(entity =>
        {
            entity.ToTable("enrollments");
            entity.HasKey(e => e.EnrollmentId);
            entity.Property(e => e.EnrollmentId).HasColumnName("enrollment_id");
            entity.Property(e => e.TenantId)
                .HasColumnName("tenant_id")
                .HasColumnType("uuid")
                .HasConversion(id => id.Value, g => new ClinicalTenantId(g))
                .IsRequired();
            entity.Property(e => e.StudyId)
                .HasColumnName("study_id")
                .HasColumnType("uuid")
                .HasConversion(id => id.Value, g => new ClinicalStudyId(g))
                .IsRequired();
            entity.Property(e => e.SiteId)
                .HasColumnName("site_id")
                .HasColumnType("uuid")
                .HasConversion(id => id.Value, g => new ClinicalSiteId(g))
                .IsRequired();
            entity.Property(e => e.ParticipantId)
                .HasColumnName("participant_id")
                .HasColumnType("uuid")
                .HasConversion(id => id.Value, g => new ClinicalParticipantId(g))
                .IsRequired();
            entity.Property(e => e.SubjectCode).HasColumnName("subject_code").HasMaxLength(128).IsRequired();
            entity.Property(e => e.SubjectCodeNormalized).HasColumnName("subject_code_normalized").HasMaxLength(128).IsRequired();
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(32).IsRequired();
            entity.Property(e => e.EnrollmentNumber).HasColumnName("enrollment_number");
            entity.Property(e => e.StatusSinceUtc).HasColumnName("status_since_utc").IsRequired();
            entity.Property(e => e.AuditBlockHash).HasColumnName("audit_block_hash").HasMaxLength(128).IsRequired();
            entity.Property(e => e.VersionIndex).HasColumnName("version_index").IsConcurrencyToken().IsRequired();
            entity.Property(e => e.CreatedAt).HasColumnName("created_at").IsRequired();
            entity.Property(e => e.CreatedBy).HasColumnName("created_by").HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasColumnName("reason_for_change").HasMaxLength(512).IsRequired();
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();
            entity.HasIndex(e => new { e.TenantId, e.StudyId }).HasDatabaseName("IX_enrollments_tenant_study");
            entity.HasIndex(e => new { e.TenantId, e.StudyId, e.SubjectCodeNormalized })
                .IsUnique()
                .HasDatabaseName("UX_enrollments_tenant_study_subject_code");
        });

        modelBuilder.Entity<CoreStudyEnrollmentSequenceRecord>(entity =>
        {
            entity.ToTable("study_enrollment_sequences");
            entity.HasKey(e => new { e.TenantId, e.StudyId });
            entity.Property(e => e.TenantId)
                .HasColumnName("tenant_id")
                .HasColumnType("uuid")
                .HasConversion(id => id.Value, g => new ClinicalTenantId(g))
                .IsRequired();
            entity.Property(e => e.StudyId)
                .HasColumnName("study_id")
                .HasColumnType("uuid")
                .HasConversion(id => id.Value, g => new ClinicalStudyId(g))
                .IsRequired();
            entity.Property(e => e.LastNumber).HasColumnName("last_number").IsRequired();
            entity.Property(e => e.CreatedAt).HasColumnName("created_at").IsRequired();
            entity.Property(e => e.CreatedBy).HasColumnName("created_by").HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasColumnName("reason_for_change").HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).HasColumnName("version_index").IsConcurrencyToken().IsRequired();
        });

        ConfigureGxPModelConventions(modelBuilder);
    }
}

internal sealed class CoreAuthorityDbContextDesignTimeFactory : IDesignTimeDbContextFactory<CoreAuthorityDbContext>
{
    public CoreAuthorityDbContext CreateDbContext(string[] args)
    {
        string connectionString = Cadence.Core.GxP.Modules.GxPProductPostgres
            .ResolveDesignTimeConnectionString(args, CoreAuthorityDbContext.CoreSchemaName);
        var options = new DbContextOptionsBuilder<CoreAuthorityDbContext>()
            .UseNpgsql(
                connectionString,
                npgsql => npgsql.MigrationsHistoryTable(
                    CoreAuthorityDbContext.MigrationsHistoryTableName,
                    CoreAuthorityDbContext.CoreSchemaName))
            .Options;
        return new CoreAuthorityDbContext(options);
    }
}
