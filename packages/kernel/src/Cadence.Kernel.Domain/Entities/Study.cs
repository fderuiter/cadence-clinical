using System;

using Cadence.Core.Domain;
using Cadence.Kernel.Commands;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;

namespace Cadence.Kernel.Domain.Entities;

/// <summary>
/// Canonical Study aggregate root representing a clinical trial specification owned by a Sponsor Organization.
/// Supports signed study retirement and legal-hold retention (<c>CORE-FEAT-706</c>).
/// </summary>
public class Study : AggregateRoot<StudyId>
{
    public TenantId TenantId { get; private set; }
    public OrganizationId SponsorId { get; private set; }
    public string StudyCode { get; private set; } = string.Empty;
    public string Title { get; private set; } = string.Empty;
    public string Phase { get; private set; } = string.Empty;
    public bool IsActive { get; private set; } = true;
    public StudyStatus Status { get; private set; } = StudyStatus.Active;
    public DateTimeOffset? WithdrawnAt { get; private set; }
    public string? WithdrawalReason { get; private set; }
    public AttestationId? WithdrawalAttestationId { get; private set; }
    public bool LegalHoldActive { get; private set; }
    public string? RetentionPolicy { get; private set; }
    public DateTimeOffset? RetentionUntil { get; private set; }

    /// <summary>Canonical SHA-256 content hash of the study's current signable state.</summary>
    public string ContentHash => StudyContentHash.Compute(Id, TenantId, SponsorId, StudyCode, Title, Phase, Status, IsActive);

    /// <summary>What a 21 CFR Part 11 attestation over this study's current state signs.</summary>
    public AttestationTarget SignableTarget => new(NodeKinds.Study, Id.Value, ContentHash);

    protected Study() { }

    public Study(StudyId id, TenantId tenantId, OrganizationId sponsorId, string studyCode, string title, string phase, string createdBy, string reasonForChange)
        : base(id)
    {
        TenantId = tenantId;
        SponsorId = sponsorId;
        StudyCode = studyCode;
        Title = title;
        Phase = phase;
        CreatedBy = createdBy;
        ReasonForChange = reasonForChange;
    }

    /// <summary>
    /// Retires an active study with a verified <c>Withdrawn</c> attestation and legal-hold retention metadata
    /// (<c>CORE-FEAT-706</c>). The timestamp MUST come from <see cref="IClock"/>.
    /// </summary>
    public KernelError? Withdraw(
        AttestationId attestationId,
        DateTimeOffset withdrawnAt,
        string reason,
        bool legalHoldActive = true,
        string? retentionPolicy = null,
        DateTimeOffset? retentionUntil = null)
    {
        if (!IsActive || Status == StudyStatus.Withdrawn)
        {
            return StudyErrors.AlreadyWithdrawn;
        }

        if (attestationId.IsEmpty)
        {
            return StudyErrors.AttestationRejected;
        }

        var trimmedReason = (reason ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmedReason))
        {
            return KernelErrors.ReasonForChangeRequired;
        }

        var storedWithdrawnAt = KernelTimestamps.ToStoredPrecision(withdrawnAt);
        DateTimeOffset? storedRetentionUntil = null;
        if (retentionUntil is { } until)
        {
            storedRetentionUntil = KernelTimestamps.ToStoredPrecision(until);
            if (storedRetentionUntil <= storedWithdrawnAt)
            {
                return StudyErrors.RetentionPolicyInvalid;
            }
        }

        var resolvedPolicy = string.IsNullOrWhiteSpace(retentionPolicy)
            ? StudyContentHash.DefaultRetentionPolicy
            : retentionPolicy.Trim();
        if (resolvedPolicy.Length > 128)
        {
            return StudyErrors.RetentionPolicyInvalid;
        }

        IsActive = false;
        Status = StudyStatus.Withdrawn;
        WithdrawnAt = storedWithdrawnAt;
        WithdrawalReason = trimmedReason;
        WithdrawalAttestationId = attestationId;
        LegalHoldActive = legalHoldActive;
        RetentionPolicy = resolvedPolicy;
        RetentionUntil = storedRetentionUntil;
        return null;
    }

    /// <summary>
    /// Updates the study's authoritative <see cref="LegalHoldActive"/> flag (<c>CORE-FEAT-706</c>, <c>PLAT-FEAT-703</c>
    /// Req 8) without duplicating study hold state across tables.
    /// </summary>
    public void SetLegalHold(bool active)
    {
        LegalHoldActive = active;
    }
}
