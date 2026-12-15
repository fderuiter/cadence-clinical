using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Identity;
using Cadence.Kernel.Persistence.Tenancy;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Kernel.Persistence.IdentityVault;

/// <summary>
/// Reads <c>identity_vault.personal_field_inventory</c> and <c>identity_vault.privacy_dispositions</c>
/// strictly through <c>SECURITY DEFINER</c> vault functions as the application role (<c>CORE-NFR-714</c>).
/// </summary>
internal sealed class KernelPrivacyGovernanceStore(KernelTenantDbContextFactory contexts) : IPrivacyGovernanceStore
{
    public async Task<IReadOnlyList<PersonalFieldInventoryEntry>> ListPersonalFieldInventoryAsync(
        TenantId tenant,
        string? dataDomain,
        CancellationToken cancellationToken)
    {
        await using var db = contexts.Create(tenant);
        string? domain = string.IsNullOrWhiteSpace(dataDomain) ? null : dataDomain.Trim();
        var rows = await db.Database
            .SqlQuery<InventoryRow>(
                $"""
                SELECT id AS "Id", field_key AS "FieldKey", data_domain AS "DataDomain",
                       processing_purpose AS "ProcessingPurpose", regulatory_regime AS "RegulatoryRegime",
                       gdpr_lawful_basis AS "GdprLawfulBasis", hipaa_authorization_ref AS "HipaaAuthorizationRef",
                       retention_period AS "RetentionPeriod", retention_trigger AS "RetentionTrigger",
                       required_access_capability AS "RequiredAccessCapability", disposition_method AS "DispositionMethod",
                       version_index AS "VersionIndex", recorded_by AS "RecordedBy", recorded_at AS "RecordedAt"
                FROM identity_vault.list_personal_field_inventory({domain})
                """)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(r => ToEntry(tenant, r))];
    }

    public async Task<PersonalFieldInventoryEntry?> FindPersonalFieldInventoryAsync(
        TenantId tenant,
        Guid entryId,
        CancellationToken cancellationToken)
    {
        await using var db = contexts.Create(tenant);
        var row = await db.Database
            .SqlQuery<InventoryRow>(
                $"""
                SELECT id AS "Id", field_key AS "FieldKey", data_domain AS "DataDomain",
                       processing_purpose AS "ProcessingPurpose", regulatory_regime AS "RegulatoryRegime",
                       gdpr_lawful_basis AS "GdprLawfulBasis", hipaa_authorization_ref AS "HipaaAuthorizationRef",
                       retention_period AS "RetentionPeriod", retention_trigger AS "RetentionTrigger",
                       required_access_capability AS "RequiredAccessCapability", disposition_method AS "DispositionMethod",
                       version_index AS "VersionIndex", recorded_by AS "RecordedBy", recorded_at AS "RecordedAt"
                FROM identity_vault.get_personal_field_inventory({entryId})
                """)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return row is null ? null : ToEntry(tenant, row);
    }

    public async Task<PrivacyDispositionRecord?> FindDispositionAsync(
        TenantId tenant,
        Guid dispositionId,
        CancellationToken cancellationToken)
    {
        await using var db = contexts.Create(tenant);
        var row = await db.Database
            .SqlQuery<DispositionRow>(
                $"""
                SELECT id AS "Id", request_type AS "RequestType", subject_kind AS "SubjectKind",
                       subject_id AS "SubjectId", jurisdictional_framework AS "JurisdictionalFramework",
                       legal_hold_status AS "LegalHoldStatus", status AS "Status",
                       requested_by AS "RequestedBy", requested_at AS "RequestedAt",
                       completed_by AS "CompletedBy", completed_at AS "CompletedAt",
                       verification_digest AS "VerificationDigest", linked_audit_event_id AS "LinkedAuditEventId",
                       outcome_notes AS "OutcomeNotes", fulfillment_mode AS "FulfillmentMode"
                FROM identity_vault.get_privacy_disposition({dispositionId})
                """)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return row is null ? null : ToDisposition(tenant, row);
    }

    public async Task<IReadOnlyList<PrivacyDispositionRecord>> ListDispositionsAsync(
        TenantId tenant,
        DsarDispositionStatus? status,
        CancellationToken cancellationToken)
    {
        await using var db = contexts.Create(tenant);
        string? statusToken = status?.ToString();
        var rows = await db.Database
            .SqlQuery<DispositionRow>(
                $"""
                SELECT id AS "Id", request_type AS "RequestType", subject_kind AS "SubjectKind",
                       subject_id AS "SubjectId", jurisdictional_framework AS "JurisdictionalFramework",
                       legal_hold_status AS "LegalHoldStatus", status AS "Status",
                       requested_by AS "RequestedBy", requested_at AS "RequestedAt",
                       completed_by AS "CompletedBy", completed_at AS "CompletedAt",
                       verification_digest AS "VerificationDigest", linked_audit_event_id AS "LinkedAuditEventId",
                       outcome_notes AS "OutcomeNotes", fulfillment_mode AS "FulfillmentMode"
                FROM identity_vault.list_privacy_dispositions({statusToken})
                """)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(r => ToDisposition(tenant, r))];
    }

    private static PersonalFieldInventoryEntry ToEntry(TenantId tenant, InventoryRow row) =>
        new(
            row.Id,
            tenant,
            row.FieldKey,
            row.DataDomain,
            row.ProcessingPurpose,
            row.RegulatoryRegime,
            row.GdprLawfulBasis,
            row.HipaaAuthorizationRef,
            row.RetentionPeriod,
            row.RetentionTrigger,
            row.RequiredAccessCapability,
            row.DispositionMethod,
            row.VersionIndex,
            row.RecordedBy,
            row.RecordedAt);

    private static PrivacyDispositionRecord ToDisposition(TenantId tenant, DispositionRow row)
    {
        DsarRequestType requestType = Enum.Parse<DsarRequestType>(row.RequestType, ignoreCase: false);
        DsarDispositionStatus status = Enum.Parse<DsarDispositionStatus>(row.Status, ignoreCase: false);
        DsarFulfillmentMode fulfillmentMode = ResolveFulfillmentMode(row.FulfillmentMode, status, requestType);

        PrivacyDispositionReceipt? receipt = row.VerificationDigest is not null
            && row.CompletedAt is { } completedAt
            && row.CompletedBy is not null
            && row.LinkedAuditEventId is not null
            ? new PrivacyDispositionReceipt(
                row.VerificationDigest,
                completedAt,
                row.CompletedBy,
                row.LinkedAuditEventId,
                row.OutcomeNotes,
                fulfillmentMode)
            : null;

        return new PrivacyDispositionRecord(
            row.Id,
            tenant,
            requestType,
            Enum.Parse<DsarSubjectKind>(row.SubjectKind, ignoreCase: false),
            row.SubjectId,
            Enum.Parse<DsarJurisdictionalFramework>(row.JurisdictionalFramework, ignoreCase: false),
            Enum.Parse<DsarLegalHoldStatus>(row.LegalHoldStatus, ignoreCase: false),
            status,
            row.RequestedBy,
            row.RequestedAt,
            receipt);
    }

    private static DsarFulfillmentMode ResolveFulfillmentMode(
        string? storedValue,
        DsarDispositionStatus status,
        DsarRequestType requestType)
    {
        if (!string.IsNullOrWhiteSpace(storedValue))
        {
            return Enum.Parse<DsarFulfillmentMode>(storedValue, ignoreCase: false);
        }

        if (status != DsarDispositionStatus.Completed)
        {
            return DsarFulfillmentMode.Refused;
        }

        return requestType == DsarRequestType.Erasure
            ? DsarFulfillmentMode.AutomatedVaultErasure
            : DsarFulfillmentMode.AttestedExternalFulfillment;
    }

    private sealed record InventoryRow(
        Guid Id,
        string FieldKey,
        string DataDomain,
        string ProcessingPurpose,
        string RegulatoryRegime,
        string? GdprLawfulBasis,
        string? HipaaAuthorizationRef,
        string RetentionPeriod,
        string RetentionTrigger,
        string RequiredAccessCapability,
        string DispositionMethod,
        int VersionIndex,
        string RecordedBy,
        DateTimeOffset RecordedAt);

    private sealed record DispositionRow(
        Guid Id,
        string RequestType,
        string SubjectKind,
        Guid SubjectId,
        string JurisdictionalFramework,
        string LegalHoldStatus,
        string Status,
        string RequestedBy,
        DateTimeOffset RequestedAt,
        string? CompletedBy,
        DateTimeOffset? CompletedAt,
        string? VerificationDigest,
        string? LinkedAuditEventId,
        string? OutcomeNotes,
        string? FulfillmentMode);
}
