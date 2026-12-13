using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Beacon.Subjects;

/// <summary>
/// Beacon participant aggregate root owning screening lifecycle, encrypted demographics, and stratification factors.
/// @req:PRD-SUB-001
/// </summary>
public sealed class ClinicalSubject : AggregateRoot<BeaconSubjectId>
{
    private readonly Dictionary<string, object?> _stratFactors = new();

    public ClinicalTenantId TenantId { get; internal set; }

    public BeaconSubjectCode SubjectCode { get; private set; }

    public BeaconStudyCode StudyCode { get; private set; }

    public BeaconSiteCode? SiteCode { get; private set; }

    public int EnrollmentIndex { get; private set; }

    public SubjectState Status { get; private set; }

    public string? EncryptedDemographics { get; private set; }

    public Guid? KernelEnrollmentId { get; private set; }

    public string? EnrollmentRef => KernelEnrollmentId is { } id ? $"enrollment:{id:D}" : null;

    public bool IsUnblinded { get; private set; }

    public string? UnblindedBy { get; private set; }

    public string? UnblindedReason { get; private set; }

    public DateTimeOffset? UnblindedAt { get; private set; }

    public IReadOnlyDictionary<string, object?> StratFactors =>
        new ReadOnlyDictionary<string, object?>(_stratFactors);

    private ClinicalSubject()
    {
    }

    public static ClinicalSubject Create(
        ClinicalTenantId tenantId,
        BeaconSubjectCode subjectCode,
        BeaconStudyCode studyCode,
        BeaconSiteCode? siteCode,
        int enrollmentIndex,
        string? encryptedDemographics,
        IReadOnlyDictionary<string, object?>? stratFactors,
        Guid? kernelEnrollmentId = null,
        BeaconSubjectId? id = null)
    {
        if (tenantId.IsEmpty)
        {
            throw new ArgumentException("TenantId must be non-empty.", nameof(tenantId));
        }

        if (id is { Value: var idValue } && idValue == Guid.Empty)
        {
            throw new ArgumentException("SubjectId must be non-empty when specified.", nameof(id));
        }

        var subject = new ClinicalSubject
        {
            Id = id ?? BeaconSubjectId.New(),
            TenantId = tenantId,
            SubjectCode = subjectCode,
            StudyCode = studyCode,
            SiteCode = siteCode,
            EnrollmentIndex = enrollmentIndex,
            Status = SubjectState.Screening,
            EncryptedDemographics = encryptedDemographics,
            KernelEnrollmentId = kernelEnrollmentId,
        };

        if (stratFactors is not null)
        {
            foreach (KeyValuePair<string, object?> kv in stratFactors)
            {
                subject._stratFactors[kv.Key] = kv.Value;
            }
        }

        return subject;
    }

    public void AttachKernelEnrollment(Guid enrollmentId)
    {
        if (enrollmentId == Guid.Empty)
        {
            throw new ArgumentException("Kernel enrollment ID must be non-empty.", nameof(enrollmentId));
        }

        KernelEnrollmentId = enrollmentId;
    }

    public Result<BeaconSiteCode> AssignSite(BeaconSiteCode siteCode)
    {
        if (SiteCode is { } existing && existing != siteCode)
        {
            return SubjectErrors.SiteAlreadyAssigned(existing.Value);
        }

        SiteCode = siteCode;
        return siteCode;
    }

    public Result<SubjectState> TransitionTo(SubjectState target)
    {
        Result<SubjectState> guarded = SubjectTransitionGraph.Guard(Status, target);
        if (guarded.IsFailure)
        {
            return guarded.Error!;
        }

        Status = guarded.Value;
        return guarded;
    }

    public Result<bool> UpdateDemographics(
        string? encryptedDemographics,
        IReadOnlyDictionary<string, object?>? stratFactors)
    {
        if (IsPostRandomizationLocked())
        {
            return SubjectErrors.LockedFactorMutation();
        }

        if (encryptedDemographics is not null)
        {
            EncryptedDemographics = encryptedDemographics;
        }

        if (stratFactors is not null)
        {
            _stratFactors.Clear();
            foreach (KeyValuePair<string, object?> kv in stratFactors)
            {
                _stratFactors[kv.Key] = kv.Value;
            }
        }

        return true;
    }

    public Result<bool> ClearDemographics()
    {
        if (IsPostRandomizationLocked())
        {
            return SubjectErrors.SoftDeleteBlocked();
        }

        EncryptedDemographics = null;
        return true;
    }

    /// <summary>
    /// Replaces stored ciphertext after a transparent cryptographic format upgrade (for example, legacy v1 to v2)
    /// without altering clinical demographics data or violating post-randomization clinical locks.
    /// </summary>
    public void UpgradeEncryptedDemographics(string upgradedEnvelope)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(upgradedEnvelope);
        EncryptedDemographics = upgradedEnvelope;
    }

    public Result<SubjectState> ApplyScreeningResult(bool isEligible)
    {
        SubjectState target = isEligible ? SubjectState.Enrolled : SubjectState.ScreenFailed;
        return TransitionTo(target);
    }

    public void RecordUnblinding(string actorId, string reason, DateTimeOffset unblindedAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        IsUnblinded = true;
        UnblindedBy = actorId.Trim();
        UnblindedReason = reason.Trim();
        UnblindedAt = unblindedAt;
    }

    public bool IsPostRandomizationLocked() =>
        Status is SubjectState.Randomized
            or SubjectState.Active
            or SubjectState.Unblinded
            or SubjectState.Completed
            or SubjectState.Withdrawn;
}
