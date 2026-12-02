using System;
using System.Collections.Generic;

using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Assure.Contracts;

/// <summary>Request to register an ICH E6(R3) Critical-to-Quality (CtQ) factor for a study.</summary>
/// <param name="TenantKey">Strongly-typed tenant scope identifier.</param>
/// <param name="StudyKey">Strongly-typed study scope identifier.</param>
/// <param name="FactorCode">Unique code identifying the CtQ factor (e.g. <c>CTQ-PRIMARY-ENDPOINT</c>).</param>
/// <param name="Title">Human-readable title of the CtQ factor.</param>
/// <param name="RiskLevel">Risk classification (e.g. <c>Critical</c>, <c>Major</c>, <c>Minor</c>).</param>
/// <param name="ToleranceLimit">Configured ICH E6(R3) quality tolerance limit description.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for registration.</param>
public sealed record CtqFactorRegistration(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    string FactorCode,
    string Title,
    string RiskLevel,
    string ToleranceLimit,
    string ReasonForChange);

/// <summary>Summary of a registered ICH E6(R3) Critical-to-Quality (CtQ) factor.</summary>
/// <param name="FactorId">Unique identifier of the CtQ factor.</param>
/// <param name="TenantKey">Strongly-typed tenant scope identifier.</param>
/// <param name="StudyKey">Strongly-typed study scope identifier.</param>
/// <param name="FactorCode">Unique code identifying the CtQ factor.</param>
/// <param name="Title">Human-readable title of the CtQ factor.</param>
/// <param name="RiskLevel">Risk classification.</param>
/// <param name="ToleranceLimit">Configured quality tolerance limit description.</param>
/// <param name="AuditBlockHash">Merkle-chained audit block hash.</param>
/// <param name="RegisteredAtUtc">Injected UTC timestamp when registered.</param>
public sealed record CtqFactorSummary(
    Guid FactorId,
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    string FactorCode,
    string Title,
    string RiskLevel,
    string ToleranceLimit,
    string AuditBlockHash,
    DateTimeOffset RegisteredAtUtc);

/// <summary>Request to open a CAPA record linked to a registered CtQ factor.</summary>
/// <param name="TenantKey">Strongly-typed tenant scope identifier.</param>
/// <param name="StudyKey">Strongly-typed study scope identifier.</param>
/// <param name="CtqFactorId">Identifier of the linked Critical-to-Quality factor.</param>
/// <param name="CapaCode">Unique CAPA tracking code.</param>
/// <param name="Severity">Severity level (e.g. <c>Critical</c>, <c>Major</c>, <c>Minor</c>).</param>
/// <param name="Summary">Description of the quality deviation and corrective/preventive action.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for opening the CAPA.</param>
public sealed record AssureCapaRequest(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    Guid CtqFactorId,
    string CapaCode,
    string Severity,
    string Summary,
    string ReasonForChange);

/// <summary>Summary of a tracked CAPA record linked to a CtQ factor.</summary>
/// <param name="CapaId">Unique identifier of the CAPA record.</param>
/// <param name="TenantKey">Strongly-typed tenant scope identifier.</param>
/// <param name="StudyKey">Strongly-typed study scope identifier.</param>
/// <param name="CtqFactorId">Identifier of the linked Critical-to-Quality factor.</param>
/// <param name="CapaCode">Unique CAPA tracking code.</param>
/// <param name="Severity">Severity level.</param>
/// <param name="Status">Lifecycle status (<c>Open</c> or <c>Closed</c>).</param>
/// <param name="Summary">Description of the CAPA.</param>
/// <param name="AuditBlockHash">Merkle-chained audit block hash.</param>
/// <param name="OpenedAtUtc">Injected UTC timestamp when opened.</param>
/// <param name="ClosedAtUtc">Optional injected UTC timestamp when closed.</param>
public sealed record AssureCapaSummary(
    Guid CapaId,
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    Guid CtqFactorId,
    string CapaCode,
    string Severity,
    string Status,
    string Summary,
    string AuditBlockHash,
    DateTimeOffset OpenedAtUtc,
    DateTimeOffset? ClosedAtUtc);

/// <summary>Input metrics for evaluating live database lock readiness for a study.</summary>
/// <param name="TenantKey">Strongly-typed tenant scope identifier.</param>
/// <param name="StudyKey">Strongly-typed study scope identifier.</param>
/// <param name="OpenQueriesCount">Number of unresolved data queries.</param>
/// <param name="UnsignedCrfsCount">Number of unsigned electronic CRFs.</param>
/// <param name="PendingSdvItemsCount">Number of unverified source data verification (SDV) items.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for the lock-readiness evaluation.</param>
public sealed record LockReadinessRequest(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    int OpenQueriesCount,
    int UnsignedCrfsCount,
    int PendingSdvItemsCount,
    string ReasonForChange);

/// <summary>Individual blocker preventing database lock for a study.</summary>
/// <param name="BlockerCode">Machine-readable blocker code.</param>
/// <param name="Category">Blocker category (e.g. <c>Queries</c>, <c>Signatures</c>, <c>SDV</c>, <c>CAPA</c>).</param>
/// <param name="Count">Count of open items in this category.</param>
/// <param name="Description">Human-readable blocker summary.</param>
public sealed record LockBlockerItem(
    string BlockerCode,
    string Category,
    int Count,
    string Description);

/// <summary>Computed live database lock-readiness snapshot for a study.</summary>
/// <param name="SnapshotId">Unique identifier of the readiness snapshot.</param>
/// <param name="TenantKey">Strongly-typed tenant scope identifier.</param>
/// <param name="StudyKey">Strongly-typed study scope identifier.</param>
/// <param name="ReadinessScorePercent">Percentage readiness score from 0 to 100.</param>
/// <param name="IsLockReady">True when zero blockers remain and the study may be locked.</param>
/// <param name="Blockers">List of active lock blockers.</param>
/// <param name="AuditBlockHash">Merkle-chained audit block hash.</param>
/// <param name="EvaluatedAtUtc">Injected UTC timestamp when evaluated.</param>
public sealed record LockReadinessSnapshot(
    Guid SnapshotId,
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    int ReadinessScorePercent,
    bool IsLockReady,
    IReadOnlyList<LockBlockerItem> Blockers,
    string AuditBlockHash,
    DateTimeOffset EvaluatedAtUtc);

/// <summary>Result of study lock enforcement or write-admission check against a locked study.</summary>
/// <param name="StudyKey">Strongly-typed study scope identifier.</param>
/// <param name="IsLocked">True when the study is currently locked.</param>
/// <param name="WriteAllowed">True when writes are permitted; false when blocked by <c>LOCK_ACTIVE</c>.</param>
/// <param name="ErrorCode">Optional machine-readable error code (<c>LOCK_ACTIVE</c> when locked, or <c>LOCK_BLOCKERS_PRESENT</c>).</param>
/// <param name="Message">Human-readable status or refusal detail.</param>
/// <param name="SignatureReceiptId">Optional 21 CFR Part 11 signature receipt identifier binding the lock.</param>
/// <param name="LockedAtUtc">Optional UTC timestamp when the study was locked.</param>
public sealed record StudyLockEnforcementResult(
    ClinicalStudyId StudyKey,
    bool IsLocked,
    bool WriteAllowed,
    string? ErrorCode,
    string Message,
    string? SignatureReceiptId,
    DateTimeOffset? LockedAtUtc);

/// <summary>Merkle-verified and e-signed regulatory inspection evidence binder.</summary>
/// <param name="BinderId">Unique identifier of the assembled inspection binder.</param>
/// <param name="TenantKey">Strongly-typed tenant scope identifier.</param>
/// <param name="StudyKey">Strongly-typed study scope identifier.</param>
/// <param name="CtqFactorCount">Number of CtQ factors included in the binder.</param>
/// <param name="CapaCount">Number of CAPA records included in the binder.</param>
/// <param name="OpenCapaCount">Number of still-open CAPA records.</param>
/// <param name="IsStudyLocked">True when the study is locked.</param>
/// <param name="MerkleChainValid">True when <c>IGxPMerkleAuditService.VerifyChain</c> succeeded.</param>
/// <param name="VerifiedAuditEntries">Count of Merkle audit chain entries verified.</param>
/// <param name="BinderDigestSha256">Deterministic SHA-256 digest of the binder contents.</param>
/// <param name="SignatureReceiptId">21 CFR Part 11 e-signature receipt identifier.</param>
/// <param name="SignatureHash">21 CFR Part 11 e-signature binding hash.</param>
/// <param name="AssembledAtUtc">Injected UTC timestamp when assembled.</param>
public sealed record InspectionEvidenceBinder(
    Guid BinderId,
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    int CtqFactorCount,
    int CapaCount,
    int OpenCapaCount,
    bool IsStudyLocked,
    bool MerkleChainValid,
    int VerifiedAuditEntries,
    string BinderDigestSha256,
    string SignatureReceiptId,
    string SignatureHash,
    DateTimeOffset AssembledAtUtc);
