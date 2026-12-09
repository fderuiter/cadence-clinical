using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.References;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Trust;

namespace Cadence.Apps.Knowledge.Infrastructure;

public sealed class InMemoryKnowledgeKernelTrustClient : IKnowledgeKernelTrustClient
{
    private readonly ConcurrentDictionary<(TenantId TenantId, string StudyCode, string SiteCode, string UserId), KnowledgeStaffGrantRecord> _grants = new();
    private readonly ConcurrentBag<(TenantId TenantId, string StudyCode, string HolderId, string QualificationCode, KnowledgeQualificationRegistration Registration)> _qualifications = [];
    private readonly ConcurrentDictionary<QualificationId, KernelQualificationContract> _qualificationRecords = new();

    public IReadOnlyCollection<(TenantId TenantId, string StudyCode, string HolderId, string QualificationCode, KnowledgeQualificationRegistration Registration)> RecordedQualifications =>
        _qualifications.ToArray();

    public void SeedQualification(KernelQualificationContract qualification)
    {
        ArgumentNullException.ThrowIfNull(qualification);
        _qualificationRecords[qualification.QualificationId] = qualification;
    }

    public void SeedGrant(
        TenantId tenantId,
        string studyCode,
        string siteCode,
        string userId,
        string? userName = null,
        string role = "SITE_CRC",
        Guid? grantId = null)
    {
        var record = new KnowledgeStaffGrantRecord(
            UserId: userId,
            UserName: string.IsNullOrWhiteSpace(userName) ? userId : userName!,
            SiteId: siteCode,
            Role: role,
            GrantId: grantId ?? DeriveGuid($"{tenantId}:{studyCode}:{siteCode}:{userId}:{role}"));
        _grants[(tenantId, studyCode, siteCode, userId)] = record;
    }

    public void Clear() => _grants.Clear();

    public Task<IReadOnlyList<KnowledgeStaffGrantRecord>> ListStudyStaffGrantsAsync(
        TenantId tenantId,
        string? tenantCode,
        string studyCode,
        CancellationToken ct)
    {
        var items = _grants
            .Where(kvp => (kvp.Key.TenantId == tenantId || kvp.Key.TenantId.IsEmpty || tenantId.IsEmpty)
                && string.Equals(kvp.Key.StudyCode, studyCode, StringComparison.Ordinal))
            .Select(kvp => kvp.Value)
            .OrderBy(r => r.SiteId.Raw, StringComparer.Ordinal)
            .ThenBy(r => r.UserId, StringComparer.Ordinal)
            .ToList();
        return Task.FromResult<IReadOnlyList<KnowledgeStaffGrantRecord>>(items);
    }

    public Task<KnowledgeQualificationRegistration> RegisterTrainingQualificationAsync(
        TenantId tenantId,
        string? tenantCode,
        string studyCode,
        int protocolVersionNumber,
        string qualificationCode,
        string holderId,
        string title,
        string sha256Hex,
        long sizeBytes,
        string etmfDocumentId,
        DateTimeOffset completedAt,
        string reasonForChange,
        string idempotencyKey,
        CancellationToken ct)
    {
        Guid artifactVersionId = DeriveGuid($"artifact:{tenantId}:{idempotencyKey}");
        string artifactVersionRef = $"artifact_version:{artifactVersionId:D}";
        bool isProtocolTraining = !string.IsNullOrWhiteSpace(studyCode) && protocolVersionNumber > 0;
        string qualificationRef = isProtocolTraining
            ? RecordProtocolTrainingQualificationCore(
                tenantId,
                studyCode.Trim(),
                protocolVersionNumber,
                qualificationCode,
                holderId,
                artifactVersionRef,
                completedAt,
                $"{idempotencyKey}:qualification")
            : RecordGeneralTrainingQualificationCore(
                tenantId,
                qualificationCode,
                holderId,
                artifactVersionRef,
                completedAt,
                $"{idempotencyKey}:qualification");
        var registration = new KnowledgeQualificationRegistration(artifactVersionRef, qualificationRef);
        _qualifications.Add((tenantId, studyCode, holderId, qualificationCode, registration));
        return Task.FromResult(registration);
    }

    public Task<IReadOnlyList<KernelQualificationContract>> ListQualificationsAsync(
        TenantId tenantId,
        string? tenantCode,
        string? holderId,
        string? code,
        string? studyCode,
        bool includeInactive,
        CancellationToken ct)
    {
        var items = _qualificationRecords.Values
            .Where(q => includeInactive || (q.InEffect && !q.Revoked))
            .Where(q => string.IsNullOrWhiteSpace(holderId) || string.Equals(q.HolderId, holderId.Trim(), StringComparison.Ordinal))
            .Where(q => string.IsNullOrWhiteSpace(code) || string.Equals(q.Code, code.Trim(), StringComparison.Ordinal))
            .Where(q => string.IsNullOrWhiteSpace(studyCode) || string.Equals(q.StudyCode, studyCode.Trim(), StringComparison.Ordinal))
            .ToList();
        return Task.FromResult<IReadOnlyList<KernelQualificationContract>>(items);
    }

    public Task<string> RecordProtocolTrainingQualificationAsync(
        TenantId tenantId,
        string? tenantCode,
        string studyCode,
        int protocolVersionNumber,
        string qualificationCode,
        string holderId,
        string evidenceArtifactVersionRef,
        DateTimeOffset validFrom,
        string reasonForChange,
        string idempotencyKey,
        CancellationToken ct)
    {
        string qualificationRef = RecordProtocolTrainingQualificationCore(
            tenantId,
            studyCode,
            protocolVersionNumber,
            qualificationCode,
            holderId,
            evidenceArtifactVersionRef,
            validFrom,
            idempotencyKey);
        return Task.FromResult(qualificationRef);
    }

    public Task RevokeQualificationAsync(
        TenantId tenantId,
        string? tenantCode,
        string qualificationRef,
        DateTimeOffset effectiveAt,
        string reasonForChange,
        string idempotencyKey,
        CancellationToken ct)
    {
        if (TryExtractQualificationId(qualificationRef, out var qualId)
            && _qualificationRecords.TryGetValue(qualId, out var existing))
        {
            _qualificationRecords[qualId] = existing with
            {
                InEffect = false,
                Revoked = true,
                ValidTo = effectiveAt,
            };
        }

        return Task.CompletedTask;
    }

    private string RecordProtocolTrainingQualificationCore(
        TenantId tenantId,
        string studyCode,
        int protocolVersionNumber,
        string qualificationCode,
        string holderId,
        string evidenceArtifactVersionRef,
        DateTimeOffset validFrom,
        string idempotencyKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(studyCode);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(protocolVersionNumber);

        var qualId = QualificationId.FromGuid(DeriveGuid($"qual:{tenantId}:{idempotencyKey}"));
        var pvId = ProtocolVersionId.FromGuid(DeriveGuid($"pv:{tenantId}:{studyCode}:{protocolVersionNumber}"));
        var evId = NodeRef.TryParse(evidenceArtifactVersionRef, out var evNode)
            ? ArtifactVersionId.FromGuid(evNode.Id)
            : ArtifactVersionId.FromGuid(DeriveGuid(evidenceArtifactVersionRef));
        string qualRef = $"qualification:{qualId.Value:D}";
        _qualificationRecords[qualId] = new KernelQualificationContract(
            Ref: qualRef,
            QualificationId: qualId,
            HolderKind: "Person",
            HolderId: holderId,
            Kind: nameof(QualificationKind.ProtocolTraining),
            Code: string.IsNullOrWhiteSpace(qualificationCode) ? "protocol_training" : qualificationCode.Trim(),
            ProtocolVersionRef: NodeRef.For(pvId).ToString(),
            ProtocolVersionId: pvId,
            ProtocolVersionNumber: protocolVersionNumber,
            StudyId: null,
            StudyCode: studyCode,
            EvidenceArtifactRef: null,
            EvidenceArtifactVersionRef: evidenceArtifactVersionRef,
            EvidenceArtifactVersionId: evId,
            RecordedBy: TrustOperators.KnowledgeTrainingOperator.ToString(),
            InEffect: true,
            ValidFrom: validFrom,
            ValidTo: null,
            Revoked: false,
            Periods: [new KernelBitemporalPeriodContract(validFrom, null, validFrom, null)]);
        return qualRef;
    }

    private string RecordGeneralTrainingQualificationCore(
        TenantId tenantId,
        string qualificationCode,
        string holderId,
        string evidenceArtifactVersionRef,
        DateTimeOffset validFrom,
        string idempotencyKey)
    {
        var qualId = QualificationId.FromGuid(DeriveGuid($"qual:{tenantId}:{idempotencyKey}"));
        var evId = NodeRef.TryParse(evidenceArtifactVersionRef, out var evNode)
            ? ArtifactVersionId.FromGuid(evNode.Id)
            : ArtifactVersionId.FromGuid(DeriveGuid(evidenceArtifactVersionRef));
        string qualRef = $"qualification:{qualId.Value:D}";
        _qualificationRecords[qualId] = new KernelQualificationContract(
            Ref: qualRef,
            QualificationId: qualId,
            HolderKind: "Person",
            HolderId: holderId,
            Kind: nameof(QualificationKind.Training),
            Code: string.IsNullOrWhiteSpace(qualificationCode) ? "training" : qualificationCode.Trim(),
            ProtocolVersionRef: null,
            ProtocolVersionId: null,
            ProtocolVersionNumber: null,
            StudyId: null,
            StudyCode: null,
            EvidenceArtifactRef: null,
            EvidenceArtifactVersionRef: evidenceArtifactVersionRef,
            EvidenceArtifactVersionId: evId,
            RecordedBy: TrustOperators.KnowledgeTrainingOperator.ToString(),
            InEffect: true,
            ValidFrom: validFrom,
            ValidTo: null,
            Revoked: false,
            Periods: [new KernelBitemporalPeriodContract(validFrom, null, validFrom, null)]);
        return qualRef;
    }

    private static bool TryExtractQualificationId(string qualificationRef, out QualificationId id)
    {
        id = QualificationId.Empty;
        if (string.IsNullOrWhiteSpace(qualificationRef))
        {
            return false;
        }

        string trimmed = qualificationRef.Trim();
        if (NodeRef.TryParse(trimmed, out var node) && node.Kind == NodeKinds.Qualification)
        {
            id = QualificationId.FromGuid(node.Id);
            return true;
        }

        if (Guid.TryParse(trimmed, out var guid) && guid != Guid.Empty)
        {
            id = QualificationId.FromGuid(guid);
            return true;
        }

        return false;
    }

    private static Guid DeriveGuid(string seed)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes(seed), hash);
        var bytes = hash[..16];
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x80);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes, bigEndian: true);
    }
}

public sealed class InMemoryEtmfTrainingIngestClient : IEtmfTrainingIngestClient
{
    private readonly ConcurrentBag<(string StudyCode, string SiteCode, string AssignmentId, string DocumentId, int ByteLength)> _ingested = [];

    public IReadOnlyCollection<(string StudyCode, string SiteCode, string AssignmentId, string DocumentId, int ByteLength)> IngestedDocuments =>
        _ingested.ToArray();

    public Task<string> IngestTrainingCertificateAsync(
        string? tenantCode,
        string studyCode,
        string siteCode,
        string assignmentId,
        byte[] signedPdfBytes,
        string reasonForChange,
        CancellationToken ct)
    {
        string shortHash = Convert.ToHexString(SHA256.HashData(signedPdfBytes))[..8];
        string docId = $"DOC-050204-{shortHash}";
        _ingested.Add((studyCode, siteCode, assignmentId, docId, signedPdfBytes.Length));
        return Task.FromResult(docId);
    }
}
