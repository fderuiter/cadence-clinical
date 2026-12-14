using System;
using System.Collections.Generic;
using System.Text.Json;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Products.Beacon.Subjects;

using MassTransit;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Cadence.Products.Beacon.Persistence;

/// <summary>
/// Isolated EF Core <see cref="DbContext"/> for Cadence Beacon owning PostgreSQL schema <c>beacon</c>.
/// </summary>
public sealed class BeaconDbContext(DbContextOptions<BeaconDbContext> options)
    : GxPModuleDbContext(options, BeaconSchemaName)
{
    public const string BeaconSchemaName = "beacon";

    private static readonly ClinicalTenantIdConverter TenantConverter = new();
    private static readonly ClinicalStudyIdConverter StudyConverter = new();
    private static readonly ClinicalSiteIdConverter SiteConverter = new();
    private static readonly ClinicalParticipantIdConverter ParticipantConverter = new();

    public DbSet<BeaconConsentRecord> ConsentRecords => Set<BeaconConsentRecord>();

    public DbSet<BeaconOfflineSubmissionReceipt> OfflineSubmissionReceipts => Set<BeaconOfflineSubmissionReceipt>();

    public DbSet<BeaconReconsentRequirement> ReconsentRequirements => Set<BeaconReconsentRequirement>();

    public DbSet<ClinicalSubject> ClinicalSubjects => Set<ClinicalSubject>();

    public DbSet<SubjectConsent> SubjectConsents => Set<SubjectConsent>();

    public DbSet<BeaconEproSubmission> EproSubmissions => Set<BeaconEproSubmission>();

    public DbSet<BeaconEproQuarantinedSubmission> EproQuarantinedSubmissions => Set<BeaconEproQuarantinedSubmission>();

    public DbSet<BeaconEproDefeatedSubmission> EproDefeatedSubmissions => Set<BeaconEproDefeatedSubmission>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<BeaconConsentRecord>(entity =>
        {
            entity.ToTable("beacon_consent_records", BeaconSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.SiteKey).HasColumnName("site_key").HasColumnType("uuid").HasConversion(SiteConverter).IsRequired();
            entity.Property(e => e.ParticipantKey).HasColumnName("participant_key").HasColumnType("uuid").HasConversion(ParticipantConverter).IsRequired();
            entity.Property(e => e.TemplateCode).HasMaxLength(128).IsRequired();
            entity.Property(e => e.ConsentRevision).HasMaxLength(64).IsRequired();
            entity.Property(e => e.Locale).HasMaxLength(32).IsRequired();
            entity.Ignore(e => e.LivenessScore);
            entity.Ignore(e => e.LivenessMode);
            entity.Ignore(e => e.LivenessAttestedBy);
            entity.Property(e => e.LivenessTokenHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.DocumentDigestSha256).HasMaxLength(128).IsRequired();
            entity.Property(e => e.SignatureReceiptId).HasMaxLength(128).IsRequired();
            entity.Property(e => e.AuditBlockHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Status).HasMaxLength(32).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.ParticipantKey });
        });

        modelBuilder.Entity<BeaconOfflineSubmissionReceipt>(entity =>
        {
            entity.ToTable("beacon_offline_submission_receipts", BeaconSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.ParticipantKey).HasColumnName("participant_key").HasColumnType("uuid").HasConversion(ParticipantConverter).IsRequired();
            entity.Property(e => e.IdempotencyKey).HasMaxLength(128).IsRequired();
            entity.Property(e => e.ConsentRevision).HasMaxLength(64).IsRequired();
            entity.Property(e => e.PayloadHash).HasMaxLength(128).IsRequired();
            entity.Property(e => e.Locale).HasMaxLength(32).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.ParticipantKey, e.IdempotencyKey }).IsUnique();
        });

        modelBuilder.Entity<BeaconReconsentRequirement>(entity =>
        {
            entity.ToTable("beacon_reconsent_requirements", BeaconSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.ParticipantKey).HasColumnName("participant_key").HasColumnType("uuid").HasConversion(ParticipantConverter).IsRequired();
            entity.Property(e => e.TemplateCode).HasMaxLength(128).IsRequired();
            entity.Property(e => e.RequiredRevision).HasMaxLength(64).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.ParticipantKey, e.RequiredRevision }).IsUnique();
        });

        ConfigureClinicalSubjects(modelBuilder);
        ConfigureSubjectConsents(modelBuilder);
        ConfigureEproTables(modelBuilder);
        modelBuilder.ConfigureGxPProductSignatureTokens();
        modelBuilder.AddInboxStateEntity();
        modelBuilder.AddOutboxMessageEntity();
        modelBuilder.AddOutboxStateEntity();

        base.OnModelCreating(modelBuilder);
    }

    private static void ConfigureClinicalSubjects(ModelBuilder modelBuilder)
    {
        var stratFactorsComparer = new ValueComparer<Dictionary<string, object?>>(
            (a, b) => JsonSerializer.Serialize(a, JsonSerializerOptions.Default) == JsonSerializer.Serialize(b, JsonSerializerOptions.Default),
            v => JsonSerializer.Serialize(v, JsonSerializerOptions.Default).GetHashCode(StringComparison.Ordinal),
            v => JsonSerializer.Deserialize<Dictionary<string, object?>>(
                JsonSerializer.Serialize(v, JsonSerializerOptions.Default), JsonSerializerOptions.Default) ?? new());

        modelBuilder.Entity<ClinicalSubject>(entity =>
        {
            entity.ToTable("clinical_subjects", BeaconSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasConversion(id => id.Value, v => new BeaconSubjectId(v));
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.SubjectCode).HasConversion(c => c.Value, v => new BeaconSubjectCode(v)).HasMaxLength(255).IsRequired();
            entity.Property(e => e.StudyCode).HasConversion(c => c.Value, v => new BeaconStudyCode(v)).HasMaxLength(255).IsRequired();
            entity.Property(e => e.SiteCode).HasConversion(
                c => c.HasValue ? c.Value.Value : null,
                v => v == null ? null : new BeaconSiteCode(v)).HasMaxLength(255);
            entity.Property(e => e.Status)
                .HasConversion(s => SubjectStateCodec.ToCode(s), v => ParseSubjectStatus(v))
                .HasMaxLength(32)
                .IsRequired();
            entity.Property(e => e.EncryptedDemographics);
            entity.Property(e => e.KernelEnrollmentId).HasColumnName("kernel_enrollment_id").HasColumnType("uuid");
            entity.Ignore(e => e.EnrollmentRef);
            entity.Ignore(e => e.StratFactors);
            PropertyBuilder<Dictionary<string, object?>> stratProp = entity.Property<Dictionary<string, object?>>("_stratFactors")
                .UsePropertyAccessMode(PropertyAccessMode.Field)
                .HasConversion(
                    v => JsonSerializer.Serialize(v, JsonSerializerOptions.Default),
                    v => JsonSerializer.Deserialize<Dictionary<string, object?>>(v, JsonSerializerOptions.Default) ?? new())
                .HasColumnName("strat_factors")
                .HasColumnType("jsonb");
            stratProp.Metadata.SetValueComparer(stratFactorsComparer);
            entity.Property(e => e.IsUnblinded).IsRequired().HasDefaultValue(false);
            entity.Property(e => e.UnblindedBy).HasMaxLength(256);
            entity.Property(e => e.UnblindedReason).HasMaxLength(1000);
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(1000).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.SubjectCode }).IsUnique();
            entity.HasIndex(e => new { e.TenantId, e.StudyCode, e.EnrollmentIndex }).IsUnique();
            entity.HasIndex(e => new { e.TenantId, e.StudyCode, e.SiteCode, e.Status, e.EnrollmentIndex });
            entity.HasIndex(e => new { e.TenantId, e.KernelEnrollmentId });
        });
    }

    private static void ConfigureSubjectConsents(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SubjectConsent>(entity =>
        {
            entity.ToTable("subject_consents", BeaconSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasConversion(id => id.Value, v => new SubjectConsentId(v));
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.SubjectCode).HasConversion(c => c.Value, v => new BeaconSubjectCode(v)).HasMaxLength(255).IsRequired();
            entity.ComplexProperty(e => e.ProtocolVersion, pv =>
            {
                pv.Property(p => p.StudyCode).HasConversion(c => c.Value, v => new BeaconStudyCode(v)).HasMaxLength(255).IsRequired();
                pv.Property(p => p.VersionTag).HasMaxLength(255).IsRequired();
                pv.Property(p => p.VersionIndex);
            });
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(1000).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.SubjectCode });
        });
    }

    private static void ConfigureEproTables(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<BeaconEproSubmission>(entity =>
        {
            entity.ToTable("beacon_epro_submissions", BeaconSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.ParticipantKey).HasColumnName("participant_key").HasColumnType("uuid").HasConversion(ParticipantConverter).IsRequired();
            entity.Property(e => e.DiaryId).HasMaxLength(128).IsRequired();
            entity.Property(e => e.IdempotencyKey).HasMaxLength(128).IsRequired();
            entity.Property(e => e.ConsentRevision).HasMaxLength(64).IsRequired();
            entity.Property(e => e.AnswersJson).HasColumnType("jsonb").IsRequired();
            entity.Property(e => e.OfflineSyncMarkersJson).HasColumnType("jsonb").IsRequired();
            entity.Property(e => e.SyncStatus).HasMaxLength(32).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.ParticipantKey, e.IdempotencyKey }).IsUnique();
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.ParticipantKey, e.DiaryId });
        });

        modelBuilder.Entity<BeaconEproQuarantinedSubmission>(entity =>
        {
            entity.ToTable("beacon_epro_quarantined_submissions", BeaconSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.ParticipantKey).HasColumnName("participant_key").HasColumnType("uuid").HasConversion(ParticipantConverter).IsRequired();
            entity.Property(e => e.DiaryId).HasMaxLength(128).IsRequired();
            entity.Property(e => e.IdempotencyKey).HasMaxLength(128).IsRequired();
            entity.Property(e => e.AnswersJson).HasColumnType("jsonb").IsRequired();
            entity.Property(e => e.OriginalAnswersJson).HasColumnType("jsonb").IsRequired();
            entity.Property(e => e.OfflineSyncMarkersJson).HasColumnType("jsonb").IsRequired();
            entity.Property(e => e.ValidationErrorsJson).HasColumnType("jsonb").IsRequired();
            entity.Property(e => e.Status).HasMaxLength(64).IsRequired();
            entity.Property(e => e.TriageHistoryJson).HasColumnType("jsonb").IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.ParticipantKey, e.Status });
        });

        modelBuilder.Entity<BeaconEproDefeatedSubmission>(entity =>
        {
            entity.ToTable("beacon_epro_defeated_submissions", BeaconSchemaName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").HasConversion(TenantConverter).IsRequired();
            entity.Property(e => e.StudyKey).HasColumnName("study_key").HasColumnType("uuid").HasConversion(StudyConverter).IsRequired();
            entity.Property(e => e.ParticipantKey).HasColumnName("participant_key").HasColumnType("uuid").HasConversion(ParticipantConverter).IsRequired();
            entity.Property(e => e.DiaryId).HasMaxLength(128).IsRequired();
            entity.Property(e => e.IdempotencyKey).HasMaxLength(128).IsRequired();
            entity.Property(e => e.WinningSubmissionId).HasColumnName("winning_submission_id").HasColumnType("uuid").IsRequired();
            entity.Property(e => e.AnswersJson).HasColumnType("jsonb").IsRequired();
            entity.Property(e => e.OfflineSyncMarkersJson).HasColumnType("jsonb").IsRequired();
            entity.Property(e => e.Status).HasMaxLength(64).IsRequired();
            entity.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(e => e.ReasonForChange).HasMaxLength(512).IsRequired();
            entity.Property(e => e.VersionIndex).IsConcurrencyToken();
            entity.HasIndex(e => new { e.TenantId, e.StudyKey, e.ParticipantKey, e.DiaryId });
        });
    }

    private static SubjectState ParseSubjectStatus(string raw) =>
        SubjectStateCodec.TryParse(raw, out SubjectState state)
            ? state
            : throw new InvalidOperationException($"Corrupt status '{raw}' in storage.");
}
