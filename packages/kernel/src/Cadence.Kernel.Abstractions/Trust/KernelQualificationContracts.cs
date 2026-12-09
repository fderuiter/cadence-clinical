using System;
using System.Collections.Generic;

using Cadence.Kernel.Commands;

namespace Cadence.Kernel.Trust;

/// <summary>
/// Shared typed wire request for <c>POST /api/v1/kernel/qualifications</c> (<see cref="RecordQualification"/>).
/// Use <see cref="ForProtocolTraining"/> to construct protocol-version-bound training qualifications safely.
/// </summary>
public sealed record KernelRecordQualificationContract(
    string? HolderId,
    string? HolderKind = null,
    string? Kind = null,
    string? Code = null,
    string? EvidenceRef = null,
    ArtifactVersionId? EvidenceArtifactVersionId = null,
    string? ProtocolVersionRef = null,
    ProtocolVersionId? ProtocolVersionId = null,
    string? StudyCode = null,
    int? ProtocolVersionNumber = null,
    DateTimeOffset? ValidFrom = null,
    DateTimeOffset? ValidTo = null,
    QualificationId? QualificationId = null)
{
    /// <summary>
    /// Constructs a strongly typed <see cref="QualificationKind.ProtocolTraining"/> wire request with
    /// non-empty holder, study code, evidence reference, and positive protocol version number.
    /// </summary>
    public static KernelRecordQualificationContract ForProtocolTraining(
        string holderId,
        string studyCode,
        int protocolVersionNumber,
        string evidenceRef,
        DateTimeOffset validFrom,
        string code = "protocol_training",
        string holderKind = "Person",
        DateTimeOffset? validTo = null,
        QualificationId? qualificationId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(holderId);
        ArgumentException.ThrowIfNullOrWhiteSpace(studyCode);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(protocolVersionNumber);
        ArgumentException.ThrowIfNullOrWhiteSpace(evidenceRef);
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(holderKind);

        return new KernelRecordQualificationContract(
            HolderId: holderId.Trim(),
            HolderKind: holderKind.Trim(),
            Kind: nameof(QualificationKind.ProtocolTraining),
            Code: code.Trim(),
            EvidenceRef: evidenceRef.Trim(),
            StudyCode: studyCode.Trim(),
            ProtocolVersionNumber: protocolVersionNumber,
            ValidFrom: validFrom,
            ValidTo: validTo,
            QualificationId: qualificationId);
    }

    /// <summary>
    /// Constructs a strongly typed non-protocol <see cref="QualificationKind.Training"/> wire request
    /// with no protocol version selectors so Core persists it with <c>protocol_version_id = null</c>.
    /// </summary>
    public static KernelRecordQualificationContract ForGeneralTraining(
        string holderId,
        string evidenceRef,
        DateTimeOffset validFrom,
        string code = "training",
        string holderKind = "Person",
        DateTimeOffset? validTo = null,
        QualificationId? qualificationId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(holderId);
        ArgumentException.ThrowIfNullOrWhiteSpace(evidenceRef);
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(holderKind);

        return new KernelRecordQualificationContract(
            HolderId: holderId.Trim(),
            HolderKind: holderKind.Trim(),
            Kind: nameof(QualificationKind.Training),
            Code: code.Trim(),
            EvidenceRef: evidenceRef.Trim(),
            ValidFrom: validFrom,
            ValidTo: validTo,
            QualificationId: qualificationId);
    }
}

/// <summary>
/// Shared typed wire request for <c>POST /api/v1/kernel/qualifications/{qualificationRef}/revoke</c>
/// (<see cref="RevokeQualification"/>).
/// </summary>
public sealed record KernelRevokeQualificationContract(
    DateTimeOffset? EffectiveAt = null);

/// <summary>Shared wire representation of a bitemporal validity/recorded period (<c>K-TIME-1</c>).</summary>
public sealed record KernelBitemporalPeriodContract(
    DateTimeOffset ValidFrom,
    DateTimeOffset? ValidTo,
    DateTimeOffset RecordedFrom,
    DateTimeOffset? RecordedTo);

/// <summary>Shared wire representation of a Kernel qualification.</summary>
public sealed record KernelQualificationContract(
    string Ref,
    QualificationId QualificationId,
    string HolderKind,
    string HolderId,
    string Kind,
    string Code,
    string? ProtocolVersionRef,
    ProtocolVersionId? ProtocolVersionId,
    int? ProtocolVersionNumber,
    StudyId? StudyId,
    string? StudyCode,
    string? EvidenceArtifactRef,
    string EvidenceArtifactVersionRef,
    ArtifactVersionId EvidenceArtifactVersionId,
    string? RecordedBy,
    bool InEffect,
    DateTimeOffset? ValidFrom,
    DateTimeOffset? ValidTo,
    bool Revoked,
    IReadOnlyList<KernelBitemporalPeriodContract> Periods);
