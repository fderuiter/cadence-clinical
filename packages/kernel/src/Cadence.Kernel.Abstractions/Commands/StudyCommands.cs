using System;
using System.Collections.Generic;
using System.Text.Json;

using Cadence.Kernel.Authorization;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Trust;

namespace Cadence.Kernel.Commands;

/// <summary>Lifecycle status of a clinical study in the kernel registry (<c>CORE-FEAT-706</c>).</summary>
public enum StudyStatus
{
    /// <summary>Active study visible in ordinary study discovery and full-text search.</summary>
    Active = 0,

    /// <summary>Withdrawn study excluded from ordinary discovery and search while retained under legal hold.</summary>
    Withdrawn = 1,
}

/// <summary>Result of withdrawing a study with 21 CFR Part 11 attestation and legal-hold retention (<c>CORE-FEAT-706</c>).</summary>
/// <param name="StudyId">Withdrawn study identifier.</param>
/// <param name="Status">Resulting lifecycle status (<see cref="StudyStatus.Withdrawn"/>).</param>
/// <param name="IsActive">False once the study is withdrawn.</param>
/// <param name="WithdrawnAt">UTC timestamp when withdrawal was recorded via <c>IClock</c>.</param>
/// <param name="WithdrawalReason">Attested reason for withdrawing the study.</param>
/// <param name="WithdrawalAttestationId">Part 11 <c>Withdrawn</c> attestation identifier.</param>
/// <param name="LegalHoldActive">True when the retired study is preserved under an active legal hold.</param>
/// <param name="RetentionPolicy">Retention policy governing authorized custodian retrieval.</param>
/// <param name="RetentionUntil">Optional UTC retention floor date.</param>
public sealed record StudyWithdrawalState(
    StudyId StudyId,
    StudyStatus Status,
    bool IsActive,
    DateTimeOffset WithdrawnAt,
    string WithdrawalReason,
    AttestationId WithdrawalAttestationId,
    bool LegalHoldActive,
    string RetentionPolicy,
    DateTimeOffset? RetentionUntil);

/// <summary>
/// Computes the deterministic SHA-256 content hash over a study's signable state for 21 CFR Part 11 withdrawal
/// attestations (<c>CORE-FEAT-706</c>).
/// </summary>
public static class StudyContentHash
{
    private static readonly JsonSerializerOptions HashJson = new() { WriteIndented = false };

    /// <summary>Default regulatory retention policy applied when a study is withdrawn without an explicit override.</summary>
    public const string DefaultRetentionPolicy = "GCP-ICH-E6-25Y";

    /// <summary>Computes the canonical SHA-256 hex digest of a study's current signable fields.</summary>
    public static string Compute(
        StudyId studyId,
        TenantId tenantId,
        OrganizationId sponsorId,
        string studyCode,
        string title,
        string phase,
        StudyStatus status,
        bool isActive) =>
        ContentHash.Compute(JsonSerializer.Serialize(
            new SortedDictionary<string, object?>(StringComparer.Ordinal)
            {
                ["is_active"] = isActive,
                ["phase"] = phase,
                ["sponsor_id"] = sponsorId.ToString(),
                ["status"] = status.ToString(),
                ["study_code"] = studyCode,
                ["study_id"] = studyId.ToString(),
                ["tenant_id"] = tenantId.ToString(),
                ["title"] = title,
            },
            HashJson));
}

/// <summary>
/// Registers a study, owned by exactly one sponsor organization in the tenant (spec §3.1). The code is unique in the
/// tenant; protocol versions, study sites, enrollments and grant scopes then hang off the study.
/// </summary>
[KernelCapability("study.register", VerbClass.Execute)]
[KernelProductFamily(ProductFamily.Blueprint, ProductFamily.Capture, ProductFamily.Orbit)]
[RaisesKernelErrors(typeof(KernelErrors), nameof(KernelErrors.AlreadyExists))]
[RaisesKernelErrors(
    typeof(StudyErrors),
    nameof(StudyErrors.CodeRequired),
    nameof(StudyErrors.TitleRequired),
    nameof(StudyErrors.SponsorUnknown),
    nameof(StudyErrors.StudyCodeTaken))]
[NoValidator(NoValidatorAttribute.HandlerChecksInputs)]
public sealed record RegisterStudy(
    TenantId TenantId,
    StudyId StudyId,
    OrganizationId SponsorId,
    string Code,
    string Title,
    string Phase,
    string IdempotencyKey,
    string ReasonForChange) : ICommand<StudyId>;

/// <summary>Result of atomically registering a study together with its initial protocol revision (CORE-FEAT-701).</summary>
public sealed record RegisteredStudyWithProtocol(
    StudyId StudyId,
    ProtocolVersionId InitialVersionId,
    int InitialVersionNumber,
    ProtocolVersionStatus InitialVersionStatus);

/// <summary>
/// Atomically registers a sponsor-scoped study and its initial conforming protocol revision (v1) in a single kernel
/// transaction after fail-closed conformance validation (CORE-FEAT-701).
/// </summary>
[KernelCapability("study.register_with_protocol", VerbClass.Execute, InCatalogue = false)]
[KernelProductFamily(ProductFamily.Blueprint, ProductFamily.Capture, ProductFamily.Orbit)]
[RaisesKernelErrors(typeof(KernelErrors), nameof(KernelErrors.AlreadyExists))]
[RaisesKernelErrors(
    typeof(StudyErrors),
    nameof(StudyErrors.CodeRequired),
    nameof(StudyErrors.TitleRequired),
    nameof(StudyErrors.SponsorUnknown),
    nameof(StudyErrors.StudyCodeTaken))]
[RaisesKernelErrors(
    typeof(ProtocolErrors),
    nameof(ProtocolErrors.ContentRequired),
    nameof(ProtocolErrors.ContentInvalid),
    nameof(ProtocolErrors.ConformanceRejected),
    nameof(ProtocolErrors.ConformanceContextMismatch),
    nameof(ProtocolErrors.ConformanceIndeterminate))]
[NoValidator(NoValidatorAttribute.HandlerChecksInputs)]
public sealed record RegisterStudyWithInitialProtocol(
    TenantId TenantId,
    StudyId StudyId,
    OrganizationId SponsorId,
    ProtocolVersionId InitialVersionId,
    string Code,
    string Title,
    string Phase,
    string InitialProtocolContent,
    string IdempotencyKey,
    string ReasonForChange,
    ConformanceVerdict? SuppliedVerdict = null,
    string? ReasonDetail = null,
    bool HasReasonDetail = false) : ICommand<RegisteredStudyWithProtocol>;

/// <summary>
/// Registers a site: a durable location belonging to an institution (spec §3.1), independent of any study. The code is
/// unique for the institution, and the country is an ISO 3166-1 alpha-2 code.
/// </summary>
[KernelCapability("site.register", VerbClass.Execute)]
[KernelProductFamily(ProductFamily.Blueprint, ProductFamily.Capture, ProductFamily.Orbit)]
[RaisesKernelErrors(typeof(KernelErrors), nameof(KernelErrors.AlreadyExists))]
[RaisesKernelErrors(
    typeof(StudyErrors),
    nameof(StudyErrors.CodeRequired),
    nameof(StudyErrors.NameRequired),
    nameof(StudyErrors.CountryInvalid),
    nameof(StudyErrors.TimeZoneInvalid),
    nameof(StudyErrors.InstitutionUnknown),
    nameof(StudyErrors.SiteCodeTaken))]
[NoValidator(NoValidatorAttribute.HandlerChecksInputs)]
public sealed record RegisterSite(
    TenantId TenantId,
    SiteId SiteId,
    OrganizationId InstitutionId,
    string Code,
    string Name,
    string Country,
    string IdempotencyKey,
    string ReasonForChange,
    string? TimeZone = null) : ICommand<SiteId>;

/// <summary>
/// Links a site to a study as a study site, in status <c>Selected</c> (spec §3.1, raising <c>SiteLinkedToStudy</c>).
/// Activation follows with <see cref="ActivateStudySite"/> once a protocol version is effective there (K-TIME-4).
/// </summary>
[KernelCapability("study_site.link", VerbClass.Execute, Resource = nameof(StudyId))]
[KernelProductFamily(ProductFamily.Blueprint, ProductFamily.Capture, ProductFamily.Orbit)]
[RaisesKernelErrors(typeof(KernelErrors), nameof(KernelErrors.AlreadyExists))]
[RaisesKernelErrors(typeof(ObservationErrors), nameof(ObservationErrors.Locked))]
[RaisesKernelErrors(
    typeof(StudyErrors),
    nameof(StudyErrors.StudyUnknown),
    nameof(StudyErrors.SiteUnknown),
    nameof(StudyErrors.AlreadyLinked),
    nameof(StudyErrors.TimeZoneInvalid))]
[NoValidator(NoValidatorAttribute.HandlerChecksInputs)]
public sealed record LinkSiteToStudy(
    TenantId TenantId,
    StudySiteId StudySiteId,
    StudyId StudyId,
    SiteId SiteId,
    string IdempotencyKey,
    string ReasonForChange,
    string? TimeZone = null) : ICommand<StudySiteId>;

/// <summary>
/// Sets or clears a site's IANA time zone (ADR-KERNEL-20261213-unambiguous-time-offset-and-dst-semantics), raising
/// <c>SiteTimeZoneChanged</c>. The zone is the default calendar for every study site at the site that has no override,
/// so the change is refused while a write-denying lock covers any study at the site, and once any study site that takes
/// its zone from the site has a recorded visit (an opened eCRF form or a recorded observation). A null or blank zone
/// clears it. Setting the zone the site already has changes nothing and raises no event.
/// </summary>
[KernelCapability("site.set_time_zone", VerbClass.Execute)]
[KernelProductFamily(ProductFamily.Blueprint, ProductFamily.Capture, ProductFamily.Orbit)]
[RaisesKernelErrors(typeof(ObservationErrors), nameof(ObservationErrors.Locked))]
[RaisesKernelErrors(
    typeof(StudyErrors),
    nameof(StudyErrors.SiteUnknown),
    nameof(StudyErrors.TimeZoneInvalid),
    nameof(StudyErrors.TimeZoneFixedByRecordedVisits))]
[NoValidator(NoValidatorAttribute.HandlerChecksInputs)]
public sealed record SetSiteTimeZone(
    TenantId TenantId,
    SiteId SiteId,
    string? TimeZone,
    string IdempotencyKey,
    string ReasonForChange) : ICommand<SiteTimeZoneState>;

/// <summary>
/// Sets or clears a study site's IANA time-zone override, raising <c>StudySiteTimeZoneChanged</c>. With no override the
/// study site uses its site's zone. Refused while a write-denying lock covers the study or the study site, and when the
/// study site's effective zone would change after a visit has been recorded there. A null or blank zone clears the
/// override. Setting the override the study site already has changes nothing and raises no event.
/// </summary>
[KernelCapability("study_site.set_time_zone", VerbClass.Execute, Resource = nameof(SetStudySiteTimeZone.StudySiteId))]
[KernelProductFamily(ProductFamily.Blueprint, ProductFamily.Capture, ProductFamily.Orbit)]
[RaisesKernelErrors(typeof(ObservationErrors), nameof(ObservationErrors.Locked))]
[RaisesKernelErrors(typeof(EffectivityErrors), nameof(EffectivityErrors.StudySiteUnknown))]
[RaisesKernelErrors(typeof(StudyErrors), nameof(StudyErrors.TimeZoneInvalid), nameof(StudyErrors.TimeZoneFixedByRecordedVisits))]
[NoValidator(NoValidatorAttribute.HandlerChecksInputs)]
public sealed record SetStudySiteTimeZone(
    TenantId TenantId,
    StudySiteId StudySiteId,
    string? TimeZone,
    string IdempotencyKey,
    string ReasonForChange) : ICommand<StudySiteTimeZoneState>;

/// <summary>A site's time zone after <see cref="SetSiteTimeZone"/>.</summary>
/// <param name="SiteId">The site.</param>
/// <param name="TimeZone">The site's IANA time zone, or null when it has none.</param>
/// <param name="Changed">False when the site already had this zone and nothing was written.</param>
public sealed record SiteTimeZoneState(SiteId SiteId, string? TimeZone, bool Changed);

/// <summary>A study site's time zone after <see cref="SetStudySiteTimeZone"/>.</summary>
/// <param name="StudySiteId">The study site.</param>
/// <param name="TimeZoneOverride">The study site's own IANA time-zone override, or null when it uses its site's zone.</param>
/// <param name="EffectiveTimeZone">The zone the study site's calendar uses: the override, else the site's zone.</param>
/// <param name="Changed">False when the study site already had this override and nothing was written.</param>
public sealed record StudySiteTimeZoneState(StudySiteId StudySiteId, string? TimeZoneOverride, string? EffectiveTimeZone, bool Changed);

/// <summary>
/// Retires an active study with a verified 21 CFR Part 11 <c>Withdrawn</c> attestation and legal-hold retention
/// metadata (<c>CORE-FEAT-706</c>). Withdrawn studies are excluded from ordinary discovery and full-text search while
/// remaining retrievable by authorized records custodians under the configured retention policy.
/// </summary>
[KernelCapability("study.withdraw", VerbClass.Approve, Resource = nameof(WithdrawStudy.StudyId), InCatalogue = false)]
[KernelProductFamily(ProductFamily.Blueprint, ProductFamily.Capture, ProductFamily.Orbit)]
[RaisesKernelErrors(
    typeof(StudyErrors),
    nameof(StudyErrors.StudyUnknown),
    nameof(StudyErrors.AlreadyWithdrawn),
    nameof(StudyErrors.AttestationRejected),
    nameof(StudyErrors.RetentionPolicyInvalid))]
[NoValidator(NoValidatorAttribute.HandlerChecksInputs)]
public sealed record WithdrawStudy(
    TenantId TenantId,
    StudyId StudyId,
    AttestationId AttestationId,
    string IdempotencyKey,
    string ReasonForChange,
    bool LegalHoldActive = true,
    string? RetentionPolicy = null,
    DateTimeOffset? RetentionUntil = null) : ICommand<StudyWithdrawalState>;

/// <summary>Errors raised by the study and site commands.</summary>
public static class StudyErrors
{
    public static readonly KernelError CodeRequired =
        new("K.Study.CodeRequired", 422, "A code is required.");

    public static readonly KernelError TitleRequired =
        new("K.Study.TitleRequired", 422, "A study title is required.");

    public static readonly KernelError NameRequired =
        new("K.Study.NameRequired", 422, "A site name is required.");

    public static readonly KernelError CountryInvalid =
        new("K.Study.CountryInvalid", 422, "A country is an ISO 3166-1 alpha-2 code: two upper-case letters.");

    public static readonly KernelError TimeZoneInvalid =
        new("K.Study.TimeZoneInvalid", 422, "The IANA time zone identifier is not recognized.");

    /// <summary>
    /// A time zone change that would move the site-local calendar of a study site that already has a recorded visit (an
    /// opened eCRF form or a recorded observation). Visit dates and windows already reviewed against the old zone would
    /// silently read differently, so the change is refused (CORE-NFR-713).
    /// </summary>
    public static readonly KernelError TimeZoneFixedByRecordedVisits =
        new(
            "K.Study.TimeZoneFixedByRecordedVisits",
            409,
            "Visits are already recorded at this study site, so its time zone cannot change: the change would move the site-local dates of those visits.");

    public static readonly KernelError SponsorUnknown =
        new("K.Study.SponsorUnknown", 404, "The sponsor organization does not exist in this tenant.");

    public static readonly KernelError InstitutionUnknown =
        new("K.Study.InstitutionUnknown", 404, "The institution does not exist in this tenant.");

    public static readonly KernelError StudyUnknown =
        new("K.Study.StudyUnknown", 404, "The study does not exist.");

    public static readonly KernelError SiteUnknown =
        new("K.Study.SiteUnknown", 404, "The site does not exist.");

    public static readonly KernelError StudyCodeTaken =
        new("K.Study.StudyCodeTaken", 409, "Another study in this tenant already has the code.");

    public static readonly KernelError SiteCodeTaken =
        new("K.Study.SiteCodeTaken", 409, "Another site of this institution already has the code.");

    public static readonly KernelError AlreadyLinked =
        new("K.Study.AlreadyLinked", 409, "The site is already linked to the study.");

    public static readonly KernelError AlreadyWithdrawn =
        new("K.Study.AlreadyWithdrawn", 409, "The study has already been withdrawn.");

    public static readonly KernelError AttestationRejected =
        new("K.Study.AttestationRejected", 422, "Study withdrawal requires a verified Withdrawn attestation over the study.");

    public static readonly KernelError RetentionPolicyInvalid =
        new("K.Study.RetentionPolicyInvalid", 422, "The retention policy or retention floor date is invalid.");
}
